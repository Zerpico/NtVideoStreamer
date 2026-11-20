using System;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>UI thread queue for view models, so that they do not depend on the UI framework.</summary>
public interface IUiDispatcher
{
    /// <summary>Runs the action on the UI thread after the current work (e.g. a property change in progress) has finished.</summary>
    void Post(Action action);

    /// <summary>
    /// Runs the action on the UI thread and completes once it has actually run. Await it; blocking on the
    /// returned task from the UI thread deadlocks.
    /// </summary>
    Task InvokeAsync(Action action);
}
