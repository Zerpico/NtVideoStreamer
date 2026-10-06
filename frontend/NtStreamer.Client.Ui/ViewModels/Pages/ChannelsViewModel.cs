using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Ui.Models;
using NtStreamer.Client.Ui.Services;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

/// <summary>
/// Мастер-страница каналов: слева список (карточка с путём, источником, статусом и метриками),
/// справа — подробности выбранного канала (дочерняя <see cref="ChannelViewModel"/>). Выбор канала
/// меняет маршрут "/channels/{path}", поэтому работает адресная строка и история браузера.
/// В минимальном (телефонном) режиме меню страница схлопывается в одну колонку: список либо, если
/// канал выбран, его подробности. Снимок списка + метрики обновляются раз в 5 с.
/// </summary>
public sealed partial class ChannelsViewModel : ServerMasterPageViewModel<ChannelArgs>
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "channels";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly IDialogService _dialogs;
    private readonly IServiceProvider _services;

    private string? _currentPath;

    public ChannelsViewModel(IDialogService dialogs, IServiceProvider services, ShellOverlayState shellState)
    {
        _dialogs = dialogs;
        _services = services;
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

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; private set; }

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

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync(CancellationToken.None, isExplicit: true);

    /// <summary>Открывает канал: меняет маршрут, подробности подтягивает <see cref="OnRouteChanged"/>.</summary>
    [RelayCommand]
    private void Open(ChannelListItem item) => Navigation.NavigateTo(PageKey, new ChannelArgs(item.Path));

    /// <summary>Возврат к списку в минимальном режиме: сбрасывает выбор (маршрут "/channels").</summary>
    [RelayCommand]
    private void CloseDetails() => Navigation.NavigateTo(PageKey, null);

    /// <summary>Включает/выключает канал; состояние после операции подтягивает очередной опрос.</summary>
    [RelayCommand]
    private async Task ToggleAsync(ChannelListItem item)
    {
        try
        {
            var changed = item.Channel.Enabled
                ? await Api.Client.DisableChannelAsync(item.Path)
                : await Api.Client.EnableChannelAsync(item.Path);
            if (changed)
            {
                Notifications.Success(item.Channel.Enabled ? "Канал выключен" : "Канал включён", item.Path);
                await LoadAsync(CancellationToken.None, isExplicit: false);
            }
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
        if (!await _dialogs.ConfirmAsync(
                "Удалить канал",
                $"Удалить канал «{item.Path}»? Источник будет остановлен.",
                "Удалить",
                CancellationToken.None))
            return;

        try
        {
            if (await Api.Client.RemoveSourceAsync(item.Path))
            {
                Notifications.Success("Канал удалён", item.Path);
                Channels.Remove(item);
                if (SelectedPath == item.Path)
                    Navigation.NavigateTo(PageKey, null);
            }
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

    partial void OnSearchTextChanged(string? value) => ApplyFilter();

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

    private void OnShellChanged(object? sender, EventArgs e) => IsSinglePane = ShellOverlayState.IsNavigationMinimal;

    private void ApplyFilter()
    {
        foreach (var item in Channels)
            item.IsVisible = string.IsNullOrWhiteSpace(SearchText)
                          || item.Path.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
    }

    private void ApplySelectionFlags()
    {
        foreach (var item in Channels)
            item.IsSelected = item.Path == SelectedPath;
    }

    /// <summary>
    /// Создаёт/освобождает дочернюю страницу канала под текущий <see cref="SelectedPath"/>. Работает
    /// только пока мастер активен: до первой активации сервер (<see cref="ServerPageViewModel.Api"/>)
    /// и навигация ещё не привязаны, выбор применяется в <see cref="OnActivatedAsync"/>.
    /// </summary>
    private void ApplySelection()
    {
        if (!IsActive)
            return;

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
            var child = ActivatorUtilities.CreateInstance<ChannelViewModel>(_services);
            ((IPage)child).Initialize(new PageContext(Navigation, Notifications, Api, new ChannelArgs(path)));
            ((IPage)child).OnNavigatedTo();
            CurrentChannel = child;
        }

        ApplySelectionFlags();
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken, isExplicit: false);
        ApplySelection();

        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
                await LoadAsync(cancellationToken, isExplicit: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task LoadAsync(CancellationToken ct, bool isExplicit)
    {
        // Do not flash the loading bar on background polls; it shifts the whole page.
        IsLoading = isExplicit || Channels.Count == 0;
        if (isExplicit)
            IsRefreshing = true;
        try
        {
            var channels = await Api.Client.GetChannelsAsync(ct);
            var metrics = await Api.Client.GetServerMetricsAsync(ct);
            if (ct.IsCancellationRequested)
                return;
            var metricsByPath = metrics.Channels.ToDictionary(c => c.ChannelPath);

            var alive = new HashSet<string>(StringComparer.Ordinal);
            foreach (var channel in channels)
                alive.Add(channel.Path);

            for (int i = Channels.Count - 1; i >= 0; i--)
                if (!alive.Contains(Channels[i].Path))
                    Channels.RemoveAt(i);

            foreach (var channel in channels)
            {
                var item = Channels.FirstOrDefault(c => c.Path == channel.Path);
                if (item is null)
                {
                    item = new ChannelListItem();
                    Channels.Add(item);
                }
                item.Update(channel, metricsByPath.GetValueOrDefault(channel.Path));
            }

            ApplyFilter();
            ApplySelectionFlags();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            // Тихий сбой поллинга; громкая ошибка - только по явному действию пользователя.
            if (isExplicit)
                Notifications.Error("Не удалось загрузить список каналов", e.Message);
        }
        finally
        {
            IsLoading = false;
            IsRefreshing = false;
        }
    }

    protected override void OnDeactivated()
    {
        if (CurrentChannel is { } child)
        {
            ((IPage)child).OnNavigatedFrom();
            child.Dispose();
            CurrentChannel = null;
        }
        _currentPath = null;
        Channels.Clear();
    }

    protected override void OnDisposed() => ShellOverlayState.Changed -= OnShellChanged;
}
