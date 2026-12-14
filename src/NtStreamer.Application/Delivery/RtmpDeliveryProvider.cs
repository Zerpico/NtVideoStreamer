using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;

namespace NtStreamer.Application.Delivery;

/// <summary>
/// RTMP-доставка: классический FLV несёт только H.264 и AAC, причём не больше одного
/// трека каждого типа. Путь канонический - /live/{path}.
/// </summary>
internal sealed class RtmpDeliveryProvider : IStreamDeliveryProvider
{
    public string Id => "rtmp";

    public StreamTransport Transport => StreamTransport.Rtmp;

    public StreamContainer? Container => null;

    public bool CanDeliver(MediaTrack track) => RtmpTrackSelection.CanDeliver(track);

    public IReadOnlyList<MediaTrack> SelectTracks(IMediaChannel channel) => RtmpTrackSelection.Select(channel);

    public string BuildPath(string channelPath) => $"/live/{channelPath.Trim('/')}";
}
