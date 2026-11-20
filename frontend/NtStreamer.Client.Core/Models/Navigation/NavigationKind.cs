namespace NtStreamer.Client.Core.Models.Navigation;

public enum NavigationKind
{
    /// <summary>First page shown after the app starts.</summary>
    Initial,

    /// <summary>A new page was opened from the app (menu, link).</summary>
    Push,

    /// <summary>In-app back navigation.</summary>
    Back,

    /// <summary>In-app forward navigation.</summary>
    Forward,

    /// <summary>Navigation initiated by the platform (e.g. browser back/forward buttons).</summary>
    External,

    /// <summary>The current page was replaced without a new history entry (e.g. its server was removed).</summary>
    Replace,
}
