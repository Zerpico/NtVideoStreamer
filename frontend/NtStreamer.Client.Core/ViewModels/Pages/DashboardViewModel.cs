using System.Collections.Generic;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.ViewModels.Pages;

// Placeholder: static sample data until the server API exists.
public sealed class DashboardViewModel : ServerPageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "dashboard";

    public IReadOnlyList<StatCard> Cards { get; } =
    [
        new("Channels", "12", "10 online, 2 offline"),
        new("Viewers", "48", "peak 73 today"),
        new("CPU", "23 %", "8 cores"),
        new("GPU", "41 %", "NVENC: 3 sessions"),
    ];

    public IReadOnlyList<LogEntry> RecentEvents { get; } =
    [
        new("17:04", "Info", "Channel \"Camera 1\" started"),
        new("16:58", "Warning", "Channel \"Lobby\" reconnecting"),
        new("16:40", "Info", "File \"intro.mp4\" uploaded"),
        new("16:12", "Error", "Channel \"Parking\" source unavailable"),
    ];
}
