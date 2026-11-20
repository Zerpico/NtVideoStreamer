namespace NtStreamer.Client.Ui.Abstractions;

public interface IClipboardService
{
    /// <returns>True when copied; false when copying was unsuccessful.</returns>
    Task<bool> SetTextAsync(string text);
}
