using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Core.ViewModels.Pages;
using NtStreamer.Client.Ui.Charts;
using NtStreamer.Client.Ui.Controls;
using LiveChartsCore.SkiaSharpView.Avalonia;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.Views.Pages;

public partial class ServerMonitorView : UserControl
{
    private static readonly Func<string, string> CpuColor = _ => AppPalette.Purple;
    private static readonly Func<string, string> MemoryColor = _ => AppPalette.Cyan;

    private readonly Dictionary<string, GpuCard> _gpuCards = new(StringComparer.Ordinal);
    private ServerMonitorViewModel? _viewModel;
    private string _gpuSignature = "";
    private bool _attached;

    public ServerMonitorView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

        _viewModel = DataContext as ServerMonitorViewModel;

        if (_viewModel is not null)
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        Render();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Render();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;

        // Release the rendered points while the page is not shown.
        ChartRenderer.Clear(MachineCpuPlot);
        ChartRenderer.Clear(MachineMemoryPlot);
        ChartRenderer.Clear(ProcessCpuPlot);
        ChartRenderer.Clear(ProcessMemoryPlot);
        ChartRenderer.Clear(NetworkPlot);
        foreach (var card in _gpuCards.Values)
            ChartRenderer.Clear(card.Plot);

        base.OnDetachedFromVisualTree(e);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ServerMonitorViewModel.Metrics))
            Render();
    }

    private void Render()
    {
        if (!_attached || _viewModel is null)
            return;

        var history = _viewModel.History;
        ChartRenderer.Render(MachineCpuPlot, history.MachineCpu(), CpuColor, AxisScale.Percent);
        ChartRenderer.Render(MachineMemoryPlot, history.MachineMemory(), MemoryColor);
        ChartRenderer.Render(ProcessCpuPlot, history.ProcessCpu(), CpuColor, AxisScale.Percent);
        ChartRenderer.Render(ProcessMemoryPlot, history.ProcessMemory(), MemoryColor);
        ChartRenderer.Render(NetworkPlot, history.Network(), NetworkPalette.ColorOf);

        RenderGpu(history);
    }

    private void RenderGpu(SystemMetricsHistory history)
    {
        var gpus = _viewModel?.Metrics?.Gpu ?? [];

        var signature = string.Join("|", gpus.Select(g => g.Id));
        if (signature != _gpuSignature)
        {
            _gpuSignature = signature;
            GpuHost.Children.Clear();
            _gpuCards.Clear();

            foreach (var gpu in gpus)
            {
                var card = BuildGpuCard(gpu);
                _gpuCards[gpu.Id] = card;
                GpuHost.Children.Add(card.Root);
            }
        }

        foreach (var gpu in gpus)
        {
            if (!_gpuCards.TryGetValue(gpu.Id, out var card))
                continue;

            card.MemoryText.Text = GpuMemoryText(gpu);
            card.MemoryBar.Value = GpuMemoryPercent(gpu);
            UpdateEngines(card, gpu);
            ChartRenderer.Render(card.Plot, history.GpuUtilization(gpu.Id), GpuPalette.ColorOf, AxisScale.Percent);
        }
    }

    private static GpuCard BuildGpuCard(GpuMetricsResponse gpu)
    {
        var memoryText = new TextBlock { Text = GpuMemoryText(gpu), Classes = { "caption" } };
        var memoryBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = GpuMemoryPercent(gpu) };
        var engines = new StackPanel { Spacing = 4 };
        var plot = new CartesianChart { Height = 220 };

        var header = new StackPanel { Spacing = 2 };
        header.Children.Add(new TextBlock { Text = gpu.Name, FontWeight = FontWeight.SemiBold });
        var meta = $"{gpu.Vendor} · {gpu.DriverVersion ?? "driver n/a"} · {gpu.Status ?? "-"}";
        header.Children.Add(new TextBlock { Text = meta, Classes = { "caption" } });

        var memory = new StackPanel { Spacing = 4 };
        memory.Children.Add(new TextBlock { Text = "Видеопамять", Classes = { "caption" } });
        memory.Children.Add(memoryText);
        memory.Children.Add(memoryBar);

        var body = new ResponsiveGrid { ColumnSpacing = 12, RowSpacing = 12 };
        body.Children.Add(memory);
        body.Children.Add(engines);

        var root = new Border { Classes = { "card" } };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(header);
        content.Children.Add(body);
        content.Children.Add(plot);
        root.Child = content;

        return new GpuCard
        {
            Root = root,
            MemoryText = memoryText,
            MemoryBar = memoryBar,
            Engines = engines,
            Plot = plot,
        };
    }

    private static void UpdateEngines(GpuCard card, GpuMetricsResponse gpu)
    {
        var sorted = GpuPalette.Sort(gpu.Utilization);
        var signature = string.Join("|", sorted.Select(u => u.Engine.ToString()));

        // Rebuild the rows only when the set of engines changes; otherwise update them in place.
        if (signature != card.EngineSignature)
        {
            card.EngineSignature = signature;
            card.Engines.Children.Clear();
            card.EngineRows.Clear();

            if (sorted.Count == 0)
            {
                card.Engines.Children.Add(new TextBlock { Text = "нет данных по движкам", Classes = { "caption" } });
                return;
            }

            foreach (var usage in sorted)
            {
                var engine = usage.Engine.ToString();

                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
                var name = new TextBlock
                {
                    Text = GpuPalette.DisplayName(engine),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                name.Classes.Add("caption");
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
                bar.Foreground = Brush.Parse(GpuPalette.ColorOf(engine));
                var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
                value.Classes.Add("caption");

                Grid.SetColumn(name, 0);
                Grid.SetColumn(bar, 1);
                Grid.SetColumn(value, 2);
                row.Children.Add(name);
                row.Children.Add(bar);
                row.Children.Add(value);
                card.Engines.Children.Add(row);
                card.EngineRows[engine] = new EngineRow { Bar = bar, Value = value };
            }
        }

        foreach (var usage in sorted)
        {
            if (!card.EngineRows.TryGetValue(usage.Engine.ToString(), out var row))
                continue;

            var percent = usage.Utilization * 100.0;
            row.Bar.Value = percent;
            row.Value.Text = $"{percent:0}%";
        }
    }

    private static string GpuMemoryText(GpuMetricsResponse gpu)
    {
        var total = gpu.UsesSharedMemory ? gpu.SharedMemoryBytes : gpu.DedicatedMemoryBytes;
        if (total <= 0)
            return "n/a";

        var used = gpu.MemoryUsedBytes ?? 0;
        return $"{FormatHelpers.FormatBytes(used)} / {FormatHelpers.FormatBytes(total)}";
    }

    private static double GpuMemoryPercent(GpuMetricsResponse gpu)
    {
        if (gpu.MemoryUtilization is { } utilization)
            return Math.Clamp(utilization * 100.0, 0.0, 100.0);

        var total = gpu.UsesSharedMemory ? gpu.SharedMemoryBytes : gpu.DedicatedMemoryBytes;
        if (total <= 0 || gpu.MemoryUsedBytes is not { } used)
            return 0;

        return Math.Clamp(used * 100.0 / total, 0.0, 100.0);
    }

    private sealed class GpuCard
    {
        public required Control Root { get; init; }

        public required TextBlock MemoryText { get; init; }

        public required ProgressBar MemoryBar { get; init; }

        public required StackPanel Engines { get; init; }

        public required CartesianChart Plot { get; init; }

        /// <summary>Set of engine names currently rendered, to avoid rebuilding rows every tick.</summary>
        public string EngineSignature { get; set; } = "\0";

        public Dictionary<string, EngineRow> EngineRows { get; } = new(StringComparer.Ordinal);
    }

    private sealed class EngineRow
    {
        public required ProgressBar Bar { get; init; }

        public required TextBlock Value { get; init; }
    }
}