namespace NtStreamer.Client.Core.Abstractions;

/// <summary>
/// Page whose route parameter can change without leaving the page (a master page like the channel list:
/// "/channels" and "/channels/42" are the same page, only the selection differs). The navigation keeps the
/// view model and does not re-run <see cref="IPage.OnNavigatedTo"/>/<see cref="IPage.OnNavigatedFrom"/>;
/// it calls <see cref="OnRouteChanged"/> instead, including once before the first activation.
/// </summary>
public interface IReroutablePage : IPage
{
    /// <summary>The route parameter changed. Null means no parameter (the master page without a selection).</summary>
    void OnRouteChanged(IRouteArgs? args);
}
