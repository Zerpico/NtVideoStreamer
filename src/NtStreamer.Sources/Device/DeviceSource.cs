using System.Diagnostics;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Transcoder;
using NtStreamer.Core;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Abstractions.Telemetry;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Core.Models.Telemetry;

namespace NtStreamer.Sources.Device;

/// <summary>
/// Камера и, по желанию, микрофон. Устройства открываются в фоне и переподключаются после обрыва;
/// треки объявляются при первом подключении, режимы тогда же фиксируются.
/// На трек: поток захвата -> <see cref="FrameDropQueue{T}"/> -> поток обработки.
/// </summary>
public sealed class DeviceSource : IMediaProducer
{
    private const int VideoIndex = 0;
    private const int AudioIndex = 1;
    private const int QueueMax = 30;
    private const int QueueMin = 1;

    private static readonly TimeSpan[] ReconnectDelays =
        [.. new[] { 1, 2, 3, 5, 8, 17, 25, 37 }.Select(s => TimeSpan.FromSeconds(s))];
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StablePeriod = TimeSpan.FromSeconds(10);

    private readonly DeviceSourceConfig _config;
    private readonly ICaptureDeviceService _devices;
    private readonly IEncoderBuilder _encoderBuilder;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IMetricsSink? _metricsSink;
    private readonly TranscodeMetricsReporter _videoMetrics;
    private readonly TranscodeMetricsReporter _audioMetrics;
    private readonly ILogger<DeviceSource> _logger;

    private readonly FrameDropQueue<CapturedFrame> _videoQueue =
        new(QueueMax, QueueMin, static f => f.IsKey, static _ => { });
    private readonly FrameDropQueue<CapturedAudio> _audioQueue =
        new(QueueMax, QueueMin, static _ => true, static _ => { });

    // Последняя опубликованная метка по трекам: после переподключения время продолжается от неё.
    private readonly TimeSpan[] _published = new TimeSpan[2];
    private TimeSpan _origin;
    private TimeSpan _frameStep;

    // Фиксируются при первом подключении.
    private VideoModeRequest? _videoMode;
    private AudioCapability? _audioMode;
    private ITranscoder? _videoTranscoder;
    private IVideoEncoder? _videoEncoder;
    private IAudioEncoder? _audioEncoder;

    private IPublishingChannel? _channel;
    private CancellationTokenSource? _runCts;
    private Task? _runTask;

    public DeviceSource(
        DeviceSourceConfig config,
        ICaptureDeviceService devices,
        IEncoderBuilder encoderBuilder,
        ILoggerFactory loggerFactory,
        IMetricsSink? metricsSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(config.Path);
        if (config.Validate() is { } error)
            throw new ArgumentException($"Канал '{config.Path}': {error}", nameof(config));

        _config = config;
        _devices = devices;
        _encoderBuilder = encoderBuilder;
        _loggerFactory = loggerFactory;
        _metricsSink = metricsSink;
        _logger = loggerFactory.CreateLogger<DeviceSource>();
        Path = SourceConfig.NormalizePath(config.Path);
        _videoMetrics = new TranscodeMetricsReporter(metricsSink, Path, VideoIndex);
        _audioMetrics = new TranscodeMetricsReporter(metricsSink, Path, AudioIndex);
    }

    public string Path { get; }

    Task IMediaProducer.StartAsync(IPublishingChannel channel, CancellationToken cancellationToken)
    {
        _channel = channel;
        _runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _runCts.Token;
        _runTask = Task.Run(() => RunAsync(token), CancellationToken.None);
        return Task.CompletedTask;
    }

    async Task IMediaProducer.StopAsync(CancellationToken cancellationToken)
    {
        if (_runCts is { IsCancellationRequested: false } cts)
            await cts.CancelAsync().ConfigureAwait(false);

        if (_runTask is { } task)
        {
            try
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Потоки ещё публикуют: канал не отнимаем, дождётся DisposeAsync.
                return;
            }
        }

