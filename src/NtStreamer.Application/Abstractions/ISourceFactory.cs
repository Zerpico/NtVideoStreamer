using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.Abstractions;

public interface ISourceFactory
{
    Task<IMediaProducer> CreateAsync(SourceConfig config, CancellationToken cancellationToken = default);
}
