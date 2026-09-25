using Microsoft.UI.Xaml;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace NtStreamer.Frontend.App.WinUI;

/// <summary>
/// Приложение WinUI.
/// </summary>
public partial class App : MauiWinUIApplication
{
	/// <summary>Точка входа приложения.</summary>
	public App()
	{
		this.InitializeComponent();
	}

	protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}

