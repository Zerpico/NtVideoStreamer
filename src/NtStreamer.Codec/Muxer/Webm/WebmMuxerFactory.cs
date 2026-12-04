using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;

namespace NtStreamer.Codec.Muxer.Webm;

/// <summary>
/// Провайдер доставки "WebM через WebSocket/MSE". Единственный источник правды о том,
/// какие кодеки сервер отдаёт в WebM: VP8/VP9 (видео) и Opus/Vorbis (аудио).
/// VP8 в браузере играет только через WebM (не через fMP4)
/// </summary>
public sealed class WebmMuxerFactory : IMseMuxerFactory
{
    private readonly long _targetClusterDurationMs;

    public WebmMuxerFactory(IOptions<MuxerConfig> options)
    {
        _targetClusterDurationMs = options.Value.WebmClusterMs;
    }

    public string Id => "mse-webm";
    public StreamTransport Transport => StreamTransport.Ws;
    public StreamContainer? Container => StreamContainer.Webm;

    public bool CanDeliver(MediaTrack track) =>
        StreamCodecCatalog.CanDeliver(StreamContainer.Webm, track.CodecType);

    public string BuildPath(string channelPath) =>
        $"/mse/{Container}/{Uri.EscapeDataString(channelPath.Trim('/'))}";

    public IMseMuxer Create(Action<byte[]> onSegmentReady) =>
        new WebmMuxer(_targetClusterDurationMs, onSegmentReady);
}
