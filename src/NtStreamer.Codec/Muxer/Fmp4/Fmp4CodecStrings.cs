using System.Globalization;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// Построение RFC 6381 codec-строк для fMP4/MSE из состояния треков.
/// Сервер отдаёт готовый mime клиенту, поэтому клиенту не нужно парсить init-сегмент.
/// </summary>
internal static class Fmp4CodecStrings
{
    /// <summary>
    /// Codec-строка для трека либо null, если конфиг ещё не разобран
    /// (у live-источников SPS/профиль появляются не сразу).
    /// </summary>
    public static string? TryBuild(MediaTrack track) => track switch
    {
        H264Track h264 => TryBuildAvc(h264),
        H265Track h265 => TryBuildHevc(h265),
        Media.Vp9Track vp9 => TryBuildVp9(vp9),
        AACTrack => "mp4a.40.2",
        Media.Mp3Track => "mp4a.6B",
        OpusTrack => "opus",
        _ => null,
    };

    /// <summary>avc1.PPCCLL — profile_idc / constraint flags / level_idc из SPS.</summary>
    private static string? TryBuildAvc(H264Track track)
    {
        var sps = track.Sps;
        // SPS NAL: [0]=NAL header, [1]=profile_idc, [2]=constraint flags, [3]=level_idc.
        if (sps is null || sps.Length < 4)
            return null;

        return string.Create(CultureInfo.InvariantCulture,
            $"avc1.{sps[1]:x2}{sps[2]:x2}{sps[3]:x2}");
    }

    /// <summary>
    /// hvc1.[space]profile.compat.[tier]level — по ISO/IEC 14496-15.
    /// compat — hex от compatibility flags с обратным порядком бит, без старших нулей.
    /// </summary>
    private static string? TryBuildHevc(H265Track track)
    {
        if (track.ProfileId is not { } profileId || track.LevelId is not { } levelId)
            return null;

        var profileSpace = track.ProfileSpace ?? 0;
        var tierFlag = track.TierFlag ?? 0;
        var compat = track.CompatibilityFlags ?? 0;

        uint reversed = 0;
        for (int i = 0; i < 32; i++)
            reversed = (reversed << 1) | ((compat >> i) & 1);

        var spacePrefix = profileSpace == 0 ? string.Empty : ((char)('A' + profileSpace - 1)).ToString();
        var tier = tierFlag == 0 ? 'L' : 'H';

        return string.Create(CultureInfo.InvariantCulture,
            $"hvc1.{spacePrefix}{profileId}.{reversed:x}.{tier}{levelId}");
    }

    /// <summary>vp09.PP.LL.DD — профиль/уровень/битность. Уровень и битность берём типовые.</summary>
    private static string? TryBuildVp9(Media.Vp9Track track)
    {
        if (track.Width <= 0 || track.Height <= 0)
            return null;

        // Уровень по разрешению не вычисляем: браузеры принимают консервативный 3.1 (31),
        // битность 8 (profile 0/1). Профиль — реальный, из keyframe.
        return string.Create(CultureInfo.InvariantCulture,
            $"vp09.{track.Profile:00}.31.08");
    }
}
