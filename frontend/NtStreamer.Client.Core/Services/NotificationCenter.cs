using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Threading.Tasks;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.Services;

/// <summary>
/// Collects toast notifications, shows at most <see cref="MaxVisible"/> of them at a time and removes
/// each one after a level-dependent timeout. Notifications that do not fit are queued and appear as
/// soon as a visible one is closed.
/// Collection mutations are posted to the UI thread (<see cref="IUiDispatcher"/>); the removal timer
/// runs on a thread-pool thread and posts the removal back to the UI thread.
/// </summary>
public sealed class NotificationCenter : INotificationCenter
{
    /// <summary>How many toasts are on screen at once; the rest wait in a queue.</summary>
    private const int MaxVisible = 3;

    private readonly IUiDispatcher _dispatcher;
    private readonly Queue<AppNotification> _pending = new();

    public NotificationCenter(IUiDispatcher dispatcher) => _dispatcher = dispatcher;

    public ObservableCollection<AppNotification> Items { get; } = new();

    public void Show(string message, string? description = null, NotificationLevel level = NotificationLevel.Info)
    {
        ArgumentNullException.ThrowIfNull(message);

        var duration = level switch
        {
            NotificationLevel.Error => TimeSpan.FromSeconds(12),
            NotificationLevel.Warning => TimeSpan.FromSeconds(8),
            _ => TimeSpan.FromSeconds(4),
        };

        AppNotification? added = null;
        var notification = new AppNotification(
            message,
            description,
            level,
            duration,
            () =>
            {
                if (added is not null)
                    Dismiss(added);
            });
        added = notification;

        _dispatcher.Post(() => Enqueue(notification));
    }

    public void Info(string message, string? description = null) => Show(message, description, NotificationLevel.Info);

    public void Success(string message, string? description = null) => Show(message, description, NotificationLevel.Success);

    public void Warning(string message, string? description = null) => Show(message, description, NotificationLevel.Warning);

    public void Error(string message, string? description = null) => Show(message, description, NotificationLevel.Error);

    public void Dismiss(AppNotification notification) => _dispatcher.Post(() =>
    {
        if (Items.Remove(notification) && _pending.Count > 0)
            Activate(_pending.Dequeue());
    });

    private void Enqueue(AppNotification notification)
    {
        if (Items.Count < MaxVisible)
            Activate(notification);
        else
            _pending.Enqueue(notification);
    }

    private void Activate(AppNotification notification)
    {
        Items.Add(notification);

        if (notification.Duration > TimeSpan.Zero)
            _ = AutoDismissAsync(notification, notification.Duration);
    }

    private static async Task AutoDismissAsync(AppNotification notification, TimeSpan duration)
    {
        await Task.Delay(duration);
        // The command just posts to the UI dispatcher, so it is safe on the timer thread.
        notification.DismissCommand.Execute(null);
    }
}
