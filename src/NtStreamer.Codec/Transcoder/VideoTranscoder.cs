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
/// Coordinates the video transcoding chain: decode -> (scale, inside the encoder) -> encode.
/// Hardware acceleration is selected automatically and, whenever possible, the whole chain stays on one device.
/// Resizing is handled by the encoder's built-in <see cref="Scaler.VideoScale"/>.
/// </summary>
internal sealed class VideoTranscoder : ITranscoder
{
    private readonly ILogger<VideoTranscoder> _logger;
    private readonly VideoDecoder _decoder;
    private readonly VideoEncoder _encoder;
    private readonly CodecType _sourceCodec;
    private readonly int _targetWidth;
    private readonly int _targetHeight;
    private readonly TranscodeMetricsReporter? _metrics;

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
        int? videoBitrate,
        DeviceSelection deviceSelection,
        ILoggerFactory loggerFactory,
        TranscodeMetricsReporter? metrics = null)
    {
        StreamIndex = streamIndex;
        TargetCodec = targetCodec;
        _sourceCodec = sourceCodec;
        _targetWidth = targetWidth;
        _targetHeight = targetHeight;
        _metrics = metrics;
        _logger = loggerFactory.CreateLogger<VideoTranscoder>();

        var fps = frameRate > 0 ? frameRate : 25;

        _decoder = new VideoDecoder(loggerFactory);
        _encoder = new VideoEncoder(loggerFactory);

        try
        {
            _decoder.Initialize(new DecoderParameter(
                new FrameParameter(sourceWidth, sourceHeight, AVPixelFormat.AV_PIX_FMT_YUV420P),
                sourceCodec.ToAvCodecId(),
                deviceSelection.DecodeDevice));

            // The encoder is opened eagerly so its parameters (extradata) are available before the first frame.
            // The software encoder is offered the decoder pool's CPU format (NV12 in practice) as its input format:
            // when the encoder supports it, the hybrid download path needs no pixel conversion at all.
            _encoder.Initialize(
                new EncoderParameter(
                    new FrameParameter(targetWidth, targetHeight, AVPixelFormat.AV_PIX_FMT_YUV420P),
                    targetCodec.ToAvCodecId(),
                    Math.Round(fps, 2),
                    deviceSelection.EncodeDevice,
                    videoBitrate),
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
            // Re-send the same packet until the decoder accepts it (it may need to drain first).
            while (!_decoder.SendPacket(inputPacket))
            {
                DrainDecoder(outputs, cancellationToken);
                if (cancellationToken.IsCancellationRequested)
                    return outputs;
            }

            DrainDecoder(outputs, cancellationToken);
        }
        finally
        {
            inputPacket.Dispose();
        }

        return outputs;
    }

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

    private void DrainDecoder(List<PooledMediaPacket> outputs, CancellationToken cancellationToken)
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
                return;
            }
            _metrics?.Decoded(t0);

            ProcessFrame(frame, outputs, cancellationToken);
        }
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
