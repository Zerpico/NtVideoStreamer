using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Servers;

namespace NtStreamer.Client.Shared.ViewModels;

/// <summary>
/// База ViewModel раздела сервера. Сервер выбирается по <see cref="ServerId"/> (в Web он всегда null -
/// единственный сервер); смена сервера перезапускает активацию.
/// </summary>
public abstract partial class ServerViewModelBase(ServerCatalog catalog) : ViewModelBase
{
    private long _seenRecovery;

    protected ServerCatalog Catalog => catalog;

    [ObservableProperty]
    public partial string? ServerId { get; set; }

    /// <summary>Сервер текущей активации; null, если сервера с таким идентификатором нет.</summary>
    [ObservableProperty]
    public partial ServerSession? Server { get; private set; }

    partial void OnServerIdChanged(string? value) => ArgumentChanged();

    /// <summary>
    /// Показать страницу недоступного сервера без запуска загрузок и подписок.
    /// При восстановлении страница активируется обычным путём.
    /// </summary>
    internal void PrepareInactive(string? serverId, ServerSession? server)
    {
        if (ServerId != serverId)
            ServerId = serverId;

        Server = server;
    }

    protected sealed override async Task OnActivatedAsync(CancellationToken ct)
    {
        Server = catalog.Find(ServerId);
        if (Server is not { } server)
            return;

        _seenRecovery = server.Availability.RecoveryCount;

        void OnRecovered() => OnUi(() =>
        {
            var recovery = server.Availability.RecoveryCount;
            if (RetryFailedLoads())
                _seenRecovery = recovery;
        });

        server.Availability.Recovered += OnRecovered;
        Track(new Subscription(() => server.Availability.Recovered -= OnRecovered));

        await OnActivatedAsync(server, ct);
    }

    /// <summary>
    /// Если восстановление произошло раньше, чем ошибка запроса успела попасть в список неудачных,
    /// повторяем загрузку сразу: иначе страница осталась бы с ошибкой до следующего обрыва.
    /// </summary>
    protected override void OnLoadFailed()
    {
        if (Server is not { } server)
            return;

        var recovery = server.Availability.RecoveryCount;
        if (recovery > _seenRecovery && RetryFailedLoads())
            _seenRecovery = recovery;
    }

    /// <summary>Загрузить данные сервера и подписаться на его события.</summary>
    protected virtual Task OnActivatedAsync(ServerSession server, CancellationToken ct) => Task.CompletedTask;

    private sealed class Subscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
