using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui.Services;

namespace NtStreamer.Client.Desktop;

/// <summary>
/// Windows: touch mode at startup when the device has a built-in touch screen and is used as a tablet
/// (a convertible in tablet mode or a slate without a keyboard). Linux and macOS have no reliable hint:
/// pointer mode, the first touch switches to touch mode (see InteractionModeService).
/// </summary>
internal static partial class DesktopInteractionHints
{
    private const int SmDigitizer = 94;
    private const int SmConvertibleSlateMode = 0x2003;
    private const int NidIntegratedTouch = 0x01;
    private const int NidReady = 0x80;

    public static IInteractionHints Create() =>
        new FixedInteractionHints(OperatingSystem.IsWindows() && IsWindowsTablet() ? InteractionMode.Touch : InteractionMode.Pointer);

    [SupportedOSPlatform("windows")]
    private static bool IsWindowsTablet()
    {
        const int touchReady = NidIntegratedTouch | NidReady;
        var hasTouchScreen = (GetSystemMetrics(SmDigitizer) & touchReady) == touchReady;

        // 0 means slate (tablet) mode; laptops with a touch screen report a non-zero value while the keyboard is attached.
        return hasTouchScreen && GetSystemMetrics(SmConvertibleSlateMode) == 0;
    }

    [LibraryImport("user32.dll")]
    [SupportedOSPlatform("windows")]
    private static partial int GetSystemMetrics(int index);
}
