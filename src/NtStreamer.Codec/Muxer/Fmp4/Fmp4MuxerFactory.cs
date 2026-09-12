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
/// через MSE не декодируют — поэтому здесь их нет. VP9 в fMP4 играет в основном Chrome;
/// он включён, чтобы каналы VP9+AAC вообще могли получить звук (WebM не умеет AAC).
/// Клиент проверяет реальную поддержку и при отказе деградирует до WebM/видео-без-звука.
/// MP3/MP2 (mp4a.6B) в MSE поддержаны в основном Chromium; единый SourceBuffer-MIME с
/// неподдерживаемым кодеком браузеры отклоняют целиком. Провайдер всё равно их объявляет:
/// клиент запрашивает поднабор треков (<c>?tracks=</c>), поэтому на неподдерживающем
/// браузере получает видео без звука, а не ошибку.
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
        CodecType.H264 or CodecType.HEVC or CodecType.VP9 or
        CodecType.AAC or CodecType.OPUS or
        CodecType.MP3 or CodecType.MP2;

    public string BuildPath(string channelPath) =>
        $"/mse/{Container}/{Uri.EscapeDataString(channelPath.Trim('/'))}";

    public IMseMuxer Create(Action<byte[]> onSegmentReady) =>
        new Fmp4Muxer(_maxFragmentLengthInMs, onSegmentReady);
}
