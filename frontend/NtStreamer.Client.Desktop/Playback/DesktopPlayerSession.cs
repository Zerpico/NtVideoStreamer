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
    private const int FrameQueueCapacity = 3;
    private const int PacketQueueCapacity = 32;
    private const int StartFrames = 3;
    private const double StartWaitSeconds = 0.5;
    private const double DropThresholdSeconds = 0.35;
    private const double MaxLeadSeconds = 0.50;

    private readonly PlaybackPlan _plan;
    private readonly PlayerSource _source;
    private readonly PlaybackClock _clock = new();

    private DesktopPlayerView? _view;
    private Image? _image;
    private WriteableBitmap? _bitmap;
    private Fmp4PacketSource? _packetSource;
    private VideoDecodeWorker? _videoDecoder;
    private AudioDecodeWorker? _audioDecoder;
    private DesktopAudioOutput? _audio;
    private BlockingCollection<DecodedVideoFrame>? _frames;
    private PacketQueue? _videoPackets;
    private PacketQueue? _audioPackets;
    private CancellationTokenSource? _pipelineCts;
    private Task? _pipelineTask;
    private CancellationTokenSource? _presenterCts;
    private Task? _presenterTask;
    // Пишутся из pipeline/presenter-потоков, читаются UI-потоком.
    private volatile bool _hasFrame;
    private volatile bool _closed;
    private volatile bool _mediaReady;
    private bool _isBuffering;
    private volatile bool _needsPlayingReport;
    private volatile bool _hasVideoStream;
    private volatile bool _hasAudioStream;
    private volatile bool _audioUnavailable;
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

            if (e.PropertyName is nameof(IsMuted) or nameof(CanControlAudio))
            {
                OnPropertyChanged(nameof(CanAdjustVolume));
                OnPropertyChanged(nameof(AudioControlTip));
            }
        };
    }

    public bool ShowReconnect => IsError || Status == PlayerStatus.Ended;

    public bool CanAdjustVolume => CanControlAudio && !IsMuted;

    public bool IsBuffering
    {
        get => Volatile.Read(ref _isBuffering);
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
                return IsMuted ? "Звук выключен" : "Звук";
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
        if (_packetSource is null || _presenterTask is { IsCompleted: true })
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
        if (_closed || _packetSource is not null)
        {
            return;
        }

        try
        {
            var frames = new BlockingCollection<DecodedVideoFrame>(
                new ConcurrentQueue<DecodedVideoFrame>(),
                FrameQueueCapacity);

            var videoPackets = new PacketQueue(PacketQueueCapacity, dropWholeGops: true);
            var audioPackets = new PacketQueue(PacketQueueCapacity, dropWholeGops: false);

            long generation = Interlocked.Increment(ref _generation);
            var source = new Fmp4PacketSource(_source.Url);

            _frames = frames;
            _videoPackets = videoPackets;
            _audioPackets = audioPackets;
            _packetSource = source;

            var presenterCts = new CancellationTokenSource();
            _presenterCts = presenterCts;
            _presenterTask = Task.Run(() => PresentLoopAsync(frames, presenterCts.Token, generation));

            var pipelineCts = new CancellationTokenSource();
            _pipelineCts = pipelineCts;
            _pipelineTask = Task.Run(() => RunPipelineAsync(
                source,
                frames,
                videoPackets,
                audioPackets,
                pipelineCts.Token,
                generation));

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
        }
        catch (Exception exception)
        {
            StopDecoder();
            ReportError(exception.Message);
        }
    }

    private async Task RunPipelineAsync(
        Fmp4PacketSource source,
        BlockingCollection<DecodedVideoFrame> frames,
        PacketQueue videoPackets,
        PacketQueue audioPackets,
        CancellationToken ct,
        long generation)
    {
        VideoDecodeWorker? video = null;
        AudioDecodeWorker? audio = null;

        try
        {
            await source.StartAsync(ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested || generation != Volatile.Read(ref _generation))
            {
                return;
            }

            MediaSourceInfo info = source.Info
                ?? throw new InvalidOperationException("Media source info is unavailable");

            OnMediaInfo(generation, info.HasVideo, info.HasAudio);

            if (ct.IsCancellationRequested || generation != Volatile.Read(ref _generation))
            {
                return;
            }

            MediaTrackInfo? videoTrack = null;
            MediaTrackInfo? audioTrack = null;

            foreach (MediaTrackInfo track in info.Tracks)
            {
                if (track.MediaType == FFmpeg.AutoGen.AVMediaType.AVMEDIA_TYPE_VIDEO)
                {
                    videoTrack ??= track;
                }
                else if (track.MediaType == FFmpeg.AutoGen.AVMediaType.AVMEDIA_TYPE_AUDIO)
                {
                    audioTrack ??= track;
                }
            }

            if (videoTrack is not null)
            {
                try
                {
                    video = new VideoDecodeWorker(
                        videoTrack,
                        videoPackets,
                        frame => EnqueueFrame(frames, frame),
                        message => OnDecoderError(generation, message));
                    video.Start();
                    _videoDecoder = video;
                }
                catch
                {
                    // Open() мог успеть выделить AVCodecContext до исключения: без Dispose он утечёт.
                    video?.Dispose();
                    throw;
                }
            }

            if (audioTrack is not null)
            {
                try
                {
                    audio = new AudioDecodeWorker(
                        audioTrack,
                        audioPackets,
                        frame => EnqueueDecodedAudio(generation, frame, ct),
                        message => OnAudioError(generation, message));
                    audio.Start();
                    _audioDecoder = audio;
                }
                catch
                {
                    audio?.Dispose();
                    throw;
                }
            }

            if (ct.IsCancellationRequested || generation != Volatile.Read(ref _generation))
            {
                video?.Dispose();
                audio?.Dispose();
                return;
            }

            while (!ct.IsCancellationRequested)
            {
                CompressedPacket? packet = await source.ReadPacketAsync(ct).ConfigureAwait(false);
                if (packet is null)
                {
                    break;
                }

                if (packet.MediaType == FFmpeg.AutoGen.AVMediaType.AVMEDIA_TYPE_VIDEO)
                {
                    AddPacket(videoPackets, packet, ct);
                }
                else if (packet.MediaType == FFmpeg.AutoGen.AVMediaType.AVMEDIA_TYPE_AUDIO)
                {
                    AddPacket(audioPackets, packet, ct);
                }
                else
                {
                    packet.Dispose();
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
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
        finally
        {
            videoPackets.CompleteAdding();
            audioPackets.CompleteAdding();

            // Источник закончился (non-seekable/ошибка): закрываем очередь кадров,
            // чтобы презентер вышел и показал «Завершено», а не буферизацию навсегда.
            try
            {
                frames.CompleteAdding();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private void AddPacket(
        PacketQueue queue,
        CompressedPacket packet,
        CancellationToken ct)
    {
        if (packet.MediaType == FFmpeg.AutoGen.AVMediaType.AVMEDIA_TYPE_AUDIO &&
            _audioUnavailable)
        {
            packet.Dispose();
            return;
        }

        queue.TryEnqueue(packet);
    }

    private void EnqueueDecodedAudio(
        long generation,
        DecodedAudioFrame frame,
        CancellationToken ct)
    {
        if (_closed || generation != Volatile.Read(ref _generation) || _audioUnavailable)
        {
            frame.Dispose();
            return;
        }

        if (!_hasVideoStream && Volatile.Read(ref _paused) == 0 && !_clock.IsRunning)
        {
            _clock.Start(frame.Pts);
        }

        if (_audio is null)
        {
            frame.Dispose();
            return;
        }

        _audio.Enqueue(frame, ct);
    }

    private void StopDecoder()
    {
        Fmp4PacketSource? source = _packetSource;
        _packetSource = null;

        BlockingCollection<DecodedVideoFrame>? frames = _frames;
        _frames = null;

        PacketQueue? videoPackets = _videoPackets;
        _videoPackets = null;

        PacketQueue? audioPackets = _audioPackets;
        _audioPackets = null;

        CancellationTokenSource? pipelineCts = _pipelineCts;
        _pipelineCts = null;

        Task? pipelineTask = _pipelineTask;
        _pipelineTask = null;

        CancellationTokenSource? presenterCts = _presenterCts;
        _presenterCts = null;

        Task? presenterTask = _presenterTask;
        _presenterTask = null;

        Interlocked.Increment(ref _generation);
        Interlocked.Increment(ref _epoch);
        Volatile.Write(ref _paused, 0);
        Volatile.Write(ref _resync, 0);
        Interlocked.Exchange(ref _renderPending, 0);

        _clock.Reset();

        _bitmap?.Dispose();
        _bitmap = null;
        if (_image is not null)
        {
            _image.Source = null;
        }

        pipelineCts?.Cancel();
        presenterCts?.Cancel();
        source?.Abort();

        Complete(videoPackets);
        Complete(audioPackets);

        try
        {
            pipelineTask?.Wait(1000);
            presenterTask?.Wait(300);
        }
        catch
        {
        }

        if (pipelineTask is null or { IsCompleted: true })
        {
            pipelineCts?.Dispose();
        }

        if (presenterTask is null or { IsCompleted: true })
        {
            presenterCts?.Dispose();
        }

        VideoDecodeWorker? videoDecoder = _videoDecoder;
        _videoDecoder = null;

        AudioDecodeWorker? audioDecoder = _audioDecoder;
        _audioDecoder = null;

        DesktopAudioOutput? audio = _audio;
        _audio = null;

        videoDecoder?.Dispose();
        audioDecoder?.Dispose();

        DrainPackets(videoPackets);
        DrainPackets(audioPackets);

        source?.Dispose();

        if (frames is not null)
        {
            Complete(frames);
            while (frames.TryTake(out DecodedVideoFrame? frame))
            {
                frame.Dispose();
            }
        }

        audio?.Dispose();

        _hasFrame = false;
        _mediaReady = false;
        _needsPlayingReport = false;
        _hasVideoStream = false;
        _hasAudioStream = false;
        _audioUnavailable = false;
        SetBuffering(false);
        RaiseMediaProperties();
    }

    private static void Complete<T>(BlockingCollection<T>? queue)
    {
        if (queue is null)
        {
            return;
        }

        try
        {
            queue.CompleteAdding();
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static void Complete(PacketQueue? queue)
    {
        queue?.CompleteAdding();
    }

    private static void DrainPackets(PacketQueue? queue)
    {
        queue?.Dispose();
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
            if (!frames.TryAdd(frame, 100))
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
        if (Volatile.Read(ref _isBuffering) == value)
        {
            return;
        }

        Volatile.Write(ref _isBuffering, value);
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
        OnPropertyChanged(nameof(CanAdjustVolume));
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

            // Спин только на последних ~2 мс: иначе на 30 fps одно ядро грелось
            // до нескольких десятых секунды CPU каждую секунду.
            if (remaining > 0.002)
            {
                await Task.Delay(TimeSpan.FromSeconds(remaining - 0.002), ct)
                    .ConfigureAwait(false);
            }
            else
            {
                Thread.SpinWait(50);
            }
        }
    }

    private static double NowSeconds() =>
        Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private static double SecondsSince(long timestamp) =>
        (Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency;
}
