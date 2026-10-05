using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Ui.Models;

namespace NtStreamer.Client.Ui.ViewModels.Pages;

/// <summary>
/// Список каналов сервера: карточка с путём, источником, статусом и текущими метриками;
/// клик открывает страницу канала (детали и плеер). Снимок + метрики обновляются раз в 5 с.
/// </summary>
public sealed partial class ChannelsViewModel : ServerPageViewModel
{
    /// <summary>Page key: registration, menu icon (MainView.axaml), links.</summary>
    public const string PageKey = "channels";

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly IDialogService _dialogs;

    public ChannelsViewModel(IDialogService dialogs) => _dialogs = dialogs;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial bool IsRefreshing { get; private set; }

    /// <summary>Фильтр по пути канала; пусто - показываются все.</summary>
    [ObservableProperty]
    public partial string? SearchText { get; set; }

    public ObservableCollection<ChannelListItem> Channels { get; } = new();

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync(CancellationToken.None, isExplicit: true);

    [RelayCommand]
    private void Open(ChannelListItem item) =>
        Navigation.NavigateTo<ChannelViewModel, ChannelArgs>(new ChannelArgs(item.Path));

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
            }
        }
        catch (Exception e)
        {
            Notifications.Error("Не удалось удалить канал", e.Message);
        }
    }

    partial void OnSearchTextChanged(string? value) => ApplyFilter();

    private void ApplyFilter()
    {
        foreach (var item in Channels)
            item.IsVisible = string.IsNullOrWhiteSpace(SearchText)
                          || item.Path.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
    }

    protected override async Task OnActivatedAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken, isExplicit: false);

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

    protected override void OnDeactivated() => Channels.Clear();
}
