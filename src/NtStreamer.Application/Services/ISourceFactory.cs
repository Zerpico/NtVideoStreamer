using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.Services;

public interface ISourceFactory
{
    IMediaProducer Create(SourceConfig config);
}
