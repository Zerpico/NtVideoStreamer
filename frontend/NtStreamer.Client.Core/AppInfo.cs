namespace NtStreamer.Client.Core;

/// <summary>Names shared by all head projects (window and tab titles, data folder, Android label).</summary>
public static class AppInfo
{
    public const string Name = "NtStreamer";

    /// <summary>Folder in the local app data where the app keeps its files.</summary>
    public const string DataFolderName = Name;

    /// <summary>Window or browser tab title for a page, e.g. "Channels - NtStreamer".</summary>
    public static string FormatTitle(string? pageTitle) =>
        string.IsNullOrEmpty(pageTitle) || pageTitle == Name ? Name : $"{pageTitle} - {Name}";
}
