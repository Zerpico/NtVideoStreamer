using Avalonia.Input.Platform;
using NtStreamer.Client.Ui.Abstractions;

namespace NtStreamer.Client.Ui.Services;

internal sealed class AvaloniaClipboardService(RootProvider roots) : IClipboardService
{
    public async Task SetTextAsync(string text)
    {
        IClipboard? clipboard = roots.Current?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(text);
        }
    }
}
