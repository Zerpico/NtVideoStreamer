using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Decoder;
using NtStreamer.Codec.Encoder;
using NtStreamer.Codec.Hardware;
using NtStreamer.Codec.Models;
using NtStreamer.Codec.Types;
using NtStreamer.Core.Models;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Demuxer.Helpers;

namespace NtStreamer.Codec.Transcoder;

/// <summary>
/// Гоняет видео-цепочку: decode -> (scale внутри энкодера) -> encode. Hardware acceleration
/// выбирается автоматически, и по возможности вся цепочка остаётся на одном устройстве.
/// Ресайз делает встроенный Scaler.VideoScale у энкодера
/// </summary>
internal sealed class VideoTranscoder : ITranscoder
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<VideoTranscoder> _logger;
    private readonly VideoEncoder _encoder;
    private readonly int _sourceWidth;
    private readonly int _sourceHeight;
    private readonly int _targetWidth;
    private readonly int _targetHeight;
    private readonly TranscodeMetricsReporter? _metrics;

    // Декодер пересоздаётся на лету: при смене кодека на входе или когда HW-декодер не справился
    // с новым разрешением. Энкодер и выходной трек не меняются.
    private VideoDecoder _decoder;
    private CodecType _sourceCodec;
    private AVHWDeviceType _decodeDevice;
    private bool _decoderRecreated;
    private bool _recreatePending;

    private bool _disposed;

    public VideoTranscoder(
        int streamIndex,
        CodecType sourceCodec,
        CodecType targetCodec,
        int sourceWidth,
        int sourceHeight,
        double frameRate,
        int targetWidth,
        int targetHeight,
        BitrateRequest? rate,
        DeviceSelection deviceSelection,
        ILoggerFactory loggerFactory,
        TranscodeMetricsReporter? metrics = null)
    {
        StreamIndex = streamIndex;
        TargetCodec = targetCodec;
        _sourceCodec = sourceCodec;
        _decodeDevice = deviceSelection.DecodeDevice;
        _sourceWidth = sourceWidth;
        _sourceHeight = sourceHeight;
        _targetWidth = targetWidth;
        _targetHeight = targetHeight;
        _metrics = metrics;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<VideoTranscoder>();

        var fps = frameRate > 0 ? frameRate : 25;

        _decoder = new VideoDecoder(loggerFactory);
        _encoder = new VideoEncoder(loggerFactory);

        try
        {
            _decoder.Initialize(DecoderParameters());

            // The encoder is opened eagerly so its parameters (extradata) are available before the first frame.
            // The software encoder is offered the decoder pool's CPU format (NV12 in practice) as its input format:
            // when the encoder supports it, the hybrid download path needs no pixel conversion at all.
            _encoder.Initialize(
                new EncoderParameter(
                    new FrameParameter(targetWidth, targetHeight, AVPixelFormat.AV_PIX_FMT_YUV420P),
                    targetCodec.ToAvCodecId(),
                    Math.Round(fps, 2),
                    deviceSelection.EncodeDevice,
                    rate),
                _decoder.HwFramesCtx);

            _logger.LogInformation(
                "Video transcoder ready: {Source} {SW}x{SH} -> {Target} {TW}x{TH} (decode={DecDev}, encode={EncDev}, hybrid={Hybrid})",
                sourceCodec, sourceWidth, sourceHeight, targetCodec, targetWidth, targetHeight,
                deviceSelection.DecodeDevice, deviceSelection.EncodeDevice, deviceSelection.IsHybrid);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int StreamIndex { get; }

    public CodecType TargetCodec { get; }

    public IReadOnlyList<PooledMediaPacket> Process(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        var outputs = new List<PooledMediaPacket>();

        var inputPacket = FfMediaPacket.Create(packet.Data, packet.Timestamp);
        if (inputPacket == null)
            return outputs;

        inputPacket.StreamIndex = packet.StreamIndex;
        inputPacket.IsKeyPacket = packet.IsKeyPacket;

        try
        {
            if (packet.CodecType != CodecType.NONE && packet.CodecType != _sourceCodec)
            {
                // Новый кодек декодировать можно только с ключевого кадра.
                if (!packet.IsKeyPacket)
                    return outputs;

                _logger.LogInformation("Video track {Index}: source codec changed {Old} -> {New}, recreating decoder",
                    StreamIndex, _sourceCodec, packet.CodecType);
                _sourceCodec = packet.CodecType;
                RecreateDecoder(outputs, cancellationToken);
            }
            else if (_recreatePending && packet.IsKeyPacket)
            {
                RecreateDecoder(outputs, cancellationToken);
            }

            if (!Decode(inputPacket, outputs, cancellationToken) && packet.IsKeyPacket
                && _decodeDevice != AVHWDeviceType.AV_HWDEVICE_TYPE_NONE)
            {
                // HW-пул выделен под прежнее разрешение. Новый декодер выделит пул сам; не помог - программный.
                if (_decoderRecreated)
                    _decodeDevice = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE;

                _logger.LogWarning("Video track {Index}: hardware decoder failed on a key frame, recreating ({Device})",
                    StreamIndex, _decodeDevice);
                RecreateDecoder(outputs, cancellationToken);
                Decode(inputPacket, outputs, cancellationToken);
            }
        }
        finally
        {
            inputPacket.Dispose();
        }

        return outputs;
    }

    /// <returns>false - декодер не смог отдать кадр</returns>
    private bool Decode(FfMediaPacket inputPacket, List<PooledMediaPacket> outputs, CancellationToken cancellationToken)
    {
        var ok = true;

        // Re-send the same packet until the decoder accepts it (it may need to drain first).
        while (!_decoder.SendPacket(inputPacket))
        {
            ok &= DrainDecoder(outputs, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return ok;
        }

        return DrainDecoder(outputs, cancellationToken) && ok;
    }

    /// <summary>
    /// Дослать кадры из старого декодера в энкодер и открыть новый под текущие кодек и устройство.
    /// </summary>
    private void RecreateDecoder(List<PooledMediaPacket> outputs, CancellationToken cancellationToken)
    {
        _decoder.SendEof();
        DrainDecoder(outputs, cancellationToken);
        _decoder.Dispose();

        // Пул под новое разрешение декодер выделит сам после разбора битстрима.
        _decoder = new VideoDecoder(_loggerFactory);
        _decoder.Initialize(DecoderParameters(), preallocateHwFrames: false);
        _decoderRecreated = true;
        _recreatePending = false;
    }

    private DecoderParameter DecoderParameters() => new(
        new FrameParameter(_sourceWidth, _sourceHeight, AVPixelFormat.AV_PIX_FMT_YUV420P),
        _sourceCodec.ToAvCodecId(),
        _decodeDevice);

    public IReadOnlyList<PooledMediaPacket> Flush(CancellationToken cancellationToken)
    {
        var outputs = new List<PooledMediaPacket>();

        _decoder.SendEof();
        DrainDecoder(outputs, cancellationToken);

        foreach (var encoded in _encoder.Flush(cancellationToken))
        {
            var converted = ConvertToPooled(encoded);
            if (converted != null)
                outputs.Add(converted);
            encoded.Dispose();
        }

        return outputs;
    }

    /// <returns>false - декодер сообщил об ошибке</returns>
    private bool DrainDecoder(List<PooledMediaPacket> outputs, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var t0 = TranscodeMetricsReporter.Now;
            var frame = _decoder.ReceiveFrame(out var failed);
            if (frame == null)
            {
                if (failed)
                {
                    _logger.LogDebug("Video decoder reported an error while draining");
                    _metrics?.DecodeFailed();
                }
                return !failed;
            }
            _metrics?.Decoded(t0);

            ProcessFrame(frame, outputs, cancellationToken);
        }

        return true;
    }

    private void ProcessFrame(VideoFrame decoded, List<PooledMediaPacket> outputs, CancellationToken cancellationToken)
    {
        try
        {
            var t0 = TranscodeMetricsReporter.Now;
            var packets = _encoder.Encode(decoded, cancellationToken, out var encodeFailed);
            if (encodeFailed)
            {
                _logger.LogDebug("Video encoder reported an error");
                _metrics?.EncodeSkipped();

                // Пул нового HW-декодера не тот, на котором открыт HW-энкодер: на следующем
                // ключевом кадре переходим на программный декодер (кадры загрузит энкодер).
                if (_decoderRecreated && _decodeDevice != AVHWDeviceType.AV_HWDEVICE_TYPE_NONE)
                {
                    _decodeDevice = AVHWDeviceType.AV_HWDEVICE_TYPE_NONE;
                    _recreatePending = true;
                }
            }

            foreach (var encoded in packets)
            {
                var converted = ConvertToPooled(encoded);
                if (converted != null)
                {
                    _metrics?.Encoded(converted.DataLength, t0);
                    outputs.Add(converted);
                }
                encoded.Dispose();
            }
        }
        finally
        {
            decoded.Dispose();
        }
    }

    private PooledMediaPacket? ConvertToPooled(FfMediaPacket encoded)
    {
        var data = encoded.Data;
        if (data.IsEmpty)
            return null;

        var timestamp = encoded.CodecTimeBase != null
            ? encoded.Timestamp.ToTimeSpanExact(encoded.CodecTimeBase.Value)
            : TimeSpan.FromTicks(encoded.Timestamp);

        var pooled = PooledMediaPacket.Create(data, TargetCodec, StreamIndex, timestamp, encoded.IsKeyPacket);

        if (encoded.CodecTimeBase != null && encoded.Duration > 0)
            pooled.Duration = encoded.Duration.ToTimeSpanExact(encoded.CodecTimeBase.Value);

        return pooled;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _encoder.Dispose();
        _decoder.Dispose();
    }
}
