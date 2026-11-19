using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Core.Services.Realtime;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Realtime;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

/// <summary>
/// Мастер-страница каналов: слева список (карточка с путём, источником и статусом),
/// справа - подробности выбранного канала (дочерняя <see cref="ChannelViewModel"/>). Выбор канала
/// меняет маршрут "/channels/{path}", поэтому работает адресная строка и история браузера.
/// В минимальном (телефонном) режиме меню страница схлопывается в одну колонку: список либо, если
/// канал выбран, его подробности. Снимок читается при активации, дальше список обновляют события.
/// </summary>
public sealed partial class ChannelsViewModel : ServerMasterPageViewModel<ChannelArgs>
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "channels";

    private readonly IDialogService _dialogs;
    private readonly IServiceProvider _services;
    private readonly IUiDispatcher _ui;

    private string? _currentPath;
    private IDisposable? _channelsSubscription;
    private CancellationToken _activeToken;
    private int _subscriptionGeneration;

    public ChannelsViewModel(
        IDialogService dialogs,
        IServiceProvider services,
        ShellOverlayState shellState,
        IUiDispatcher ui)
    {
        _dialogs = dialogs;
        _services = services;
        _ui = ui;
        ShellOverlayState = shellState;
        IsSinglePane = shellState.IsNavigationMinimal;
        shellState.Changed += OnShellChanged;
    }

    /// <summary>Состояние оболочки: минимальный (телефонный) режим меню схлопывает страницу в одну колонку.</summary>
    public ShellOverlayState ShellOverlayState { get; }

    /// <summary>
    /// true в минимальном (телефонном) режиме меню: страница показывает одну колонку - список либо,
    /// если канал выбран, его подробности. Вне минимального режима видны обе колонки (мастер-деталь).
    /// </summary>
    [ObservableProperty]
    public partial bool IsSinglePane { get; private set; }

    /// <summary>
    /// Зазор между колонками списка и детали (Grid.ColumnSpacing в ChannelsView). В одноколоночном режиме - 0,
    /// чтобы схлопнутая колонка не оставляла пустого зазора; отступы страницы целиком несёт Grid.
    /// </summary>
    public double Gutter => IsSinglePane ? 0 : 24;

    /// <summary>Выбран ли канал (есть ли подробности справа).</summary>
    public bool HasSelection => CurrentChannel is not null;

    /// <summary>Виден ли список: всегда в двухколоночном режиме, в одноколоночном - когда канал не выбран.</summary>
    public bool ShowList => !IsSinglePane || !HasSelection;

    /// <summary>Видны ли подробности: всегда в двухколоночном режиме, в одноколоночном - когда канал выбран.</summary>
    public bool ShowDetails => !IsSinglePane || HasSelection;

    [ObservableProperty] public partial bool IsLoading { get; private set; }

    /// <summary>Фильтр по пути канала; пусто - показываются все.</summary>
    [ObservableProperty]
    public partial string? SearchText { get; set; }

    /// <summary>Путь выбранного канала; синхронизирован с маршрутом. Null - канал не выбран.</summary>
    [ObservableProperty]
    public partial string? SelectedPath { get; private set; }

    /// <summary>Подробности выбранного канала; null - ничего не выбрано (показывается плейсхолдер).</summary>
    [ObservableProperty]
    public partial ChannelViewModel? CurrentChannel { get; private set; }

    public ObservableCollection<ChannelListItem> Channels { get; } = new();

    /// <summary>Открывает мастер нового канала: отдельный маршрут <c>/channels/new</c>, вне списка.</summary>
    [RelayCommand]
    private void Create()
    {
        Navigation.NavigateTo(ChannelWizard.NewChannelViewModel.PageKey);
    }

    /// <summary>Открывает канал: меняет маршрут, подробности подтягивает <see cref="OnRouteChanged"/>.</summary>
    [RelayCommand]
    private void Open(ChannelListItem item)
    {
        Navigation.NavigateTo(PageKey, new ChannelArgs(item.Path));
    }

    /// <summary>Включает/выключает канал; состояние после операции подтягивает очередной опрос.</summary>
    [RelayCommand]
    private async Task ToggleAsync(ChannelListItem item)
    {
        CancellationToken ct = ActivationToken;
        try
        {
            var changed = item.Channel.Enabled
                ? await Api.Client.DisableChannelAsync(item.Path, ct)
                : await Api.Client.EnableChannelAsync(item.Path, ct);
            if (ct.IsCancellationRequested)
                return;

            if (changed)
            {
                Notifications.Success(item.Channel.Enabled ? "Канал выключен" : "Канал включён", item.Path);
                await LoadAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось изменить состояние канала", e.Message);
        }
    }

    /// <summary>Удаляет канал после подтверждения.</summary>
    [RelayCommand]
    private async Task DeleteAsync(ChannelListItem item)
    {
        CancellationToken ct = ActivationToken;
        if (!await _dialogs.ConfirmAsync(
                "Удалить канал",
                $"Удалить канал «{item.Path}»? Источник будет остановлен.",
                "Удалить",
                ct))
        {
            return;
        }

        try
        {
            if (await Api.Client.RemoveSourceAsync(item.Path, ct))
            {
                if (ct.IsCancellationRequested)
                    return;

                Notifications.Success("Канал удалён", item.Path);
                Channels.Remove(item);
                if (SelectedPath == item.Path)
                {
                    Navigation.NavigateTo(PageKey, null);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось удалить канал", e.Message);
        }
    }

    protected override void OnRouteChanged(ChannelArgs? args)
    {
        SelectedPath = args?.Path;
        Title = args?.Path;
        ApplySelection();
    }

    partial void OnSearchTextChanged(string? value)
    {
        ApplyFilter();
    }

    partial void OnCurrentChannelChanged(ChannelViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(ShowList));
        OnPropertyChanged(nameof(ShowDetails));
    }

    partial void OnIsSinglePaneChanged(bool value)
    {
        OnPropertyChanged(nameof(Gutter));
        OnPropertyChanged(nameof(ShowList));
        OnPropertyChanged(nameof(ShowDetails));
    }

    private void OnShellChanged(object? sender, EventArgs e)
    {
        IsSinglePane = ShellOverlayState.IsNavigationMinimal;
    }

    private void ApplyFilter()
    {
        foreach (ChannelListItem item in Channels)
        {
            item.IsVisible = string.IsNullOrWhiteSpace(SearchText)
                             || item.Path.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void ApplySelectionFlags()
    {
        foreach (ChannelListItem item in Channels)
        {
            item.IsSelected = item.Path == SelectedPath;
        }
    }

    /// <summary>
    /// Создаёт/освобождает дочернюю страницу канала под текущий <see cref="SelectedPath"/>. Работает
    /// только пока мастер активен: до первой активации сервер (<see cref="ServerPageViewModel.Api"/>)
    /// и навигация ещё не привязаны, выбор применяется в <see cref="OnActivatedAsync"/>.
    /// </summary>
    private void ApplySelection()
    {
        if (!IsActive)
        {
            return;
        }

        if (_currentPath == SelectedPath)
        {
            ApplySelectionFlags();
            return;
        }

        if (CurrentChannel is { } previous)
        {
            ((IPage)previous).OnNavigatedFrom();
            previous.Dispose();
            CurrentChannel = null;
        }

        _currentPath = SelectedPath;

        if (SelectedPath is { } path)
        {
            // Дочерняя страница создаётся из scope сервера и связывается тем же контекстом, что навигация
            // передаёт обычным страницам (навигация, уведомления, сервер, параметр), затем активируется.
            ChannelViewModel child = ActivatorUtilities.CreateInstance<ChannelViewModel>(_services);
            ((IPage)child).Initialize(new PageContext(Navigation, Notifications, Api, new ChannelArgs(path)));
            ((IPage)child).OnNavigatedTo();
            CurrentChannel = child;
        }

        ApplySelectionFlags();
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        _activeToken = cancellationToken;
        int generation = ++_subscriptionGeneration;

        await LoadAsync(cancellationToken);

        // Пока грузили список, страницу могли закрыть (или активировать заново):
        // подписка, созданная после этого, осталась бы без владельца.
        if (generation != _subscriptionGeneration || !IsActive)
            return;

        ApplySelection();

        IDisposable subscription = await Api.Client.Realtime.Channel.SubscribeAsync(
            OnChannelChanged, OnReconnected, cancellationToken);

        if (generation != _subscriptionGeneration || !IsActive)
        {
            subscription.Dispose();
            return;
        }

        _channelsSubscription = subscription;
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        // Do not flash the loading bar when the list is already shown.
        IsLoading = Channels.Count == 0;

        try
        {
            IReadOnlyList<ChannelInfoResponse> channels = await Api.Client.GetChannelsAsync(ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            var alive = new HashSet<string>(StringComparer.Ordinal);
            foreach (ChannelInfoResponse channel in channels)
            {
                alive.Add(channel.Path);
            }

            for (var i = Channels.Count - 1; i >= 0; i--)
            {
                if (!alive.Contains(Channels[i].Path))
                {
                    Channels.RemoveAt(i);
                }
            }

            foreach (ChannelInfoResponse channel in channels)
            {
                ChannelListItem? item = Channels.FirstOrDefault(c => c.Path == channel.Path);
                if (item is null)
                {
                    item = new ChannelListItem();
                    Channels.Add(item);
                }

                item.UpdateChannel(channel);
            }

            ApplyFilter();
            ApplySelectionFlags();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError($"{GetType().Name} load failed: {exception}");
            Notifications.Error("Не удалось загрузить список каналов", exception.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void OnChannelChanged(ChannelChangedEvent change)
    {
        _ui.Post(() => ApplyChannelChange(change));
    }

    private void ApplyChannelChange(ChannelChangedEvent change)
    {
        if (!IsActive)
        {
            return;
        }

        bool selectedRenamed = change.PreviousPath is { } previous
                               && SelectedPath is { } selected
                               && previous.Equals(selected, StringComparison.OrdinalIgnoreCase);

        bool rebuilt = ChannelListUpdater.Apply(Channels, change);

        if (selectedRenamed && change.Channel is { } renamed)
        {
            Navigation.NavigateTo(PageKey, new ChannelArgs(renamed.Path));
        }
        else if (change.Kind == ChannelChangeKind.Removed
                 && SelectedPath is { } removed
                 && change.Path.Equals(removed, StringComparison.OrdinalIgnoreCase))
        {
            Navigation.NavigateTo(PageKey, null);
        }

        if (rebuilt)
        {
            ApplyFilter();
            ApplySelectionFlags();
        }
    }

    private void OnReconnected()
    {
        _ui.Post(() =>
        {
            if (IsActive)
            {
                _ = ReloadAsync(_activeToken);
            }
        });
    }

    private async Task ReloadAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
        if (!ct.IsCancellationRequested)
        {
            ApplySelection();
        }
    }

    protected override void OnDeactivated()
    {
        _subscriptionGeneration++;
        _channelsSubscription?.Dispose();
        _channelsSubscription = null;
        _activeToken = CancellationToken.None;

        if (CurrentChannel is { } child)
        {
            ((IPage)child).OnNavigatedFrom();
            child.Dispose();
            CurrentChannel = null;
        }

        _currentPath = null;
        Channels.Clear();
    }

    protected override void OnDisposed()
    {
        ShellOverlayState.Changed -= OnShellChanged;
    }
}
