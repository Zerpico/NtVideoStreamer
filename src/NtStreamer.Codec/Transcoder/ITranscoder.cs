using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Transcoder;

/// <summary>
/// Транскодер на один трек: ест исходные пакеты, отдаёт перекодированные в целевом кодеке.
/// Один входной пакет может дать 0+ выходных (латентность энкодера, audio re-framing)
/// </summary>
public interface ITranscoder : IDisposable
{
    /// <summary> Stream index, который обслуживает транскодер </summary>
    int StreamIndex { get; }

    /// <summary> Кодек, который выдаёт транскодер </summary>
    CodecType TargetCodec { get; }

    /// <summary>
    /// Транскодит один пакет. Владение packet остаётся у вызывающего; возвращённые пакеты
    /// тоже его (refcount 1).
    /// </summary>
    IReadOnlyList<PooledMediaPacket> Process(PooledMediaPacket packet, CancellationToken cancellationToken);

    /// <summary>Досливает всё, что закодилилось внутри декодера/энкодера, в конце потока.</summary>
    IReadOnlyList<PooledMediaPacket> Flush(CancellationToken cancellationToken);
}
