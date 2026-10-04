using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using NtStreamer.Client.Core.ViewModels;
using NtStreamer.Client.Core.ViewModels.Pages;
using NtStreamer.Client.Ui.Dialogs;

namespace NtStreamer.Client.Ui.Views.Pages;

public partial class StorageView : UserControl
{
    private StorageViewModel? _viewModel;

    public StorageView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;

        // Files can be dropped anywhere on the page and are queued for upload.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
            _viewModel.ConfirmRequested -= OnConfirmRequested;

        _viewModel = DataContext as StorageViewModel;

        if (_viewModel is not null)
            _viewModel.ConfirmRequested += OnConfirmRequested;
    }

    private async void OnConfirmRequested(object? sender, PageViewModel.ConfirmRequest request)
    {
        if (await ConfirmationDialog.ShowAsync(TopLevel.GetTopLevel(this), request))
            request.Accept();
    }

    private async void OnUploadClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null)
            return;

        try
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null)
                return;

            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Выберите файлы для загрузки",
                AllowMultiple = true,
            });

            Enqueue(files);
        }
        catch (Exception exception)
        {
            _viewModel.ReportFileReadError(exception.Message);
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var hasFiles = GetFiles(e).Count > 0;
        e.DragEffects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        DropZone.Classes.Set("dropActive", hasFiles);
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        DropZone.Classes.Set("dropActive", false);
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        DropZone.Classes.Set("dropActive", false);

        if (_viewModel is null)
            return;

        try
        {
            Enqueue(GetFiles(e));
        }
        catch (Exception exception)
        {
            _viewModel.ReportFileReadError(exception.Message);
        }
    }

    private void Enqueue(IEnumerable<IStorageItem> files)
    {
        if (_viewModel is null)
            return;

        foreach (var file in files.OfType<IStorageFile>())
        {
            var name = file.Name;
            var length = TryGetLength(file);

            // The opener is stored, not the stream: it is called again on retry.
            _viewModel.EnqueueUpload(name, length, _ => file.OpenReadAsync());
        }
    }

    private static IReadOnlyList<IStorageItem> GetFiles(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.ToArray() ?? Array.Empty<IStorageItem>();

    private static long TryGetLength(IStorageItem item)
    {
        try
        {
            if (item.Path.IsFile)
                return new FileInfo(item.Path.LocalPath).Length;
        }
        catch
        {
            // Non-local storages (and some platforms) may not expose a file path; size stays unknown.
        }

        return -1;
    }
}
