namespace Frontend.Navigation;

/// <summary>View model of a page with a parameter.</summary>
public interface IRoutePage
{
    /// <summary>Called by the navigation once, before the page is shown for the first time.</summary>
    void SetArgs(IRouteArgs args);
}

/// <summary>View model of a page that takes <typeparamref name="TArgs"/>; lets navigation calls be type-checked.</summary>
public interface IRoutePage<TArgs> : IRoutePage
    where TArgs : class, IRouteArgs<TArgs>;
