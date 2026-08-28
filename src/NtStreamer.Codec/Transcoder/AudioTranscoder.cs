using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Transcoder.Decoder;
using NtStreamer.Codec.Transcoder.Encoder;
using NtStreamer.Codec.Transcoder.Scaler;
using NtStreamer.Codec.Transcoder.Types;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Transcoder;

/// <summary>
/// Coordinates the audio transcoding chain: decode -> resample -> encode.
/// The resampler brings decoded audio into the exact sample format / rate / channel layout the encoder wants,
/// which keeps A/V in sync because output timestamps are derived from a monotonic sample counter.
/// </summary>
public sealed class AudioTranscoder : ITranscoder
{
    private readonly ILogger<AudioTranscoder> _logger;
    private readonly AudioDecoder _decoder;
    private readonly AudioResampler _resampler;
    private readonly AudioEncoder _encoder;
    private readonly byte[] _extradata;

    private readonly CodecType _sourceCodec;
    private readonly int _sourceSampleRate;
    private readonly int _sourceChannels;
    private bool _decoderInitialized;
    private bool _disposed;

    public AudioTranscoder(
        int streamIndex,
        CodecType sourceCodec,
        CodecType targetCodec,
        int sourceSampleRate,
        int sourceChannels,
        int targetSampleRate,
        int targetChannels,
        int? audioBitrate,
        byte[] extradata,
        ILoggerFactory loggerFactory)
    {
        StreamIndex = streamIndex;
        TargetCodec = targetCodec;
        _sourceCodec = sourceCodec;
        _sourceSampleRate = sourceSampleRate;
        _sourceChannels = sourceChannels;
        _extradata = extradata;
        _logger = loggerFactory.CreateLogger<AudioTranscoder>();

        _decoder = new AudioDecoder();
        _resampler = new AudioResampler();
        _encoder = new AudioEncoder(loggerFactory.CreateLogger<AudioEncoder>());

        try
        {
            _encoder.Initialize(targetCodec, targetSampleRate, targetChannels, audioBitrate);
            _resampler.SetOutputFormat(_encoder.SampleFormat, targetSampleRate, targetChannels);

            _logger.LogInformation(
                "Audio transcoder ready: {Source} {SR} Hz {Ch} ch -> {Target} {TSR} Hz {TCh} ch",
                sourceCodec, sourceSampleRate, sourceChannels, targetCodec, targetSampleRate, targetChannels);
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

        // Flush the resampler tail through the encoder.
        var tail = _resampler.Flush();
        if (tail != null)
        {
            outputs.AddRange(_encoder.Encode(tail, 0, StreamIndex, cancellationToken));
            tail.Dispose();
        }

        outputs.AddRange(_encoder.Flush(StreamIndex, cancellationToken));
        return outputs;
    }

    private void DrainDecoder(TimeSpan packetTimestamp, List<PooledMediaPacket> outputs, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var frame = _decoder.ReceiveFrame();
            if (frame == null)
                return;

            try
            {
                var resampled = _resampler.Convert(frame);
                try
                {
                    outputs.AddRange(_encoder.Encode(resampled, packetTimestamp.Ticks, StreamIndex, cancellationToken));
                }
                finally
                {
                    resampled.Dispose();
                }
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

        _decoder.Initialize(_sourceCodec, _sourceSampleRate, _sourceChannels, _extradata);
        _decoderInitialized = true;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _encoder.Dispose();
        _resampler.Dispose();
        _decoder.Dispose();
    }
}
