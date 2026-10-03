using System.Collections.Generic;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.ViewModels.Pages;

// Placeholder: static sample data until the server API exists.
public sealed class DiagnosticsViewModel : ServerPageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "diagnostics";

    public IReadOnlyList<LogEntry> Logs { get; } =
    [
        new("17:04:12", "Info", "Pipeline for \"Camera 1\" created"),
        new("17:03:58", "Debug", "Decoder: h264_cuvid"),
        new("16:58:31", "Warning", "RTSP timeout, retry 1/5"),
        new("16:12:05", "Error", "Connection refused: 10.0.0.31:554"),
        new("16:00:00", "Info", "Server started"),
    ];
}
