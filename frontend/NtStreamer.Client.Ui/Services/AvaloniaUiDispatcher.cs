using System;
using Avalonia.Threading;
using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Ui.Services;

internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}
