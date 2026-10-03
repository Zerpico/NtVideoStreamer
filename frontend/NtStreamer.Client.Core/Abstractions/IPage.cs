using System;
using System.ComponentModel;

namespace NtStreamer.Client.Core.Abstractions;

/// <summary>
/// View model of a page as seen by the navigation; implemented by PageViewModel.
/// Pages stay alive while hidden and the same page may be open for several servers, so polling and
/// subscriptions should run only between <see cref="OnNavigatedTo"/> and <see cref="OnNavigatedFrom"/>.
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

    /// <summary>Called each time the page is shown.</summary>
    void OnNavigatedTo(INavigationService navigation);

    /// <summary>Called each time the page is left.</summary>
    void OnNavigatedFrom();
}
