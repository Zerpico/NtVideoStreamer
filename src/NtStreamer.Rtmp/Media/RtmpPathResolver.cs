namespace NtStreamer.Rtmp.Media;

/// <summary>
/// Превращает пару app/playpath из RTMP-команд в путь канала.
/// Канонический адрес — rtmp://host/live/{path}; короткая форма rtmp://host/{path} тоже принимается.
/// </summary>
public static class RtmpPathResolver
{
    public const string CanonicalApp = "live";

    public static string? Resolve(string? app, string? playpath)
    {
        var normalizedApp = Normalize(app);
        var normalizedPlaypath = Normalize(playpath);

        string path;
        if (normalizedApp.Length == 0)
        {
            path = normalizedPlaypath;
        }
        else if (normalizedApp.Equals(CanonicalApp, StringComparison.OrdinalIgnoreCase))
        {
            path = normalizedPlaypath;
        }
        else if (normalizedApp.StartsWith(CanonicalApp + "/", StringComparison.OrdinalIgnoreCase))
        {
            var tail = normalizedApp[(CanonicalApp.Length + 1)..];
            path = normalizedPlaypath.Length == 0 ? tail : tail + "/" + normalizedPlaypath;
        }
        else if (normalizedPlaypath.Length == 0)
        {
            path = normalizedApp;
        }
        else
        {
            path = normalizedApp + "/" + normalizedPlaypath;
        }

        path = TrimSlashes(path);
        return path.Length == 0 ? null : path;
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var query = value.IndexOf('?');
        if (query >= 0)
            value = value[..query];

        value = value.Trim();
        try
        {
            value = Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            // Битое процентное кодирование: используем строку как есть.
        }

        return TrimSlashes(value);
    }

    private static string TrimSlashes(string value) => value.Trim().Trim('/').Trim('\\');
}
