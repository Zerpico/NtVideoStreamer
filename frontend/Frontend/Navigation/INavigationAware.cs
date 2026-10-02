namespace Frontend.Navigation;

/// <summary>
/// Optional for page view models. Pages stay alive while hidden and the same page may be open for
/// several servers, so polling and subscriptions should run only between
/// <see cref="OnNavigatedTo"/> and <see cref="OnNavigatedFrom"/>.
/// </summary>
public interface INavigationAware
{
    /// <summary>Called before every <see cref="OnNavigatedTo"/>; gives the page access to the navigation.</summary>
    void OnAttached(INavigationService navigation);

    void OnNavigatedTo();

    void OnNavigatedFrom();
}
