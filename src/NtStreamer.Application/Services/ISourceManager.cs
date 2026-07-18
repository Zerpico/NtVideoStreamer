using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.Services;

public interface ISourceManager
{
    IReadOnlyList<SourceConfig> Sources { get; }
    Task<IReadOnlyList<SourceConfig>> StartAllAsync(CancellationToken ct);
    Task<IMediaProducer?> AttachAsync(SourceConfig config, CancellationToken ct);
    Task DetachAsync(string path, CancellationToken ct);
}
