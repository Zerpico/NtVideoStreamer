using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Channels;
using NtStreamer.Client.Core.Services;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

/// <summary>
/// Мастер-страница каналов: слева список (карточка с путём, источником, статусом и метриками),
/// справа - подробности выбранного канала (дочерняя <see cref="ChannelViewModel"/>). Выбор канала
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
        try
        {
            var changed = item.Channel.Enabled
                ? await Api.Client.DisableChannelAsync(item.Path)
                : await Api.Client.EnableChannelAsync(item.Path);
            if (changed)
            {
                Notifications.Success(item.Channel.Enabled ? "Канал выключен" : "Канал включён", item.Path);
                await LoadAsync(CancellationToken.None);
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
        {
            return;
        }

        try
        {
            if (await Api.Client.RemoveSourceAsync(item.Path))
            {
                Notifications.Success("Канал удалён", item.Path);
                Channels.Remove(item);
                if (SelectedPath == item.Path)
                {
                    Navigation.NavigateTo(PageKey, null);
                }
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
        await LoadAsync(cancellationToken);
        ApplySelection();
        await PollAsync(PollInterval, LoadAsync, cancellationToken);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        // Do not flash the loading bar on background polls; it shifts the whole page.
        IsLoading = Channels.Count == 0;

        try
        {
            IReadOnlyList<ChannelInfoResponse> channels = await Api.Client.GetChannelsAsync(ct);
            ServerMetricsResponse metrics = await Api.Client.GetServerMetricsAsync(ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            var metricsByPath = metrics.Channels.ToDictionary(c => c.ChannelPath);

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

                item.Update(channel, metricsByPath.GetValueOrDefault(channel.Path));
            }

            ApplyFilter();
            ApplySelectionFlags();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            // Тихий сбой поллинга: следующий тик попробует снова.
        }
        finally
        {
            IsLoading = false;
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

    protected override void OnDisposed()
    {
        ShellOverlayState.Changed -= OnShellChanged;
    }
}
