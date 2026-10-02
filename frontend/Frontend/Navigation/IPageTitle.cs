using System.ComponentModel;

namespace Frontend.Navigation;

/// <summary>
/// Title of a page that depends on its data (e.g. the name of the opened channel).
/// Null falls back to the title from the page registration.
/// </summary>
public interface IPageTitle : INotifyPropertyChanged
{
    string? Title { get; }
}
