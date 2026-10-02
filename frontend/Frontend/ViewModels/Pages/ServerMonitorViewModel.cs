using System.Collections.Generic;
using Frontend.Models;

namespace Frontend.ViewModels.Pages;

// Placeholder: static sample data until the server API exists.
public sealed class ServerMonitorViewModel : ServerPageViewModel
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
