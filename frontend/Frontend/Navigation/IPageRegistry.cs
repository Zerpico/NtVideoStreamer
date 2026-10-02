using System;
using System.Collections.Generic;

namespace Frontend.Navigation;

public interface IPageRegistry
{
    IReadOnlyList<PageDescriptor> Pages { get; }

    PageDescriptor Root { get; }

    /// <summary>First app page. Shown instead of server pages while no server is selected.</summary>
    PageDescriptor? NoServerPage { get; }

    PageDescriptor? FindByKey(string key);

    PageDescriptor? FindByViewModel(Type viewModelType);

    PageRoute? FindByPath(string? path);
}
