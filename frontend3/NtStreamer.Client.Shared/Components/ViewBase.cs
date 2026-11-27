using System.ComponentModel;
using Microsoft.AspNetCore.Components;
using NtStreamer.Client.Shared.ViewModels;

namespace NtStreamer.Client.Shared.Components;

/// <summary>
/// База View со своей ViewModel. ViewModel берётся из DI-области компонента и удаляется вместе с ним
/// (<see cref="OwningComponentBase{TService}"/>); изменения её свойств перерисовывают View.
/// </summary>
public abstract class ViewBase<TViewModel> : OwningComponentBase<TViewModel>
    where TViewModel : ViewModelBase
{
    private bool _attached;

    protected TViewModel ViewModel
    {
        get
        {
            if (!_attached)
                Attach();

            return Service;
        }
    }

    /// <summary>
    /// View не показывает свою страницу (например, сразу перенаправляет): ViewModel не создаётся и не активируется.
    /// </summary>
    protected virtual bool SkipViewModel => false;

    /// <summary>Переложить параметры View (<c>[Parameter]</c>, <c>[SupplyParameterFromQuery]</c>) в свойства ViewModel.</summary>
    protected virtual void ApplyParameters()
    {
    }

    protected override async Task OnParametersSetAsync()
    {
        if (SkipViewModel)
            return;

        ApplyParameters();
        if (ViewModel.NeedsActivation)
            await ViewModel.ActivateAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _attached && !IsDisposed)
            Service.PropertyChanged -= OnViewModelChanged;

        base.Dispose(disposing);
    }

    private void Attach()
    {
        _attached = true;
        Service.AttachDispatcher(InvokeAsync);
        Service.PropertyChanged += OnViewModelChanged;
    }

    // В потоке UI InvokeAsync выполняется сразу, а повторные StateHasChanged до рендера Blazor объединяет:
    // пачка изменений из одного OnUi даёт одну перерисовку.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e) => _ = InvokeAsync(StateHasChanged);
}
