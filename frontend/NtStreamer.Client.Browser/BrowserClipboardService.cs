using System;
using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using NtStreamer.Client.Ui.Abstractions;

namespace NtStreamer.Client.Browser;

[SupportedOSPlatform("browser")]
internal sealed partial class BrowserClipboardService : IClipboardService
{
    public async Task<bool> SetTextAsync(string text)
    {
        try
        {
            if (await CopyTextAsync(text))
                return true;
        }
        catch (Exception exception)
        {
            Trace.TraceWarning($"Browser clipboard write failed: {exception}");
        }

        throw new InvalidOperationException("Браузер не разрешил копирование в буфер обмена.");
    }

    [JSImport("copyText", "clipboard")]
    private static partial Task<bool> CopyTextAsync(string text);
}
