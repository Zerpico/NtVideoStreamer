using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;

namespace NtStreamer.Client.Shared.Services;

/// <summary>Configures the Skia renderer and shared LiveCharts mappers before charts are created.</summary>
public static class LiveChartsSetup
{
    private static readonly object Gate = new();
    private static bool _configured;

    public static void Configure()
    {
        lock (Gate)
        {
            if (_configured)
                return;

            LiveCharts.Configure(config => config
                .AddSkiaSharp()
                .AddDefaultMappers()
                .AddDefaultTheme());
            _configured = true;
        }
    }
}
