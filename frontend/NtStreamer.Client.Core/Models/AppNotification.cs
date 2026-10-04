using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NtStreamer.Client.Core.Services;

namespace NtStreamer.Client.Core.Models;

/// <summary>Severity of a toast notification.</summary>
public enum NotificationLevel
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>
/// A single toast shown by the notification overlay. Instances are created by
/// <see cref="NotificationCenter"/>; the overlay closes them with <see cref="DismissCommand"/>, the
/// center also removes them automatically after <see cref="Duration"/>.
/// </summary>
public sealed partial class AppNotification : ObservableObject
{
    private readonly Action _dismiss;

    public AppNotification(string message, string? description, NotificationLevel level, TimeSpan duration, Action dismiss)
    {
        ArgumentNullException.ThrowIfNull(message);
        Message = message;
        Description = description;
        Level = level;
        Duration = duration;
        _dismiss = dismiss;
    }

    public string Message { get; }

    public string? Description { get; }

    public NotificationLevel Level { get; }

    /// <summary>How long the toast stays before it disappears.</summary>
    public TimeSpan Duration { get; }

    /// <summary>Level flags for the overlay style classes (toastSuccess, toastWarning, ...).</summary>
    public bool IsInfo => Level == NotificationLevel.Info;

    public bool IsSuccess => Level == NotificationLevel.Success;

    public bool IsWarning => Level == NotificationLevel.Warning;

    public bool IsError => Level == NotificationLevel.Error;

    [RelayCommand]
    private void Dismiss() => _dismiss();
}