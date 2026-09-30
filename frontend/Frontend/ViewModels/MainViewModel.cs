using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Frontend.Navigation;

namespace Frontend.ViewModels;

public class MainViewModel : ViewModelBase
{
    public MainViewModel(INavigationService navigation, IPageRegistry registry)
    {
        Navigation = navigation;
        MenuItems = registry.Pages.Where(p => p.Placement == MenuPlacement.Main).ToArray();
        FooterMenuItems = registry.Pages.Where(p => p.Placement == MenuPlacement.Footer).ToArray();

        Navigation.PropertyChanged += OnNavigationPropertyChanged;
    }

    public INavigationService Navigation { get; }

    public IReadOnlyList<PageDescriptor> MenuItems { get; }

    public IReadOnlyList<PageDescriptor> FooterMenuItems { get; }

    public string AppTitle => "NtStreamer";

    public string Title => Navigation.CurrentDescriptor?.Title ?? AppTitle;

    /// <summary>
    /// Bound to the NavigationView selection. Typed as object because NavigationView may push
    /// its own item containers into this property.
    /// </summary>
    public object? SelectedMenuItem
    {
        get => Navigation.CurrentDescriptor is { Placement: not MenuPlacement.Hidden } page ? page : null;
        set
        {
            if (value is PageDescriptor page)
                Navigation.NavigateTo(page);
        }
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(INavigationService.CurrentDescriptor))
            return;

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(SelectedMenuItem));
    }
}
