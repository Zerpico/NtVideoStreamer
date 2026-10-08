using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Helpers;

/// <summary>Human-readable formatting of metric and file values; ported from the old web UI.</summary>
public static class FormatHelpers
{
    public static string FormatBytes(long bytes)
    {
        return bytes switch
        {
            >= 1_000_000_000 => $"{bytes / 1_000_000_000.0:F2} GB",
            >= 1_000_000 => $"{bytes / 1_000_000.0:F1} MB",
            >= 1_000 => $"{bytes / 1_000.0:F1} KB",
            _ => $"{bytes} B"
        };
    }

    public static string FormatBitrate(double bps)
    {
        return bps <= 0
            ? "-"
            : bps switch
            {
                >= 1_000_000 => $"{bps / 1_000_000:F1} Mbps",
                >= 1_000 => $"{bps / 1_000:F1} Kbps",
                _ => $"{bps:F0} bps"
            };
    }

    /// <summary>Битрейт в мегабитах/с как число - для оси Y графиков (нужен double, а не строка).</summary>
    public static double ToMbps(double bps)
    {
        return Math.Round(bps / 1_000_000.0, 3);
    }

    /// <summary>Частота в МГц -> "3.6 ГГц"; "-", если данных нет.</summary>
    public static string FormatMhz(double? mhz)
    {
        return mhz is > 0 ? $"{mhz.Value / 1000.0:0.0} ГГц" : "-";
    }

    /// <summary>Разрешение кадра -> "1920×1080"; "-", если размеры неизвестны.</summary>
    public static string FormatResolution(int width, int height)
    {
        return width > 0 && height > 0 ? $"{width}×{height}" : "-";
    }

    /// <summary>Частота кадров -> "25 fps"; пустая строка, если неизвестна.</summary>
    public static string FormatFrameRate(double fps)
    {
        return fps > 0 ? $"{fps:0.##} fps" : "";
    }

    /// <summary>Частота дискретизации -> "48000 Hz".</summary>
    public static string FormatSampleRate(int sampleRate)
    {
        return $"{sampleRate} Hz";
    }

    /// <summary>Число каналов -> "2 ch".</summary>
    public static string FormatChannels(int channels)
    {
        return $"{channels} ch";
    }

    /// <summary>Параметры видеодорожки -> "1920×1080, 25 fps" (fps опускается, если неизвестен).</summary>
    public static string FormatVideoDetails(int width, int height, double fps)
    {
        var resolution = FormatResolution(width, height);
        var frameRate = FormatFrameRate(fps);
        return frameRate.Length > 0 ? $"{resolution}, {frameRate}" : resolution;
    }

    /// <summary>Параметры аудиодорожки -> "48000 Hz, 2 ch".</summary>
    public static string FormatAudioDetails(int sampleRate, int channels)
    {
        return $"{FormatSampleRate(sampleRate)}, {FormatChannels(channels)}";
    }

    /// <summary>Длительность мс -> "HH:MM:SS"; "-", если нет данных.</summary>
    public static string FormatDuration(long ms)
    {
        if (ms <= 0)
        {
            return "-";
        }

        var t = TimeSpan.FromMilliseconds(ms);
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    }

    /// <summary>Длительность -> "1ч 5м" / "4м 3с" / "12с"; "-", если нет данных.</summary>
    public static string FormatDuration(TimeSpan? duration)
    {
        if (duration == null)
        {
            return "-";
        }

        TimeSpan d = duration.Value;
        return d.TotalHours >= 1 ? $"{(int)d.TotalHours}ч {d.Minutes}м" :
            d.TotalMinutes >= 1 ? $"{(int)d.TotalMinutes}м {d.Seconds}с" :
            $"{d.Seconds}с";
    }

    public static string FormatUptime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(seconds);
        if (ts.Days > 0)
        {
            return $"{ts.Days}д {ts.Hours}ч {ts.Minutes}м";
        }

        if (ts.Hours > 0)
        {
            return $"{ts.Hours}ч {ts.Minutes}м";
        }

        return $"{ts.Minutes}м {ts.Seconds}с";
    }

    /// <summary>Краткое описание файла хранилища: формат · битрейт · длительность · кодеки.</summary>
    public static string FormatFileSummary(UploadFileResponse file, bool includeSize = false)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(file.MediaInfo?.Format))
        {
            parts.Add(file.MediaInfo!.Format);
        }

        if (!string.IsNullOrWhiteSpace(file.MediaInfo?.Bitrate))
        {
            parts.Add(file.MediaInfo.Bitrate);
        }

        if (file.MediaInfo is { DurationMs: > 0 })
        {
            parts.Add(FormatDuration(file.MediaInfo.DurationMs));
        }

        if (includeSize)
        {
            parts.Add(FormatBytes(file.Length));
        }

        if (file.MediaInfo is not null)
        {
            parts.Add("(" + string.Join('/',
                file.MediaInfo.Streams.Select(x => x.Codec.ToString())) + ")");
        }

        return string.Join(" · ", parts);
    }
}
