using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Metrics;

/// <summary>
/// One GPU card of the server monitor: header (name/vendor/driver), video-memory bar and the utilization
/// of every logical engine. The row is created once per GPU and then updated in place on every tick, so the
/// per-GPU chart keeps animating instead of being rebuilt.
/// </summary>
public sealed partial class GpuRow : ObservableObject
{
    private string _engineSignature = "\0";

    public GpuRow(string id) => Id = id;

    /// <summary>Stable GPU id; used to match a row with its snapshot.</summary>
    public string Id { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    /// <summary>Vendor · driver · status line.</summary>
    [ObservableProperty]
    public partial string Meta { get; set; } = "";

    [ObservableProperty]
    public partial string MemoryText { get; set; } = "";

    [ObservableProperty]
    public partial double MemoryPercent { get; set; }

    /// <summary>GPU utilization history for the per-GPU chart.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartPoint> Points { get; set; } = [];

    /// <summary>Engine bars in display order (rebuilt only when the set of engines changes).</summary>
    public ObservableCollection<GpuEngineRow> Engines { get; } = new();

    /// <summary>Refresh the header, the memory bar and the per-engine bars from a snapshot.</summary>
    public void Update(GpuMetricsResponse gpu)
    {
        Name = gpu.Name;
        Meta = $"{gpu.Vendor} · {gpu.DriverVersion ?? "driver n/a"} · {gpu.Status ?? "-"}";
        MemoryText = MemoryTextOf(gpu);
        MemoryPercent = MemoryPercentOf(gpu);

        var sorted = GpuPalette.Sort(gpu.Utilization);
        var signature = string.Join("|", sorted.Select(u => u.Engine.ToString()));
        if (signature != _engineSignature)
        {
            _engineSignature = signature;
            Engines.Clear();
            foreach (var usage in sorted)
            {
                var engine = usage.Engine.ToString();
                Engines.Add(new GpuEngineRow
                {
                    DisplayName = GpuPalette.DisplayName(engine),
                    Color = GpuPalette.ColorOf(engine),
                });
            }
        }

        // Same order as sorted above (rows are rebuilt together when the set changes).
        for (var i = 0; i < sorted.Count && i < Engines.Count; i++)
            Engines[i].Value = sorted[i].Utilization * 100.0;
    }

    private static string MemoryTextOf(GpuMetricsResponse gpu)
    {
        var total = gpu.UsesSharedMemory ? gpu.SharedMemoryBytes : gpu.DedicatedMemoryBytes;
        if (total <= 0)
            return "n/a";

        var used = gpu.MemoryUsedBytes ?? 0;
        return $"{FormatHelpers.FormatBytes(used)} / {FormatHelpers.FormatBytes(total)}";
    }

    private static double MemoryPercentOf(GpuMetricsResponse gpu)
    {
        if (gpu.MemoryUtilization is { } utilization)
            return Math.Clamp(utilization * 100.0, 0.0, 100.0);

        var total = gpu.UsesSharedMemory ? gpu.SharedMemoryBytes : gpu.DedicatedMemoryBytes;
        if (total <= 0 || gpu.MemoryUsedBytes is not { } used)
            return 0;

        return Math.Clamp(used * 100.0 / total, 0.0, 100.0);
    }
}

/// <summary>One engine row of a GPU card: short label, color and current utilization.</summary>
public sealed partial class GpuEngineRow : ObservableObject
{
    public required string DisplayName { get; init; }

    /// <summary>Engine color as hex (see <see cref="GpuPalette"/>).</summary>
    public required string Color { get; init; }

    [ObservableProperty]
    public partial double Value { get; set; }
}
