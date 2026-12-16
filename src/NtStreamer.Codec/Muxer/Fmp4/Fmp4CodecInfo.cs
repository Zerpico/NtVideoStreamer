using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// Публичные запросы к fMP4-конфигурации для протокольных слоёв доставки (DASH/HLS).
/// Детали работы с Mp4BoxKit остаются внутренними для NtStreamer.Codec.
/// </summary>
public static class Fmp4CodecInfo
{
    public static bool CanConfigure(MediaTrack track) => Fmp4CodecSetup.CanConfigure(track);

    public static string? TryGetCodecString(MediaTrack track) => Fmp4CodecStrings.TryBuild(track);

    public static bool IsRandomAccess(MediaTrack track, ReadOnlyMemory<byte> data) =>
        Fmp4CodecSetup.DetectRandomAccess(track.CodecType, data);
}
