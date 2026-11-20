using Avalonia.Threading;
using NtStreamer.Client.Core.Abstractions;

namespace NtStreamer.Client.Ui.Services;

internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public async Task InvokeAsync(Action action)
    {
        // DispatcherOperation ожидаем, а не преобразуем в Task: свойство Awaiter у него своё.
        await Dispatcher.UIThread.InvokeAsync(action);
    }
}
