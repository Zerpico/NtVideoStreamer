using System;
using System.ComponentModel;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>
/// View model of a page as seen by the navigation; implemented by PageViewModel.
/// Pages stay alive while hidden and the same page may be open for several servers, so polling and
/// subscriptions should run only between <see cref="OnNavigatedTo"/> and <see cref="OnNavigatedFrom"/>.
/// The navigation attaches everything the page needs once through <see cref="Initialize"/>.
/// </summary>
/// <remarks>
/// <see cref="IDisposable.Dispose"/> is called by the navigation when a page that is not kept alive is left;
/// kept-alive pages are disposed by their DI container (server scope or root container).
/// </remarks>
public interface IPage : INotifyPropertyChanged, IDisposable
{
    /// <summary>
    /// Title that depends on the page data (e.g. the name of the opened channel).
    /// Null falls back to the title from the page registration.
    /// </summary>
    string? Title { get; }

    /// <summary>Error of the last activation, if it failed. Shown by the shell above the page.</summary>
    string? Error { get; }

    /// <summary>True when <see cref="Error"/> is set.</summary>
    bool HasError { get; }

    /// <summary>
    /// Attaches the navigation, notifications, server and parameter. Called once, before the page is
    /// shown for the first time (a kept-alive page is initialized once, not on every visit).
    /// </summary>
    void Initialize(PageContext context);

    /// <summary>Called each time the page is shown.</summary>
    void OnNavigatedTo();

    /// <summary>Called each time the page is left.</summary>
    void OnNavigatedFrom();
}
