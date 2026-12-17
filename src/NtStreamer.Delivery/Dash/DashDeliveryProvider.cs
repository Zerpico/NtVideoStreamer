using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;

namespace NtStreamer.Delivery.Dash;

/// <summary>Провайдер доставки DASH через существующий HTTP-слушатель.</summary>
public sealed class DashDeliveryProvider : IStreamDeliveryProvider
{
    public string Id => "dash";
    public StreamTransport Transport => StreamTransport.Http;
    public StreamContainer? Container => StreamContainer.Fmp4;

    public bool CanDeliver(MediaTrack track) => DashTrackSelection.CanDeliver(track);

    public IReadOnlyList<MediaTrack> SelectTracks(IMediaChannel channel) =>
        DashTrackSelection.Select(channel);

    public string BuildPath(string channelPath) =>
        $"/dash/{Uri.EscapeDataString(channelPath.Trim('/'))}/manifest.mpd";
}
