using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Servers;

namespace NtStreamer.Client.Shared.ViewModels;

/// <summary>
/// База ViewModel раздела сервера. Сервер выбирается по <see cref="ServerId"/> (в Web он всегда null -
/// единственный сервер); смена сервера перезапускает активацию.
/// </summary>
public abstract partial class ServerViewModelBase(ServerCatalog catalog) : ViewModelBase
{
    protected ServerCatalog Catalog => catalog;

    [ObservableProperty]
    public partial string? ServerId { get; set; }

    /// <summary>Сервер текущей активации; null, если сервера с таким идентификатором нет.</summary>
    [ObservableProperty]
    public partial ServerSession? Server { get; private set; }

    partial void OnServerIdChanged(string? value) => ArgumentChanged();

    protected sealed override Task OnActivatedAsync(CancellationToken ct)
    {
        Server = catalog.Find(ServerId);
        return Server is null ? Task.CompletedTask : OnActivatedAsync(Server, ct);
    }

    /// <summary>Загрузить данные сервера и подписаться на его события.</summary>
    protected virtual Task OnActivatedAsync(ServerSession server, CancellationToken ct) => Task.CompletedTask;
}
