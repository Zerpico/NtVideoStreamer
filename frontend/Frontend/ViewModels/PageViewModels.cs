using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Frontend.ViewModels;

// Placeholder page view models with static sample data. Real logic will come later.

public record StatCard(string Title, string Value, string Caption);

public record ChannelItem(string Name, string Source, string Codec, string Status, bool IsOnline);

public record StorageFile(string Name, string Size, string Modified);

public record MetricItem(string Name, double Value, string Text);

public record LogEntry(string Time, string Level, string Message);

public class DashboardViewModel : ViewModelBase
{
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

public class ChannelsViewModel : ViewModelBase
{
    public IReadOnlyList<ChannelItem> Channels { get; } =
    [
        new("Camera 1", "rtsp://10.0.0.11/stream", "H.264 1080p", "Online", true),
        new("Camera 2", "rtsp://10.0.0.12/stream", "H.265 4K", "Online", true),
        new("Lobby", "rtsp://10.0.0.20/live", "H.264 720p", "Reconnecting", false),
        new("Parking", "rtsp://10.0.0.31/main", "H.264 1080p", "Offline", false),
        new("Intro loop", "file://storage/intro.mp4", "H.264 1080p", "Online", true),
    ];
}

public class StorageViewModel : ViewModelBase
{
    public string UsedSpace => "124.5 GB of 512 GB";

    public double UsedPercent => 24.3;

    public IReadOnlyList<StorageFile> Files { get; } =
    [
        new("intro.mp4", "84.2 MB", "07.05.2026 18:29"),
        new("promo_2026.mkv", "1.2 GB", "28.09.2026 13:25"),
        new("background.mp4", "312 MB", "14.08.2026 22:11"),
        new("test_pattern.ts", "45.0 MB", "23.07.2026 20:08"),
    ];
}

public class ServerMonitorViewModel : ViewModelBase
{
    public IReadOnlyList<MetricItem> Metrics { get; } =
    [
        new("CPU", 23, "23 %"),
        new("Memory", 61, "9.8 / 16 GB"),
        new("GPU", 41, "41 %"),
        new("GPU memory", 35, "2.8 / 8 GB"),
        new("Network in", 18, "180 Mbit/s"),
        new("Network out", 52, "520 Mbit/s"),
    ];
}

public class DiagnosticsViewModel : ViewModelBase
{
    public IReadOnlyList<LogEntry> Logs { get; } =
    [
        new("17:04:12", "Info", "Pipeline for \"Camera 1\" created"),
        new("17:03:58", "Debug", "Decoder: h264_cuvid"),
        new("16:58:31", "Warning", "RTSP timeout, retry 1/5"),
        new("16:12:05", "Error", "Connection refused: 10.0.0.31:554"),
        new("16:00:00", "Info", "Server started"),
    ];
}

public partial class ServerConfigViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial string ServerName { get; set; } = "NtStreamer";

    [ObservableProperty]
    public partial string ApiAddress { get; set; } = "http://localhost:5000";

    [ObservableProperty]
    public partial decimal MaxChannels { get; set; } = 16;

    [ObservableProperty]
    public partial bool HardwareAcceleration { get; set; } = true;

    [ObservableProperty]
    public partial bool AutoRestartChannels { get; set; } = true;
}
