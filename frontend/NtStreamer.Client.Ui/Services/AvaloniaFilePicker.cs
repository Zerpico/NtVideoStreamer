using Avalonia.Platform.Storage;
using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Ui.Services;

/// <summary>File picker on top of <see cref="TopLevel.StorageProvider"/>.</summary>
internal sealed class AvaloniaFilePicker(RootProvider roots) : IFilePicker
{
    public Task<IReadOnlyList<PickedFile>> PickMultipleAsync(CancellationToken cancellationToken)
    {
        return PickAsync("Выберите файлы для загрузки", allowMultiple: true);
    }

    public async Task<PickedFile?> PickSingleAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<PickedFile> files = await PickAsync("Выберите файл", allowMultiple: false);
        return files.Count > 0 ? files[0] : null;
    }

    /// <summary>
    /// The platform provider takes no cancellation token of its own: the dialog is modal and the caller
    /// cannot abandon it halfway, so <c>cancellationToken</c> only keeps the abstraction's signature.
    /// </summary>
    private async Task<IReadOnlyList<PickedFile>> PickAsync(string title, bool allowMultiple)
    {
        IStorageProvider storage = roots.Current?.StorageProvider
                                   ?? throw new InvalidOperationException(
                                       "The app has no top-level window to pick files from.");

        IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = allowMultiple
        });

        return files.OfType<IStorageFile>().Select(ToPickedFile).ToArray();
    }

    /// <summary>Converts a picked or dropped storage file; shared with the drop zone in the view.</summary>
    public static PickedFile ToPickedFile(IStorageFile file)
    {
        return new PickedFile(file.Name, TryGetLength(file), _ => file.OpenReadAsync());
    }

    private static long TryGetLength(IStorageItem item)
    {
        try
        {
            if (item.Path.IsFile)
            {
                return new FileInfo(item.Path.LocalPath).Length;
            }
        }
        catch
        {
            // Non-local storages (and some platforms) may not expose a file path; size stays unknown.
        }

        return -1;
    }
}
