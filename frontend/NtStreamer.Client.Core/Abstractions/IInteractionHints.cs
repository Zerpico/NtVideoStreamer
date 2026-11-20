using System;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Core.Services;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>
/// Platform guess of the <see cref="InteractionMode"/> before the user has touched anything
/// (browser: "pointer: coarse" media query, Windows: touch screen in tablet mode, Android: always touch).
/// Registered in DI by the head projects; the actual input refines it at runtime (see <see cref="InteractionModeService"/>).
/// </summary>
public interface IInteractionHints
{
    InteractionMode InitialMode { get; }

    /// <summary>Raised on the UI thread when the platform hint changes (e.g. a mouse was connected to a tablet).</summary>
    event EventHandler<InteractionMode>? ModeChanged;
}
