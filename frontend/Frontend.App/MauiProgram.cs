using NtStreamer.Frontend.Services;
using NtStreamer.Frontend.Shared.Services;
using Microsoft.Extensions.Logging;
using NtStreamer.SDK;
using AntDesign.ProLayout;

namespace NtStreamer.Frontend.App;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

		builder.Services.AddMauiBlazorWebView();
		builder.Services.AddAntDesign();
		builder.Services.AddSingleton<IFormFactor, FormFactor>();
		builder.Services.AddNtStreamerClient("http://localhost:8080");

#if DEBUG
		builder.Services.AddBlazorWebViewDeveloperTools();
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
