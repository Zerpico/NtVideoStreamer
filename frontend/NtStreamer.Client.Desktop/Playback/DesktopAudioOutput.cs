using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using NAudio.Wave.Alsa;

namespace NtStreamer.Client.Desktop.Playback;

/// <summary>
/// NAudio output for decoded 48 kHz / 16-bit / stereo PCM. NAudio pulls from
/// <see cref="BufferedWaveProvider"/>; the feeder gets PCM from FFmpeg and keeps it close to the
/// video clock so audio and video do not drift apart.
/// </summary>
internal sealed class DesktopAudioOutput : IDisposable
{
    private const int OutputSampleRate = 48000;
    private const int OutputChannels = 2;
    private const int BytesPerSample = 2;
    private const int QueueCapacity = 32;
    private const double DropBehindSeconds = 0.20;

    private static readonly WaveFormat Format =
        new(OutputSampleRate, 16, OutputChannels);

    private static readonly TimeSpan StartBufferDuration =
        TimeSpan.FromMilliseconds(120);

    private readonly BlockingCollection<DecodedAudioFrame> _queue =
        new(new ConcurrentQueue<DecodedAudioFrame>(), QueueCapacity);

    private readonly PlaybackClock _clock;
    private readonly Action _onStarted;
    private readonly Action<string> _onError;

    private readonly object _gate = new();

    private IWavePlayer? _player;
    private BufferedWaveProvider? _buffer;
    private CancellationTokenSource? _cts;
    private Task? _task;
    private int _paused;
    private float _volume = 1;
    private bool _muted;
    private bool _playing;
    private bool _disposed;
    private bool _reportedError;

    public DesktopAudioOutput(
        PlaybackClock clock,
        Action onStarted,
        Action<string> onError)
    {
        _clock = clock;
        _onStarted = onStarted;
        _onError = onError;
    }

    public bool IsAvailable { get; private set; }

    public bool Start()
    {
        lock (_gate)
        {
            if (_disposed || IsAvailable)
            {
                return IsAvailable;
            }

            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                Fail("Аудиовыход поддерживается только на Windows и Linux");
                return false;
            }

            try
            {
                _buffer = new BufferedWaveProvider(
                    Format,
                    TimeSpan.FromMilliseconds(500))
                {
                    ReadFully = true,
                    DiscardOnBufferOverflow = false
                };

                _player = CreatePlayer();
                _player.Init(_buffer);
                _player.PlaybackStopped += OnPlaybackStopped;

                _cts = new CancellationTokenSource();
                _task = Task.Run(() => FeedLoopAsync(_cts.Token));
                IsAvailable = true;
                return true;
            }
            catch (Exception exception)
            {
                Fail(exception.Message);
                Cleanup();
                return false;
            }
        }
    }

    public void Enqueue(DecodedAudioFrame frame, CancellationToken ct = default)
    {
        if (!IsAvailable || _disposed || Volatile.Read(ref _paused) == 1)
        {
            frame.Dispose();
            return;
        }

        try
        {
            if (!_queue.TryAdd(frame))
            {
                frame.Dispose();
            }
        }
        catch (InvalidOperationException)
        {
            frame.Dispose();
        }
    }

    public void SetVolume(float volume)
    {
        _volume = Math.Clamp(volume, 0f, 1f);
    }

    public void SetMuted(bool muted)
    {
        _muted = muted;
    }

    public void Pause()
    {
        Volatile.Write(ref _paused, 1);
        _playing = false;

        lock (_gate)
        {
            try
            {
                _player?.Pause();
            }
            catch
            {
            }

            _buffer?.ClearBuffer();
        }

        DrainQueue();
    }

    public void Resume()
    {
        Volatile.Write(ref _paused, 0);
        _playing = false;

        lock (_gate)
        {
            _buffer?.ClearBuffer();
        }

        DrainQueue();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        IsAvailable = false;
        _cts?.Cancel();

        try
        {
            _task?.Wait(500);
        }
        catch
        {
        }

        try
        {
            _queue.CompleteAdding();
        }
        catch (InvalidOperationException)
        {
        }

        Cleanup();
        DrainQueue();

        try
        {
            _queue.Dispose();
        }
        catch
        {
        }

        _cts?.Dispose();
        _cts = null;
    }

    private async Task FeedLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (Volatile.Read(ref _paused) == 1 || !_clock.IsRunning)
                {
                    await Task.Delay(10, ct).ConfigureAwait(false);
                    continue;
                }

                if (!_queue.TryTake(out DecodedAudioFrame? frame, 20, ct))
                {
                    continue;
                }

                double current = _clock.CurrentPts;
                if (frame.Pts < current - DropBehindSeconds)
                {
                    frame.Dispose();
                    continue;
                }

                if (Volatile.Read(ref _paused) == 1)
                {
                    frame.Dispose();
                    continue;
                }

                BufferedWaveProvider? buffer;
                IWavePlayer? player;

                lock (_gate)
                {
                    buffer = _buffer;
                    player = _player;
                }

                if (buffer is null || player is null)
                {
                    frame.Dispose();
                    break;
                }

                if (frame.Length > buffer.BufferLength)
                {
                    frame.Dispose();
                    continue;
                }

                while (!ct.IsCancellationRequested &&
                       Volatile.Read(ref _paused) == 0 &&
                       buffer.BufferedBytes + frame.Length > buffer.BufferLength)
                {
                    await Task.Delay(5, ct).ConfigureAwait(false);
                }

                if (Volatile.Read(ref _paused) == 1)
                {
                    frame.Dispose();
                    continue;
                }

                ApplyGain(frame);
                buffer.AddSamples(frame.Pcm, 0, frame.Length);
                frame.Dispose();

                if (!_playing && buffer.BufferedDuration >= StartBufferDuration)
                {
                    player.Play();
                    _playing = true;
                    _onStarted();
                }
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
            if (!ct.IsCancellationRequested)
            {
                Fail(exception.Message);
            }
        }
    }

    private void ApplyGain(DecodedAudioFrame frame)
    {
        float gain = _muted ? 0f : _volume;
        if (Math.Abs(gain - 1f) < 0.001f)
        {
            return;
        }

        unsafe
        {
            fixed (byte* pointer = frame.Pcm)
            {
                short* samples = (short*)pointer;
                int count = frame.Length / BytesPerSample;

                for (var i = 0; i < count; i++)
                {
                    int value = (int)(samples[i] * gain);
                    samples[i] = (short)Math.Clamp(value, short.MinValue, short.MaxValue);
                }
            }
        }
    }

    private static IWavePlayer CreatePlayer()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WasapiPlayerBuilder()
                .WithLatency(100)
                .Build();
        }

        if (OperatingSystem.IsLinux())
        {
            return new AlsaOut();
        }

        throw new PlatformNotSupportedException("Аудиовыход поддерживается только на Windows и Linux");
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (!_disposed && e.Exception is not null)
        {
            Fail(e.Exception.Message);
        }
    }

    private void Fail(string message)
    {
        if (_reportedError || _disposed)
        {
            return;
        }

        _reportedError = true;
        IsAvailable = false;
        _onError(message);
    }

    private void Cleanup()
    {
        lock (_gate)
        {
            if (_player is not null)
            {
                _player.PlaybackStopped -= OnPlaybackStopped;
                try
                {
                    _player.Stop();
                }
                catch
                {
                }

                try
                {
                    _player.Dispose();
                }
                catch
                {
                }

                _player = null;
            }

            _buffer = null;
        }
    }

    private void DrainQueue()
    {
        while (_queue.TryTake(out DecodedAudioFrame? frame))
        {
            frame.Dispose();
        }
    }
}
