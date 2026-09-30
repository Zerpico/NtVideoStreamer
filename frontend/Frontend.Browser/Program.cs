using System.Runtime.Versioning;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Browser;
using Frontend;
using Frontend.Browser;
using Frontend.Navigation;

internal sealed partial class Program
{
    private static Task Main(string[] args)
    {
        NavigationPlatform.Current = new BrowserNavigationPlatform();

        return BuildAvaloniaApp()
            .WithInterFont()
            .StartBrowserAppAsync("out");
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>();
}
