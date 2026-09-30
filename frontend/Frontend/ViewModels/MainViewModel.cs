using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Frontend.Navigation;

namespace Frontend.ViewModels;

public class MainViewModel : ViewModelBase
{
    // Design-time only.
    public MainViewModel() : this(new NavigationService(new DefaultNavigationPlatform()))
    {
        Navigation.Start();
    }

    public MainViewModel(NavigationService navigation)
    {
        Navigation = navigation;
        Navigation.PropertyChanged += OnNavigationPropertyChanged;
    }

    public NavigationService Navigation { get; }

    public IReadOnlyList<PageRoute> MenuItems { get; } = AppRoutes.All.Where(r => !r.IsFooter).ToArray();

    public IReadOnlyList<PageRoute> FooterMenuItems { get; } = AppRoutes.All.Where(r => r.IsFooter).ToArray();

    public string AppTitle => "NtStreamer";

    public string Title => Navigation.CurrentRoute?.Title ?? AppTitle;

    /// <summary>
    /// Bound to the NavigationView selection. Typed as object because NavigationView may push
    /// its own item containers into this property.
    /// </summary>
    public object? SelectedMenuItem
    {
        get => Navigation.CurrentRoute;
        set
        {
            if (value is PageRoute route)
                Navigation.NavigateTo(route);
        }
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(NavigationService.CurrentRoute))
            return;

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(SelectedMenuItem));
    }
}
