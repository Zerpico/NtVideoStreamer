using NtStreamer.Client.Core.Services;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>
/// Implemented by view models that show toast notifications. The navigation attaches the app-level
/// <see cref="INotificationCenter"/> before the page is shown, like it attaches a server to
/// <see cref="IServerBound"/> pages.
/// </summary>
public interface INotificationsOwner
{
    void AttachNotifications(INotificationCenter notificationCenter);
}