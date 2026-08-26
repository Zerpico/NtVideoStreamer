using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Transcoder;

/// <summary>
/// A per-track transcoder. Consumes source packets and produces re-encoded packets in the target codec.
/// A single input packet can yield zero or more output packets (encoder latency, audio re-framing).
/// </summary>
public interface ITranscoder : IDisposable
{
    /// <summary> The stream index this transcoder handles. </summary>
    int StreamIndex { get; }

    /// <summary> The codec the transcoder emits. </summary>
    CodecType TargetCodec { get; }

    /// <summary>
    /// Transcodes one input packet. Ownership of <paramref name="packet"/> stays with the caller.
    /// The returned packets are owned by the caller (each has an initial reference count of one).
    /// </summary>
    IReadOnlyList<PooledMediaPacket> Process(PooledMediaPacket packet, CancellationToken cancellationToken);

    /// <summary> Drains everything buffered inside the decoder/encoder at end-of-stream. </summary>
    IReadOnlyList<PooledMediaPacket> Flush(CancellationToken cancellationToken);
}
