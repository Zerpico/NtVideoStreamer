using System;
using Avalonia.Threading;

namespace Frontend.Presentation;

/// <summary>UI thread queue for view models, so that they do not depend on the UI framework.</summary>
public interface IUiDispatcher
{
    /// <summary>Runs the action on the UI thread after the current work (e.g. a property change in progress) has finished.</summary>
    void Post(Action action);
}

internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}
