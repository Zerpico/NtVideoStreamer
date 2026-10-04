using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using NtStreamer.Client.Ui.Abstractions;

namespace NtStreamer.Client.Ui.Services;

/// <summary>File picker on top of <see cref="TopLevel.StorageProvider"/>.</summary>
internal sealed class AvaloniaFilePicker(RootProvider roots) : IFilePicker
{
    public async Task<IReadOnlyList<PickedFile>> PickMultipleAsync(CancellationToken cancellationToken)
    {
        var storage = roots.Current?.StorageProvider
                      ?? throw new InvalidOperationException("The app has no top-level window to pick files from.");

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите файлы для загрузки",
            AllowMultiple = true,
        });

        return files.OfType<IStorageFile>().Select(ToPickedFile).ToArray();
    }

    /// <summary>Converts a picked or dropped storage file; shared with the drop zone in the view.</summary>
    public static PickedFile ToPickedFile(IStorageFile file) =>
        new(file.Name, TryGetLength(file), _ => file.OpenReadAsync());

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
