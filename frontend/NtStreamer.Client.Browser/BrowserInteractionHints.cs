using System;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Avalonia.Threading;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Browser;

/// <summary>
/// The "pointer: coarse" media query: true on phones and tablets, false with a mouse; it changes when a mouse
/// is connected or disconnected. The JS side is registered in wwwroot/main.js as the "interaction" module.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class BrowserInteractionHints : IInteractionHints
{
    public BrowserInteractionHints()
    {
        InitialMode = ToMode(IsCoarsePointer());
        SubscribeCoarsePointer(isCoarse => Dispatcher.UIThread.Post(() => ModeChanged?.Invoke(this, ToMode(isCoarse))));
    }

    public InteractionMode InitialMode { get; }

    public event EventHandler<InteractionMode>? ModeChanged;

    private static InteractionMode ToMode(bool isCoarse) => isCoarse ? InteractionMode.Touch : InteractionMode.Pointer;

    [JSImport("isCoarsePointer", "interaction")]
    private static partial bool IsCoarsePointer();

    [JSImport("subscribeCoarsePointer", "interaction")]
    private static partial void SubscribeCoarsePointer([JSMarshalAs<JSType.Function<JSType.Boolean>>] Action<bool> callback);
}
