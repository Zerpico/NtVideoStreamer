using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// Провайдер доставки «fMP4 через WebSocket/MSE». Единственный источник правды о том,
/// какие кодеки сервер отдаёт в fMP4 для браузера.
///
/// Важно: SharpMP4 технически умеет класть в MP4 и MJPEG/MPEG-2/MPEG-4, но браузеры их
/// через MSE не декодируют — поэтому здесь их нет. VP9 в fMP4 играет только в Chrome,
/// и для него есть более совместимый WebM-провайдер, поэтому VP9 сюда не включаем.
/// MP3 (mp4a.6B) в MSE поддерживают только свежие Chromium, Firefox/Safari его не играют;
/// единый SourceBuffer-MIME с неподдерживаемым кодеком отклоняется целиком (вместе с
/// рабочим видео), поэтому MP3 в браузерную доставку не включаем — он остаётся в RTSP/архиве.
/// </summary>
public sealed class Fmp4MuxerFactory : IMseMuxerFactory
{
    private readonly ulong _maxFragmentLengthInMs;

    public Fmp4MuxerFactory(IOptions<MuxerConfig> options)
    {
        _maxFragmentLengthInMs = options.Value.Fmp4FragmentMs;
    }

    public string Id => "mse-fmp4";
    public string Transport => "ws";
    public string? Container => "fmp4";

    public bool CanDeliver(MediaTrack track) => track.CodecType is
        CodecType.H264 or CodecType.HEVC or
        CodecType.AAC or CodecType.OPUS;

    public string BuildPath(string channelPath) =>
        $"/mse/{Container}/{Uri.EscapeDataString(channelPath.Trim('/'))}";

    public IMseMuxer Create(Action<byte[]> onSegmentReady) =>
        new Fmp4Muxer(_maxFragmentLengthInMs, onSegmentReady);
}
