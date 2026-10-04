using System;
using Avalonia.Controls;
using NtStreamer.Client.Core.ViewModels;
using NtStreamer.Client.Core.ViewModels.Pages;
using NtStreamer.Client.Ui.Dialogs;

namespace NtStreamer.Client.Ui.Views.Pages;

public partial class ChannelView : UserControl
{
    private ChannelViewModel? _viewModel;

    public ChannelView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
            _viewModel.ConfirmRequested -= OnConfirmRequested;

        _viewModel = DataContext as ChannelViewModel;

        if (_viewModel is not null)
            _viewModel.ConfirmRequested += OnConfirmRequested;
    }

    private async void OnConfirmRequested(object? sender, PageViewModel.ConfirmRequest request)
    {
        if (await ConfirmationDialog.ShowAsync(TopLevel.GetTopLevel(this), request))
            request.Accept();
    }
}
