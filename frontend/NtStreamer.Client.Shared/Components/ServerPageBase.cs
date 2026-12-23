using Microsoft.AspNetCore.Components;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.Client.Shared.ViewModels;

namespace NtStreamer.Client.Shared.Components;

/// <summary>
/// База страницы раздела сервера. Сервер берётся из маршрута: <c>/x</c> (Web)
/// и <c>/s/{ServerId}/x</c> (приложения); сервер выбирается ViewModel по <see cref="ServerId"/>.
/// Пока сервер недоступен, страница не делает запросов и не держит SignalR-подписки.
/// </summary>
public abstract class ServerPageBase<TViewModel> : ViewBase<TViewModel>
    where TViewModel : ServerViewModelBase
{
    private ServerSession? _observedServer;
    private bool _suspended;

    [Inject]
    protected ServerCatalog Catalog { get; set; } = default!;

    [Inject]
    protected NavigationManager Navigation { get; set; } = default!;

    [Parameter]
    public string? ServerId { get; set; }

    protected override void ApplyParameters() => ViewModel.ServerId = ServerId;

    protected override async Task OnParametersSetAsync()
    {
        var server = Catalog.Find(ServerId);
        Observe(server);

        if (server is { Availability.State: ServerAvailabilityState.Unavailable })
        {
            if (!_suspended || !ReferenceEquals(ViewModel.Server, server) || ViewModel.ServerId != ServerId)
            {
                _suspended = true;
                ViewModel.PrepareInactive(ServerId, server);
                if (ViewModel.IsActive)
                    await ViewModel.DeactivateAsync();
                StateHasChanged();
            }

            return;
        }

        if (_suspended)
        {
            if (server is not null && server.Availability.State != ServerAvailabilityState.Online)
            {
                // Адрес только что изменился и ещё проверяется: ждём первую проверку.
                ViewModel.PrepareInactive(ServerId, server);
                return;
            }

            _suspended = false;
            ViewModel.PrepareInactive(ServerId, server);
            await ViewModel.ActivateAsync();
            StateHasChanged();
            return;
        }

        await base.OnParametersSetAsync();
    }

    private void Observe(ServerSession? server)
    {
        if (ReferenceEquals(_observedServer, server))
            return;

        if (_observedServer is not null)
            _observedServer.Availability.Changed -= OnAvailabilityChanged;

        _observedServer = server;
        if (_observedServer is not null)
            _observedServer.Availability.Changed += OnAvailabilityChanged;
    }

    private void OnAvailabilityChanged() => _ = InvokeAsync(SyncAvailabilityAsync);

    private async Task SyncAvailabilityAsync()
    {
        if (_observedServer is not { } server)
            return;

        if (server.Availability.State == ServerAvailabilityState.Unavailable)
        {
            if (_suspended)
                return;

            _suspended = true;
            ViewModel.PrepareInactive(ServerId, server);
            if (ViewModel.IsActive)
                await ViewModel.DeactivateAsync();
            StateHasChanged();
            return;
        }

        if (!_suspended || server.Availability.State != ServerAvailabilityState.Online)
            return;

        _suspended = false;
        ViewModel.PrepareInactive(ServerId, server);
        await ViewModel.ActivateAsync();
        StateHasChanged();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _observedServer is not null)
            _observedServer.Availability.Changed -= OnAvailabilityChanged;

        base.Dispose(disposing);
    }
}
