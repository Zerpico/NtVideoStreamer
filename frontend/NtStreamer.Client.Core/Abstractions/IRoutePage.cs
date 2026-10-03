namespace NtStreamer.Client.Core.Abstractions;

/// <summary>Page that takes <typeparamref name="TArgs"/>; lets navigation calls be type-checked.</summary>
public interface IRoutePage<TArgs> : IPage
    where TArgs : class, IRouteArgs<TArgs>
{
    /// <summary>Called by the navigation once, before the page is shown for the first time.</summary>
    void SetArgs(TArgs args);
}
