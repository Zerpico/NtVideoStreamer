namespace NtStreamer.Client.Shared;

/// <summary>Имена, общие для всех хостов (заголовки окна и вкладки, каталог данных).</summary>
public static class AppInfo
{
    public const string Name = "NtStreamer";

    /// <summary>Каталог в данных приложения, где оно хранит свои файлы.</summary>
    public const string DataFolderName = Name;

    /// <summary>Заголовок окна или вкладки браузера, например "Каналы - NtStreamer".</summary>
    public static string FormatTitle(string? pageTitle) =>
        string.IsNullOrEmpty(pageTitle) || pageTitle == Name ? Name : $"{pageTitle} - {Name}";
}
