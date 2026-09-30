using System;

namespace Frontend.Navigation;

public enum MenuPlacement
{
    Main,
    Footer,

    /// <summary>Page is reachable by navigation/URL but not shown in the menu.</summary>
    Hidden,
}

/// <summary>
/// UI-agnostic description of a navigable page. Views and icons are attached in the presentation layer.
/// </summary>
public sealed record PageDescriptor(
    string Key,
    string Title,
    string Path,
    MenuPlacement Placement,
    Type ViewModelType);
