using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// Провайдер доставки "fMP4 через WebSocket/MSE", источник правды о кодеках fMP4 для браузера.
/// Браузеры не декодируют MJPEG/MPEG-2/MPEG-4 через MSE, поэтому их тут нет. VP9 (в основном
/// Chrome) включён, чтобы VP9+AAC каналы получили звук (WebM не умеет AAC); MP3/MP2 (mp4a.6B)
/// поддержан в основном Chromium - провайдер их объявляет, клиент сам запрашивает поднабор треков
/// </summary>
public sealed class Fmp4MuxerFactory : IMseMuxerFactory
{
    private readonly ulong _maxFragmentLengthInMs;

    public Fmp4MuxerFactory(IOptions<MuxerConfig> options)
    {
        _maxFragmentLengthInMs = options.Value.Fmp4FragmentMs;
    }

    public string Id => "mse-fmp4";
    public StreamTransport Transport => StreamTransport.Ws;
    public StreamContainer? Container => StreamContainer.Fmp4;

    public bool CanDeliver(MediaTrack track) =>
        StreamCodecCatalog.CanDeliver(StreamContainer.Fmp4, track.CodecType);

    public string BuildPath(string channelPath) =>
        $"/mse/{Container}/{Uri.EscapeDataString(channelPath.Trim('/'))}";

    public IMseMuxer Create(Action<byte[]> onSegmentReady) =>
        new Fmp4Muxer(_maxFragmentLengthInMs, onSegmentReady);
}
