using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Decoder;
using NtStreamer.Codec.Models;
using NtStreamer.Codec.Types;
using NtStreamer.Core.Models;
using NtStreamer.Codec.Encoder;
using NtStreamer.Codec.Demuxer.FFmpegUtils;

namespace NtStreamer.Codec.Transcoder;

/// <summary>
/// Coordinates the audio transcoding chain: decode -> encode. The encoder resamples internally when the decoded
/// frame's format differs from what it needs (mirroring how <see cref="Encoder.VideoEncoder"/> scales video), so this
/// coordinator just wires the decoder to the encoder. A/V stays in sync because output timestamps are derived from a
/// monotonic sample counter.
/// </summary>
internal sealed class AudioTranscoder : ITranscoder
{
    private readonly ILogger<AudioTranscoder> _logger;
    private readonly AudioDecoder _decoder;
    private readonly AudioEncoder _encoder;
    private readonly AudioDecoderParameter _decoderParam;
    private readonly TranscodeMetricsReporter? _metrics;
    private bool _decoderInitialized;
    private bool _disposed;

    public AudioTranscoder(
        int streamIndex,
        AudioDecoderParameter decoderParam,
        AudioEncoderParameter encoderParam,
        ILoggerFactory loggerFactory,
        TranscodeMetricsReporter? metrics = null)
    {
        StreamIndex = streamIndex;
        TargetCodec = encoderParam.Codec.ToCodecType();
        _decoderParam = decoderParam;
        _metrics = metrics;
        _logger = loggerFactory.CreateLogger<AudioTranscoder>();

        _decoder = new AudioDecoder();
        _encoder = new AudioEncoder(loggerFactory);

        try
        {
            _encoder.Initialize(encoderParam);

            _logger.LogInformation(
                "Audio transcoder ready: {Source} {SR} Hz {Ch} ch -> {Target} {TSR} Hz {TCh} ch",
                decoderParam.CodecId, decoderParam.AudioParameter.SampleRate, decoderParam.AudioParameter.Channels,
                encoderParam.Codec, encoderParam.AudioParameter.SampleRate, encoderParam.AudioParameter.Channels);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int StreamIndex { get; }

    public CodecType TargetCodec { get; }

    /// <summary> The exact codec config (AAC AudioSpecificConfig, etc.) produced by the encoder, for the output track. </summary>
    public byte[] TargetExtradata => _encoder.GetExtradata();

    public IReadOnlyList<PooledMediaPacket> Process(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        var outputs = new List<PooledMediaPacket>();

        EnsureDecoder();

        var inputPacket = FfMediaPacket.Create(packet.Data, packet.Timestamp);
        if (inputPacket == null)
            return outputs;

        inputPacket.StreamIndex = packet.StreamIndex;

        try
        {
            if (!_decoder.SendPacket(inputPacket))
                return outputs;

            DrainDecoder(packet.Timestamp, outputs, cancellationToken);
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
        if (!_decoderInitialized)
            return outputs;

        _decoder.SendEof();
        DrainDecoder(TimeSpan.Zero, outputs, cancellationToken);

        // The encoder flushes its own resampler tail, FIFO tail and internal buffer.
        outputs.AddRange(_encoder.Flush(StreamIndex, cancellationToken));
        return outputs;
    }

    private void DrainDecoder(TimeSpan packetTimestamp, List<PooledMediaPacket> outputs, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var tDec = TranscodeMetricsReporter.Now;
            var frame = _decoder.ReceiveFrame(out var failed);
            if (frame == null)
            {
                if (failed)
                {
                    _logger.LogDebug("Audio decoder reported an error while draining");
                    _metrics?.DecodeFailed();
                }
                return;
            }
            _metrics?.Decoded(tDec);

            try
            {
                // The encoder resamples internally when the decoded frame's format differs from its target.
                var tEnc = TranscodeMetricsReporter.Now;
                var encoded = _encoder.Encode(frame, packetTimestamp.Ticks, StreamIndex, cancellationToken);
                foreach (var outPkt in encoded)
                    _metrics?.Encoded(outPkt.DataLength, tEnc);
                outputs.AddRange(encoded);
            }
            finally
            {
                frame.Dispose();
            }
        }
    }

    private void EnsureDecoder()
    {
        if (_decoderInitialized)
            return;

        _decoder.Initialize(_decoderParam);
        _decoderInitialized = true;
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
