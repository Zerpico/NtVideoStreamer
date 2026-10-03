using System.Collections.Generic;

namespace NtStreamer.Client.Core.Models;

// Placeholder data until the server API exists.
internal static class SampleChannels
{
    public static IReadOnlyList<ChannelItem> All { get; } =
    [
        new("1", "Camera 1", "rtsp://10.0.0.11/stream", "H.264 1080p", "Online", true),
        new("2", "Camera 2", "rtsp://10.0.0.12/stream", "H.265 4K", "Online", true),
        new("3", "Lobby", "rtsp://10.0.0.20/live", "H.264 720p", "Reconnecting", false),
        new("4", "Parking", "rtsp://10.0.0.31/main", "H.264 1080p", "Offline", false),
        new("5", "Intro loop", "file://storage/intro.mp4", "H.264 1080p", "Online", true),
    ];
}
