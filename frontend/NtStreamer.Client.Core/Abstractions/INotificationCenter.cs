using System.Collections.ObjectModel;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>
/// App-level toast notifications. The center collects <see cref="AppNotification"/> items on the UI
/// thread and removes them after a level-dependent duration; the UI overlay renders <see cref="Items"/>.
/// </summary>
public interface INotificationCenter
{
    /// <summary>Active toasts. The overlay binds to this collection.</summary>
    ObservableCollection<AppNotification> Items { get; }

    void Show(string message, string? description = null, NotificationLevel level = NotificationLevel.Info);

    void Info(string message, string? description = null);

    void Success(string message, string? description = null);

    void Warning(string message, string? description = null);

    void Error(string message, string? description = null);

    /// <summary>Removes the toast now (e.g. by the overlay close button or its timer).</summary>
    void Dismiss(AppNotification notification);
}