        _channel = null;
    }

    public async ValueTask DisposeAsync()
    {
        await ((IMediaProducer)this).StopAsync(CancellationToken.None).ConfigureAwait(false);

        _videoTranscoder?.Dispose();
        _videoTranscoder = null;
        _videoEncoder?.Dispose();
        _videoEncoder = null;
        _audioEncoder?.Dispose();
        _audioEncoder = null;
        _runCts?.Dispose();
        _runCts = null;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var attempt = 0;
        int busyAttempts = 0;
        while (!ct.IsCancellationRequested)
        {
            TimeSpan? busyDelay = null;
            ChannelProblem? problem = null;
            try
            {
                var (video, audio) = await OpenAsync(ct).ConfigureAwait(false);
                busyAttempts = 0;
                using (video)
                using (audio)
                {
                    if (_videoMode is null && !TryInitializeTracks(video, audio))
                        return;

                    _logger.LogInformation("Device source '{Path}' opened: video {VideoMode}, audio {AudioMode}; waiting for samples", Path, _videoMode, _audioMode);
                    int healthyTracks = 0;
                    await RunSessionAsync(video, audio, () =>
                    {
                        if (Interlocked.Increment(ref healthyTracks) == (audio is null ? 1 : 2))
                            attempt = 0;
                    }, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (CaptureDeviceBusyException ex)
            {
                problem = ChannelProblem.From(ex);
                _logger.LogWarning("Device source '{Path}': {Reason}", Path, ex.Message);
                if (++busyAttempts >= 3)
                {
                    if (!ct.IsCancellationRequested) _channel!.ReportStatus(new(ChannelPhase.Stopped, problem));
                    return;
                }
                busyDelay = TimeSpan.FromSeconds(busyAttempts == 1 ? 2 : 5);
            }
            catch (CaptureDeviceNotFoundException ex)
            {
                problem = ChannelProblem.From(ex);
                busyAttempts = 0;
                _logger.LogWarning("Device source '{Path}': {Reason}", Path, ex.Message);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or CaptureModeNotSupportedException)
            {
                _logger.LogWarning(ex, "Device source '{Path}' cannot start", Path);
                if (!ct.IsCancellationRequested) _channel!.ReportStatus(new(ChannelPhase.Stopped, ChannelProblem.From(ex)));
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Device source '{Path}' failed", Path);
                problem = ChannelProblem.From(ex);
                busyAttempts = 0;
            }

            try
            {
                if (ct.IsCancellationRequested) break;
                var delay = busyDelay ?? ReconnectDelays[attempt];
                _channel!.ReportStatus(new(ChannelPhase.Reconnecting, problem, DateTimeOffset.UtcNow + delay));
                if (busyDelay is null) attempt = Math.Min(attempt + 1, ReconnectDelays.Length - 1);
                _logger.LogInformation("Device source '{Path}': reopening in {Delay}", Path, delay);
                await Task.Delay(delay, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task<(IVideoCaptureSession Video, IAudioCaptureSession? Audio)> OpenAsync(CancellationToken ct)
    {
        var videoMode = _videoMode ?? await ResolveVideoModeAsync(ct).ConfigureAwait(false);
        var video = await _devices.OpenVideoAsync(_config.VideoDeviceId, videoMode, ct).ConfigureAwait(false)
                    ?? throw NotFound(_config.VideoDeviceId);
        try
        {
            if (_config.AudioDeviceId is not { } audioId)
                return (video, null);

            var audioMode = _audioMode ?? await ResolveAudioModeAsync(audioId, ct).ConfigureAwait(false);
            var audio = await _devices.OpenAudioAsync(audioId, audioMode, ct).ConfigureAwait(false)
                        ?? throw NotFound(audioId);
            return (video, audio);
        }
        catch
        {
            video.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Режим из конфига. Без перекодирования годятся только сжатые режимы, поэтому если формат
    /// не задан, выбираем сами: самый большой кадр, затем частота, затем H.264 > HEVC > MJPEG.
    /// </summary>
    private async Task<VideoModeRequest> ResolveVideoModeAsync(CancellationToken ct)
    {
        var request = _config.VideoMode?.ToRequest() ?? VideoModeRequest.Auto;
        if (_config.Transcoding?.Video is not null)
            return request;

        var details = await _devices.GetDetailsAsync(_config.VideoDeviceId, ct).ConfigureAwait(false)
                      ?? throw NotFound(_config.VideoDeviceId);

        return request.SelectPassthrough(details.Video)
            ?? throw new CaptureModeNotSupportedException(
                $"У камеры '{details.Info.Name}' нет сжатого режима {request}; для сырых кадров нужен Transcoding.Video.");
    }

    /// <summary> Режим из конфига, иначе ближайший к целевому формату энкодера </summary>
    private async Task<AudioCapability> ResolveAudioModeAsync(string id, CancellationToken ct)
    {
        if (_config.AudioMode is { } mode)
            return mode;

        var details = await _devices.GetDetailsAsync(id, ct).ConfigureAwait(false) ?? throw NotFound(id);
        var target = _config.Transcoding!.Audio!;
        return details.Audio
                   .OrderBy(m => Math.Abs(m.SampleRate.Hz - target.SampleRate.Hz))
                   .ThenBy(m => Math.Abs(m.Channels - target.Channels))
                   .FirstOrDefault()
               ?? throw new CaptureModeNotSupportedException($"У микрофона '{details.Info.Name}' нет поддерживаемых режимов.");
    }

    private static CaptureDeviceNotFoundException NotFound(string id) => new($"Устройство '{id}' не найдено.");

    /// <summary>
    /// Фиксирует режимы, строит транскодер/энкодеры и объявляет треки. Ошибка здесь - ошибка
    /// конфигурации: источник останавливается, канал остаётся неактивным.
    /// </summary>
    private bool TryInitializeTracks(IVideoCaptureSession video, IAudioCaptureSession? audio)
    {
        try
        {
            var tracks = new List<MediaTrack> { CreateVideoTrack(video) };
            if (audio is not null)
            {
                var target = _config.Transcoding!.Audio!;
                _audioEncoder = _encoderBuilder.CreateAudioEncoder(target.Codec, target.SampleRate, target.Channels, target.Bitrate);
                tracks.Add(TrackFactory.CreateAudioTrack(_audioEncoder.CodecType, AudioIndex, "trackID=1",
                    _audioEncoder.SampleRate, _audioEncoder.Channels, _audioEncoder.GetExtradata()));
            }

            _channel!.InitializeTracks(tracks);
            _videoMode = new VideoModeRequest(video.Width, video.Height, video.Format, video.FrameRate.Value);
            _audioMode = audio?.Mode;
            _frameStep = TimeSpan.FromSeconds(1 / (video.FrameRate.Value > 0 ? video.FrameRate.Value : 30));
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Device source '{Path}' stopped: cannot build the pipeline", Path);
            _channel!.ReportStatus(new(ChannelPhase.Stopped, new("pipeline_failed", "не удалось подготовить медиапоток; проверьте настройки канала")));
            return false;
        }
    }

    private MediaTrack CreateVideoTrack(IVideoCaptureSession video)
    {
        var fps = video.FrameRate.Value;
        if (video.Format.Codec is { } codec)
        {
            var sourceTrack = TrackFactory.CreateVideoTrack(codec, VideoIndex, "trackID=0",
                width: video.Width, height: video.Height, fps: fps);
            if (_config.Transcoding is not { Video: not null } transcoding)
                return sourceTrack;

            _videoTranscoder = new TranscoderFactory(_loggerFactory)
                .Create(sourceTrack, transcoding, out var outputTrack, _metricsSink, Path);
            return outputTrack;
        }

        var target = _config.Transcoding?.Video
                     ?? throw new CaptureModeNotSupportedException($"Сырые кадры {video.Format} без Transcoding.Video не стримятся.");
        var (width, height) = VideoSizeResolver.Resolve(video.Width, video.Height, target);
        _videoEncoder = _encoderBuilder.CreateVideoEncoder(target.Codec, width, height, fps,
            bitrate: target.Bitrate, maxBitrate: target.MaxBitrate, quality: target.Quality);
        return TrackFactory.CreateVideoTrack(_videoEncoder.CodecType, VideoIndex, "trackID=0",
            _videoEncoder.GetExtradata(), _videoEncoder.Width, _videoEncoder.Height, fps);
    }

    /// <summary>
    /// Гоняет захват и обработку, пока одно из устройств не оборвётся. Затем гасит остальные потоки,
    /// чистит очереди и пробрасывает причину обрыва.
    /// </summary>
    private async Task RunSessionAsync(IVideoCaptureSession video, IAudioCaptureSession? audio, Action onReceiving, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = cts.Token;
        var started = Stopwatch.GetTimestamp();

        var videoClock = new TrackClock(_origin, started);
        List<Task> threads =
        [
            StartThread(() => CaptureLoop(video.Read, "video", _config.VideoDeviceId, _videoMode!, token, onReceiving, (frame, start) =>
            {
                RecordRead(VideoIndex, frame.Data.Length, start);
                RecordDrops(VideoIndex, _videoQueue.Enqueue(frame with { Timestamp = videoClock.Map(frame.Timestamp, frame.IsMonotonicTimestamp) }));
            })),
            StartThread(() => Drain(_videoQueue, ProcessVideo, token)),
        ];

        if (audio is not null)
        {
            var audioClock = new TrackClock(_origin, started);
            threads.Add(StartThread(() => CaptureLoop(audio.Read, "audio", _config.AudioDeviceId!, audio.Mode, token, onReceiving, (chunk, start) =>
            {
                RecordRead(AudioIndex, chunk.Data.Length, start);
                RecordDrops(AudioIndex, _audioQueue.Enqueue(chunk with { Timestamp = audioClock.Map(chunk.Timestamp, chunk.IsMonotonicTimestamp) }));
            })));
            threads.Add(StartThread(() => Drain(_audioQueue, ProcessAudio, token)));
        }

        var first = await Task.WhenAny(threads).ConfigureAwait(false);
        await cts.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(threads).ConfigureAwait(false);
        }
        catch
        {
            // Причина обрыва - в first, остальные потоки просто отменены.
        }
        finally
        {
            _videoQueue.Clear();
            _audioQueue.Clear();
            // Звуковой энкодер ведёт метки от первого куска: после обрыва база новая.
            _audioEncoder?.Reset();
            _origin = (_published[VideoIndex] > _published[AudioIndex] ? _published[VideoIndex] : _published[AudioIndex])
                      + _frameStep;
        }

        await first.ConfigureAwait(false);
    }

    private static Task StartThread(Action body) =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void CaptureLoop<T>(Func<CancellationToken, T> read, string track, string id, object mode,
        CancellationToken token, Action onReceiving, Action<T, long> accept)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        long count = 0;
        long first = 0;
        bool stable = false;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var start = Stopwatch.GetTimestamp();
            deadline.CancelAfter(ReadTimeout);
            T sample;
            try
            {
                sample = read(deadline.Token);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                var reason = deadline.IsCancellationRequested ? $"no data for {ReadTimeout}" : ex.Message;
                throw new CaptureStreamException($"Stream {Path}: {track} {id}, {mode}; {count} samples received: {reason}", ex);
            }
            deadline.CancelAfter(Timeout.InfiniteTimeSpan);
            if (count++ == 0)
            {
                _logger.LogInformation("Stream {Path}: first {Track} sample from {Device}, mode {Mode}", Path, track, id, mode);
                first = Stopwatch.GetTimestamp();
            }
            else if (!stable && Stopwatch.GetElapsedTime(first) >= StablePeriod)
            {
                stable = true;
                onReceiving();
            }
            accept(sample, start);
        }
    }

    private static void Drain<T>(FrameDropQueue<T> queue, Action<T, CancellationToken> process, CancellationToken token)
    {
        while (!token.IsCancellationRequested && queue.TryDequeue(out var item, token))
            process(item, token);
    }

    private void ProcessVideo(CapturedFrame frame, CancellationToken token)
    {
        if (_videoEncoder is { } encoder)
        {
            var start = TranscodeMetricsReporter.Now;
            PublishEncoded(encoder.Encode(frame), VideoIndex, _videoMetrics, start);
            return;
        }

        var packet = PooledMediaPacket.Create(frame.Data, frame.Format.Codec!.Value, VideoIndex, frame.Timestamp, frame.IsKey);
        if (_videoTranscoder is not { } transcoder)
        {
            Publish(packet, VideoIndex);
            return;
        }

        try
        {
            foreach (var output in transcoder.Process(packet, token))
                Publish(output, VideoIndex);
        }
        finally
        {
            packet.ReleaseReference();
        }
    }

    private void ProcessAudio(CapturedAudio chunk, CancellationToken token)
    {
        var start = TranscodeMetricsReporter.Now;
        PublishEncoded(_audioEncoder!.Encode(chunk), AudioIndex, _audioMetrics, start);
    }

    /// <summary> Длительность метрики - весь вызов энкодера, как в транскодерах </summary>
    private void PublishEncoded(IReadOnlyList<PooledMediaPacket> packets, int index, TranscodeMetricsReporter metrics, long start)
    {
        foreach (var packet in packets)
        {
            metrics.Encoded(packet.DataLength, start);
            Publish(packet, index);
        }
    }

    private void RecordRead(int index, int bytes, long start) => _metricsSink?.Record(new SourceReadMetric
    {
        Channel = Path,
        TrackIndex = index,
        TimestampTicks = Stopwatch.GetTimestamp(),
        Bytes = bytes,
        ReadDurationTicks = Stopwatch.GetTimestamp() - start
    });

    /// <summary> Кадры, отброшенные очередью: обработка не успевает за устройством </summary>
    private void RecordDrops(int index, int count)
    {
        if (count > 0)
            _metricsSink?.Record(new SourceDropMetric
            {
                Channel = Path,
                TrackIndex = index,
                TimestampTicks = Stopwatch.GetTimestamp(),
                Count = count
            });
    }

    private void Publish(PooledMediaPacket packet, int index)
    {
        packet.StreamIndex = index;
        if (packet.Timestamp > _published[index])
            _published[index] = packet.Timestamp;
        _channel!.Publish(packet);
    }

    /// <summary>
    /// Метки драйвера -> шкала источника. Первый кадр трека получает время своего прихода от начала
    /// сессии плюс origin, дальше идут шаги драйвера: так треки разных устройств сходятся.
    /// </summary>
    private sealed class TrackClock(TimeSpan origin, long sessionStarted)
    {
        private TimeSpan? _offset;

        public TimeSpan Map(TimeSpan driverTimestamp, bool isMonotonic)
        {
            // Linux Stopwatch and the negotiated ALSA/V4L2 timestamps use CLOCK_MONOTONIC.
            // Subtract one session epoch for both tracks, preserving their capture-time offset.
            if (isMonotonic)
                return origin + driverTimestamp - Stopwatch.GetElapsedTime(0, sessionStarted);

            _offset ??= origin + Stopwatch.GetElapsedTime(sessionStarted) - driverTimestamp;
            return driverTimestamp + _offset.Value;
        }
    }
}
