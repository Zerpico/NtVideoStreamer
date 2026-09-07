using NtStreamer.Frontend.Services;
using NtStreamer.Frontend.Shared.Services;
using Microsoft.Extensions.Logging;
using NtStreamer.SDK;

namespace NtStreamer.Frontend.App;

public static class MauiProgram
{
	private const string ServerBaseAddress = "http://localhost:8080";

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
		// У нативного хоста нет origin, от которого можно оттолкнуться, как в WASM, —
		// адрес сервера задаётся явно и используется и REST-клиентом, и MSE-плеером.
		builder.Services.AddSingleton(new ApiEndpoint(ServerBaseAddress));
        builder.Services.AddSingleton<StreamUrlBuilder>();
		builder.Services.AddNtStreamerClient(ServerBaseAddress);

#if DEBUG
		builder.Services.AddBlazorWebViewDeveloperTools();
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
