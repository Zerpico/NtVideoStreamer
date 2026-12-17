using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Delivery.Common.Selection;

namespace NtStreamer.Delivery.Hls;

/// <summary>Провайдер доставки HLS через обычные HTTP-ссылки.</summary>
public sealed class HlsDeliveryProvider : IStreamDeliveryProvider
{
    public string Id => "hls";
    public StreamTransport Transport => StreamTransport.Http;
    public StreamContainer? Container => StreamContainer.Fmp4;

    public bool CanDeliver(MediaTrack track) => Fmp4TrackSelection.CanDeliver(track);

    public IReadOnlyList<MediaTrack> SelectTracks(IMediaChannel channel) =>
        Fmp4TrackSelection.Select(channel);

    public string BuildPath(string channelPath) =>
        $"/hls/{Uri.EscapeDataString(channelPath.Trim('/'))}/master.m3u8";
}
