using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Muxer.Webm;

/// <summary>
/// Провайдер доставки «WebM через WebSocket/MSE». Единственный источник правды о том,
/// какие кодеки сервер отдаёт в WebM: VP8/VP9 (видео) и Opus/Vorbis (аудио).
/// VP8 в браузере воспроизводится только через WebM (не через fMP4).
/// </summary>
public sealed class WebmMuxerFactory : IMseMuxerFactory
{
    private readonly long _targetClusterDurationMs;

    public WebmMuxerFactory(IOptions<MuxerConfig> options)
    {
        _targetClusterDurationMs = options.Value.WebmClusterMs;
    }

    public string Id => "mse-webm";
    public string Transport => "ws";
    public string? Container => "webm";

    public bool CanDeliver(MediaTrack track) => track.CodecType is
        CodecType.VP8 or CodecType.VP9 or
        CodecType.OPUS or CodecType.VORBIS;

    public string BuildPath(string channelPath) =>
        $"/mse/{Container}/{Uri.EscapeDataString(channelPath.Trim('/'))}";

    public IMseMuxer Create(Action<byte[]> onSegmentReady) =>
        new WebmMuxer(_targetClusterDurationMs, onSegmentReady);
}
