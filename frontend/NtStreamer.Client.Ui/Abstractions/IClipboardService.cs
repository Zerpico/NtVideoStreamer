namespace NtStreamer.Client.Ui.Abstractions;

public interface IClipboardService
{
    Task SetTextAsync(string text);
}
