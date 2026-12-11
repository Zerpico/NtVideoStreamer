using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Abstractions;

public interface IChannelService
{
    Task<IReadOnlyList<ChannelState>> GetAllChannelsAsync(CancellationToken ct);
    Task<ChannelState?> GetChannelAsync(string path, CancellationToken ct);
    Task<bool> EnableAsync(string path, CancellationToken ct);
    Task<bool> DisableAsync(string path, CancellationToken ct);
    Task<ChannelState?> AddSourceAsync(SourceConfig config, CancellationToken ct);
    Task<bool> RemoveSourceAsync(string path, CancellationToken ct);
    Task<ChannelState?> UpdateSourceAsync(string path, SourceConfig newConfig, CancellationToken ct);
}

public sealed record ChannelState(
    SourceConfig Source,
    IMediaChannel? ActiveChannel, ChannelStatus Status);
