using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.Client.Ui.Controls;

namespace NtStreamer.Client.Desktop.Playback;

public sealed class DesktopPlayerSession : PlayerSessionBase
{
    private const int QueueCapacity = 10;
    private const int StartFrames = 5;
    private const double StartWaitSeconds = 0.5;
    private const double DropThresholdSeconds = 0.35;
    private const double MaxLeadSeconds = 0.50;

    private readonly PlaybackPlan _plan;
    private readonly PlayerSource _source;
    private readonly PlaybackClock _clock = new();

    private DesktopPlayerView? _view;
    private Image? _image;
    private WriteableBitmap? _bitmap;
    private FfmpegFmp4Decoder? _decoder;
    private DesktopAudioOutput? _audio;
    private BlockingCollection<DecodedVideoFrame>? _frames;
    private CancellationTokenSource? _presenterCts;
    private Task? _presenterTask;
    private bool _hasFrame;
    private bool _closed;
    private bool _mediaReady;
    private bool _isBuffering;
    private bool _needsPlayingReport;
    private bool _hasVideoStream;
    private bool _hasAudioStream;
    private bool _audioUnavailable;
    private int _paused;
    private int _resync;
    private int _renderPending;
    private long _generation;
    private long _epoch;

    public DesktopPlayerSession(IUiDispatcher dispatcher, PlaybackPlan plan, PlayerSource source) :
        base(dispatcher)
    {
        _plan = plan;
        _source = source;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(HasVideo) or nameof(HasAudio) or
                nameof(IsVideoUnsupported) or nameof(IsAudioUnsupported))
            {
                RaiseMediaProperties();
            }

