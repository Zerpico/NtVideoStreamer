using System;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.Services;

/// <summary>Hint that never changes: touch on phones, pointer on platforms without a reliable hint (Linux).</summary>
public sealed class FixedInteractionHints(InteractionMode mode) : IInteractionHints
{
    public InteractionMode InitialMode => mode;

    public event EventHandler<InteractionMode>? ModeChanged
    {
        add { }
        remove { }
    }
}
