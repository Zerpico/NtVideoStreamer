using Microsoft.AspNetCore.SignalR;
using NtStreamer.Application.Abstractions;
using NtStreamer.Http.Mappers;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Http.Realtime;

/// <summary>
/// Каналы: снимок по запросу и события изменений всем подключённым.
/// Подписка не нужна - список каналов один на сервер.
/// </summary>
public sealed class ChannelsHub : Hub<IChannelsClient>, IChannelsHub
{
    private readonly IChannelService _channels;

    public ChannelsHub(IChannelService channels) => _channels = channels;

    public async Task<IReadOnlyList<ChannelInfoResponse>> GetChannels(CancellationToken cancellationToken)
    {
        IReadOnlyList<ChannelState> states = await _channels.GetAllChannelsAsync(cancellationToken);
        return states
            .Select(state => DtoMapper.ToChannelInfo(state.Source, state.ActiveChannel, legacySizes: false))
            .ToList();
    }
}
