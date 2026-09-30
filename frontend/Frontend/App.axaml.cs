using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Frontend.Navigation;
using Frontend.ViewModels;
using Frontend.Views;

namespace Frontend;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
#if DEBUG
        this.AttachDeveloperTools();
#endif
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
            ApplyTouchResources();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var navigation = new NavigationService(NavigationPlatform.Current);
        var mainViewModel = new MainViewModel(navigation);
        navigation.Start();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = mainViewModel
            };
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime singleViewFactoryApplicationLifetime)
        {
            singleViewFactoryApplicationLifetime.MainViewFactory = () => new MainView { DataContext = mainViewModel };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            singleViewPlatform.MainView = new MainView
            {
                DataContext = mainViewModel
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Bigger navigation elements on phones. These FluentAvalonia resources are referenced as
    /// StaticResource in its templates, so they must be set before any view is created.
    /// </summary>
    private void ApplyTouchResources()
    {
        Resources["PaneToggleButtonHeight"] = 48d;
        Resources["PaneToggleButtonWidth"] = 48d;
        Resources["PaneToggleButtonHeightGridLength"] = new Avalonia.Controls.GridLength(48);
        Resources["NavigationViewItemOnLeftMinHeight"] = 48d;
    }
}
