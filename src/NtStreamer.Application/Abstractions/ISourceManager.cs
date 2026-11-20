using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.Abstractions;

public interface ISourceManager
{
    Task<IMediaProducer?> AttachAsync(SourceConfig config, CancellationToken ct);

    /// <summary>Останавливает и освобождает источник. false - остановить не удалось.</summary>
    Task<bool> DetachAsync(string path, CancellationToken ct);
}
