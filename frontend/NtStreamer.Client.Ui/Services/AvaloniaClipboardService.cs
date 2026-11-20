using Avalonia.Input.Platform;
using NtStreamer.Client.Ui.Abstractions;

namespace NtStreamer.Client.Ui.Services;

internal sealed class AvaloniaClipboardService(RootProvider roots) : IClipboardService
{
    public async Task<bool> SetTextAsync(string text)
    {
        IClipboard clipboard = roots.Current?.Clipboard
            ?? throw new InvalidOperationException("Буфер обмена недоступен.");
        await clipboard.SetTextAsync(text);
        return true;
    }
}