            if (e.PropertyName == nameof(StatusText))
            {
                OnPropertyChanged(nameof(ShowReconnect));
            }
        };
    }

    public bool ShowReconnect => IsError || Status == PlayerStatus.Ended;

    public bool IsBuffering
    {
        get => _isBuffering;
        private set => SetProperty(ref _isBuffering, value);
    }

    public string MediaStatusText
    {
        get
        {
            if (!_mediaReady)
            {
                return string.Empty;
            }

            if (!_plan.ChannelHasAudio && !_plan.ChannelHasVideo)
            {
                return "Видео и звук отсутствуют";
            }

            bool hasVideo = _hasVideoStream;
            bool hasAudio = _hasAudioStream && !_audioUnavailable;

            if (hasAudio && !hasVideo)
            {
                return string.Empty;
            }

            if (!_plan.ChannelHasAudio && !hasAudio)
            {
                return "Звук отсутствует";
            }

            if (!hasVideo)
            {
                return _plan.ChannelHasVideo
                    ? "Видео не поддерживается"
                    : "Видео отсутствует";
            }

            if (!hasAudio)
            {
                return _plan.ChannelHasAudio
                    ? "Звук не поддерживается"
                    : "Звук отсутствует";
            }

            return string.Empty;
        }
    }

    public bool HasMediaStatus => !string.IsNullOrEmpty(MediaStatusText);

    public bool ShowAudioOnlyPlate =>
        _mediaReady && _hasAudioStream && !_audioUnavailable && !_hasVideoStream;

    public bool ShowNoMediaPlate =>
        _mediaReady && !_hasVideoStream && (!_hasAudioStream || _audioUnavailable);

    public string AudioOnlyCaption =>
        _plan.ChannelHasVideo && !_hasVideoStream
            ? "Видео не поддерживается плеером"
            : "Видео отсутствует";

    public string AudioControlTip
    {
        get
        {
            if (_hasAudioStream && !_audioUnavailable)
            {
                return "Звук";
            }

            return _plan.ChannelHasAudio
                ? "Звук не поддерживается"
                : "В канале нет звука";
        }
    }

    protected override Control CreateView()
    {
        var view = new DesktopPlayerView(this);
        _image = view.VideoImageControl;
        return _view = view;
    }

    protected override void OnPlay()
    {
        if (_decoder is null || _presenterTask is { IsCompleted: true })
        {
            StopDecoder();
            StartDecoder();
            return;
        }

        _clock.Reset();
        _audio?.Resume();
        Interlocked.Increment(ref _epoch);
        Volatile.Write(ref _paused, 0);
        DrainFrames();
        Volatile.Write(ref _resync, 1);
        _needsPlayingReport = true;
        SetBuffering(true);
        ReportConnecting();
    }

    protected override void OnPause()
    {
        _clock.Reset();
        _audio?.Pause();
        Volatile.Write(ref _paused, 1);
        Interlocked.Increment(ref _epoch);
        DrainFrames();
        SetBuffering(false);
        ReportPaused();
    }

    protected override void OnVolumeChanged(double volume)
    {
        _audio?.SetVolume((float)volume);
    }

    protected override void OnMuteChanged(bool muted)
    {
        _audio?.SetMuted(muted);
    }

    protected override void OnReconnect()
    {
        StopDecoder();
        StartDecoder();
    }

    protected override void OnToggleFullscreen()
    {
        IsFullscreen = !IsFullscreen;
    }

    protected override void OnClose()
    {
        _closed = true;
        StopDecoder();
    }

    private void StartDecoder()
    {
        if (_closed || _decoder is not null)
        {
            return;
        }

        try
        {
            var frames = new BlockingCollection<DecodedVideoFrame>(
                new ConcurrentQueue<DecodedVideoFrame>(),
                QueueCapacity);

            long generation = Interlocked.Increment(ref _generation);
            var decoder = new FfmpegFmp4Decoder(
                new Fmp4WebSocketStream(_source.Url),
                frame => EnqueueFrame(frames, frame),
                () => Volatile.Read(ref _paused) == 0 &&
                      generation == Volatile.Read(ref _generation),
                frame => OnAudioFrame(generation, frame),
                (hasVideo, hasAudio) => OnMediaInfo(generation, hasVideo, hasAudio),
                message => OnAudioError(generation, message),
                message => OnDecoderError(generation, message));

            _frames = frames;
            _decoder = decoder;
            var presenterCts = new CancellationTokenSource();
            _presenterCts = presenterCts;
            _presenterTask = Task.Run(() => PresentLoopAsync(frames, presenterCts.Token, generation));

            _hasFrame = false;
            _mediaReady = false;
            _needsPlayingReport = true;
            _hasVideoStream = false;
            _hasAudioStream = false;
            _audioUnavailable = false;
            _clock.Reset();
            Interlocked.Increment(ref _epoch);
            Volatile.Write(ref _paused, 0);
            Volatile.Write(ref _resync, 0);
            SetBuffering(true);
            RaiseMediaProperties();
            ReportConnecting();

            decoder.Start();
        }
        catch (Exception exception)
        {
            StopDecoder();
            ReportError(exception.Message);
        }
    }

    private void StopDecoder()
    {
        FfmpegFmp4Decoder? decoder = _decoder;
        _decoder = null;

        BlockingCollection<DecodedVideoFrame>? frames = _frames;
        _frames = null;

        CancellationTokenSource? presenterCts = _presenterCts;
        _presenterCts = null;

        Interlocked.Increment(ref _generation);
        Interlocked.Increment(ref _epoch);
        Volatile.Write(ref _paused, 0);
        Volatile.Write(ref _resync, 0);
        Interlocked.Exchange(ref _renderPending, 0);

        _clock.Reset();
        _audio?.Dispose();
        _audio = null;

        presenterCts?.Cancel();
        decoder?.Dispose();

        if (frames is not null)
        {
            try
            {
                frames.CompleteAdding();
            }
            catch (InvalidOperationException)
            {
            }

            while (frames.TryTake(out DecodedVideoFrame? frame))
            {
                frame.Dispose();
            }
        }

        _hasFrame = false;
        _mediaReady = false;
        _needsPlayingReport = false;
        _hasVideoStream = false;
        _hasAudioStream = false;
        _audioUnavailable = false;
        SetBuffering(false);
        RaiseMediaProperties();
    }

    private void EnqueueFrame(
        BlockingCollection<DecodedVideoFrame> frames,
        DecodedVideoFrame frame)
    {
        long epoch = Volatile.Read(ref _epoch);
        frame.Epoch = epoch;

        if (Volatile.Read(ref _paused) == 1 ||
            epoch != Volatile.Read(ref _epoch))
        {
            frame.Dispose();
            return;
        }

        try
        {
            if (!frames.TryAdd(frame, 200))
            {
                frame.Dispose();
            }
        }
        catch (InvalidOperationException)
        {
            frame.Dispose();
        }
    }

    private async Task PresentLoopAsync(
        BlockingCollection<DecodedVideoFrame> frames,
        CancellationToken ct,
        long generation)
    {
        bool started = false;
        bool primed = false;
        double clockStart = 0;
        double clockPts = 0;
        long startupAt = Stopwatch.GetTimestamp();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (Volatile.Read(ref _paused) == 1)
                {
                    SetBuffering(false);
                    await Task.Delay(25, ct).ConfigureAwait(false);
                    continue;
                }

                if (Interlocked.Exchange(ref _resync, 0) == 1)
                {
                    Drain(frames);
                    started = false;
                    startupAt = Stopwatch.GetTimestamp();
                    continue;
                }

                if (!_hasVideoStream)
                {
                    SetBuffering(false);
                    await Task.Delay(50, ct).ConfigureAwait(false);
                    continue;
                }

                if (!started)
                {
                    int requiredFrames = primed ? 1 : StartFrames;
                    double requiredWait = primed ? 0.10 : StartWaitSeconds;

                    if (frames.Count < requiredFrames &&
                        SecondsSince(startupAt) < requiredWait)
                    {
                        SetBuffering(true);
                        await Task.Delay(10, ct).ConfigureAwait(false);
                        continue;
                    }

                    if (!frames.TryTake(out DecodedVideoFrame? first, 50, ct))
                    {
                        if (frames.IsCompleted)
                        {
                            break;
                        }

                        SetBuffering(true);
                        continue;
                    }

                    if (first.Epoch != Volatile.Read(ref _epoch))
                    {
                        first.Dispose();
                        continue;
                    }

                    clockPts = first.Pts;
                    clockStart = NowSeconds();
                    _clock.Start(first.Pts);
                    started = true;
                    primed = true;
                    SetBuffering(false);
                    RenderToUi(first, generation);
                    continue;
                }

                if (!frames.TryTake(out DecodedVideoFrame? frame, 50, ct))
                {
                    SetBuffering(true);

                    if (frames.IsCompleted)
                    {
                        if (!ct.IsCancellationRequested && !_closed)
                        {
                            ReportEnded();
                        }

                        break;
                    }

                    started = false;
                    startupAt = Stopwatch.GetTimestamp();
                    continue;
                }

                if (frame.Epoch != Volatile.Read(ref _epoch))
                {
                    frame.Dispose();
                    continue;
                }

                SetBuffering(false);

                double now = NowSeconds();

                if (frame.Pts + 0.5 < clockPts)
                {
                    clockPts = frame.Pts;
                    clockStart = now;
                    _clock.Start(frame.Pts);
                }

                double due = clockStart + (frame.Pts - clockPts);

                if (due > now + MaxLeadSeconds)
                {
                    clockPts = frame.Pts;
                    clockStart = now;
                    _clock.Start(frame.Pts);
                    due = now;
                }

                if (due < now - DropThresholdSeconds)
                {
                    frame.Dispose();
                    continue;
                }

                if (due > now)
                {
                    await DelayUntilAsync(due, ct).ConfigureAwait(false);
                }

                if (Volatile.Read(ref _paused) == 1)
                {
                    frame.Dispose();
                    Volatile.Write(ref _resync, 1);
                    continue;
                }

                RenderToUi(frame, generation);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!ct.IsCancellationRequested && !_closed &&
                generation == Volatile.Read(ref _generation))
            {
                OnDecoderError(generation, exception.Message);
            }
        }
    }

    private void RenderToUi(DecodedVideoFrame frame, long generation)
    {
        if (generation != Volatile.Read(ref _generation) ||
            frame.Epoch != Volatile.Read(ref _epoch))
        {
            frame.Dispose();
            return;
        }

        if (Interlocked.Exchange(ref _renderPending, 1) == 1)
        {
            frame.Dispose();
            return;
        }

        OnUiThread(() =>
        {
            try
            {
                if (generation == Volatile.Read(ref _generation) &&
                    frame.Epoch == Volatile.Read(ref _epoch))
                {
                    RenderFrame(frame);
                }
            }
            finally
            {
                frame.Dispose();
                if (generation == Volatile.Read(ref _generation))
                {
                    Interlocked.Exchange(ref _renderPending, 0);
                }
            }
        });
    }

    private void RenderFrame(DecodedVideoFrame frame)
    {
        if (_closed || _image is null)
        {
            return;
        }

        int width = frame.Width;
        int height = frame.Height;

        if (_bitmap is null ||
            _bitmap.PixelSize.Width != width ||
            _bitmap.PixelSize.Height != height)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(
                new PixelSize(width, height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Opaque);
            _image.Source = _bitmap;
        }

        using (var buffer = _bitmap.Lock())
        {
            if (buffer.RowBytes == width * 4)
            {
                Marshal.Copy(frame.Pixels, 0, buffer.Address, width * height * 4);
            }
            else
            {
                for (var y = 0; y < height; y++)
                {
                    Marshal.Copy(
                        frame.Pixels,
                        y * width * 4,
                        IntPtr.Add(buffer.Address, y * buffer.RowBytes),
                        width * 4);
                }
            }
        }

        _image.InvalidateVisual();

        bool firstFrame = !_hasFrame;
        if (firstFrame)
        {
            _hasFrame = true;
            _mediaReady = true;
            ReportMediaState();
        }

        if (firstFrame || _needsPlayingReport)
        {
            _needsPlayingReport = false;
            ReportPlaying();
        }
    }

    private void OnMediaInfo(long generation, bool hasVideo, bool hasAudio)
    {
        if (_closed || generation != Volatile.Read(ref _generation))
        {
            return;
        }

        _hasVideoStream = hasVideo;
        _hasAudioStream = hasAudio;
        _mediaReady = true;

        if (hasAudio)
        {
            EnsureAudioOutput(generation);
        }

        OnUiThread(() =>
        {
            if (generation == Volatile.Read(ref _generation))
            {
                ReportMediaState();
            }
        });
    }

    private void OnAudioFrame(long generation, DecodedAudioFrame frame)
    {
        if (_closed || generation != Volatile.Read(ref _generation) || _audioUnavailable)
        {
            frame.Dispose();
            return;
        }

        _hasAudioStream = true;
        if (!_hasVideoStream && Volatile.Read(ref _paused) == 0 && !_clock.IsRunning)
        {
            _clock.Start(frame.Pts);
        }

        EnsureAudioOutput(generation);
        if (_audio is null)
        {
            frame.Dispose();
            return;
        }

        _audio.Enqueue(frame);
    }

    private void EnsureAudioOutput(long generation)
    {
        if (_audio is not null || _audioUnavailable)
        {
            return;
        }

        var audio = new DesktopAudioOutput(
            _clock,
            () => OnAudioStarted(generation),
            message => OnAudioError(generation, message));

        audio.SetVolume((float)Volume);
        audio.SetMuted(IsMuted);

        if (audio.Start())
        {
            _audio = audio;
        }
        else
        {
            _audioUnavailable = true;
            audio.Dispose();
        }
    }

    private void OnAudioStarted(long generation)
    {
        OnUiThread(() =>
        {
            if (_closed || _hasVideoStream || Volatile.Read(ref _paused) == 1 ||
                generation != Volatile.Read(ref _generation))
            {
                return;
            }

            _needsPlayingReport = false;
            ReportPlaying();
        });
    }

    private void OnAudioError(long generation, string message)
    {
        if (_closed || generation != Volatile.Read(ref _generation))
        {
            return;
        }

        _audioUnavailable = true;
        if (!_hasVideoStream)
        {
            _clock.Reset();
        }

        OnUiThread(() =>
        {
            if (generation == Volatile.Read(ref _generation))
            {
                ReportMediaState();
                RaiseMediaProperties();
            }
        });
    }

    private void ReportMediaState()
    {
        bool hasAudio = _hasAudioStream && !_audioUnavailable;
        bool videoUnsupported = _plan.ChannelHasVideo && !_hasVideoStream;
        bool audioUnsupported = _plan.ChannelHasAudio && !hasAudio;

        ReportMedia(_hasVideoStream, hasAudio, videoUnsupported, audioUnsupported);
        RaiseMediaProperties();
    }

    private void OnDecoderError(long generation, string message)
    {
        if (_closed || generation != Volatile.Read(ref _generation))
        {
            return;
        }

        OnUiThread(() =>
        {
            if (generation != Volatile.Read(ref _generation))
            {
                return;
            }

            StopDecoder();
            ReportError(message);
        });
    }

    private void SetBuffering(bool value)
    {
        if (_isBuffering == value)
        {
            return;
        }

        _isBuffering = value;
        OnUiThread(() => OnPropertyChanged(nameof(IsBuffering)));
    }

    private void RaiseMediaProperties()
    {
        OnPropertyChanged(nameof(MediaStatusText));
        OnPropertyChanged(nameof(HasMediaStatus));
        OnPropertyChanged(nameof(ShowAudioOnlyPlate));
        OnPropertyChanged(nameof(ShowNoMediaPlate));
        OnPropertyChanged(nameof(AudioOnlyCaption));
        OnPropertyChanged(nameof(AudioControlTip));
    }

    private void DrainFrames()
    {
        if (_frames is { } frames)
        {
            Drain(frames);
        }
    }

    private static void Drain(BlockingCollection<DecodedVideoFrame> frames)
    {
        while (frames.TryTake(out DecodedVideoFrame? frame))
        {
            frame.Dispose();
        }
    }

    private static async Task DelayUntilAsync(double dueSeconds, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            double remaining = dueSeconds - NowSeconds();
            if (remaining <= 0)
            {
                return;
            }

            if (remaining > 0.005)
            {
                await Task.Delay(TimeSpan.FromSeconds(remaining - 0.004), ct)
                    .ConfigureAwait(false);
            }
            else
            {
                Thread.SpinWait(100);
            }
        }
    }

    private static double NowSeconds() =>
        Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private static double SecondsSince(long timestamp) =>
        (Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency;
}
