using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using NtStreamer.Client.Core.ViewModels.Pages;
using NtStreamer.Client.Ui.Charts;

namespace NtStreamer.Client.Ui.Views.Pages;

public partial class DiagnosticsView : UserControl
{
    private static readonly Func<string, string> BitrateColor = _ => AppPalette.Info;
    private static readonly Func<string, string> SubscribersColor = _ => AppPalette.Success;

    private DiagnosticsViewModel? _viewModel;
    private bool _attached;

    public DiagnosticsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

        _viewModel = DataContext as DiagnosticsViewModel;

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
        ChartRenderer.Clear(ServerBitratePlot);
        ChartRenderer.Clear(ServerSubscribersPlot);
        base.OnDetachedFromVisualTree(e);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiagnosticsViewModel.Metrics))
            Render();
    }

    private void Render()
    {
        if (!_attached || _viewModel is null)
            return;

        var history = _viewModel.History;
        ChartRenderer.Render(ServerBitratePlot, history.ServerBitrate(), BitrateColor);
        ChartRenderer.Render(ServerSubscribersPlot, history.ServerSubscribers(), SubscribersColor);
    }
}
