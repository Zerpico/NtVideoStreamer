using System;
using System.ComponentModel;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Core.Models.Navigation;

namespace NtStreamer.Client.Core.Abstractions;

public interface INavigationService : INotifyPropertyChanged
{
    PageDescriptor? CurrentDescriptor { get; }

    /// <summary>View model of the current page.</summary>
    IPage? CurrentPage { get; }

    /// <summary>Title of the current page: set by its view model (<see cref="IPage.Title"/>) or taken from the registration.</summary>
    string? CurrentTitle { get; }

    /// <summary>Server whose data the server pages show. Null while no server is registered.</summary>
    ServerSession? CurrentServer { get; }

    bool CanGoBack { get; }

    bool CanGoForward { get; }

    /// <summary>True when back/forward are handled by the platform itself (browser history).</summary>
    bool IsHistoryManagedByPlatform { get; }

    /// <summary>
    /// Raised for a page view model that will not be shown again (a left page that is not kept alive,
    /// pages of a removed server). Views of such pages should be released.
    /// </summary>
    event EventHandler<IPage>? PageClosed;

    void Start();

    /// <summary>Opens a page without a parameter (menu items).</summary>
    void NavigateTo(PageDescriptor page);

    /// <inheritdoc cref="NavigateTo(PageDescriptor)"/>
    void NavigateTo(string key);

    /// <summary>
    /// Opens a page by key, optionally with a parameter. Used by a master page to move its selection
    /// (<c>NavigateTo(ChannelsViewModel.PageKey, new ChannelArgs("42"))</c>, or <c>null</c> to clear it).
    /// </summary>
    void NavigateTo(string key, IRouteArgs? args);

    /// <summary>
    /// Replaces the page the user is on: the current page leaves the history instead of going back, so
    /// Back returns to whatever was behind it, not to the replaced page. Used when a flow ends and its
    /// steps should not be revisited (a finished wizard).
    /// </summary>
    void ReplaceCurrent(string key, IRouteArgs? args = null);

    /// <summary>
    /// Switches to another server: a server page is reopened for the new server (a page with a parameter is
    /// replaced by its parent page, the parameter belongs to the previous server), an app page is replaced by
    /// the root page. Adds a history entry, so back returns to the previous server.
    /// </summary>
    void SelectServer(ServerSession server);

    bool GoBack();

    bool GoForward();

    /// <summary>
    /// Handles a system back request (Android back button, Alt+Left, mouse back button).
    /// Returns true if the request was handled.
    /// </summary>
    bool HandleBackRequest();

    /// <summary>
    /// Handles a system forward request (Alt+Right, mouse forward button).
    /// Returns true if the request was handled.
    /// </summary>
    bool HandleForwardRequest();
}
