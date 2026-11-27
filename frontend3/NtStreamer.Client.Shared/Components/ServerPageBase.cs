using Microsoft.AspNetCore.Components;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.Client.Shared.ViewModels;

namespace NtStreamer.Client.Shared.Components;

/// <summary>
/// База страницы раздела сервера. Каждая страница имеет два маршрута: <c>/x</c> (Web)
/// и <c>/s/{ServerId}/x</c> (приложения); сервер выбирает ViewModel по <see cref="ServerId"/>.
/// </summary>
public abstract class ServerPageBase<TViewModel> : ViewBase<TViewModel>
    where TViewModel : ServerViewModelBase
{
    [Inject]
    protected ServerCatalog Catalog { get; set; } = default!;

    [Inject]
    protected NavigationManager Navigation { get; set; } = default!;

    [Parameter]
    public string? ServerId { get; set; }

    protected override void ApplyParameters() => ViewModel.ServerId = ServerId;
}
