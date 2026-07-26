using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NtStreamer.Core.Configuration;

namespace NtStreamer.WebRtc.Server;

public static class WebRtcServerBuilderExtensions
{
    public static IHostApplicationBuilder UseWebRtcServer(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHostedService<WebRtcSignalingService>();
        builder.Services.AddSingleton<WebRtcSignalingService>();

        return builder;
    }
}
