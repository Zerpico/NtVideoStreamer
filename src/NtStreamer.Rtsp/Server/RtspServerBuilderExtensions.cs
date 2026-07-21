using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NtStreamer.Rtsp;

public static class RtspServerBuilderExtensions
{
    public static IHostApplicationBuilder UseRtspServer(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHostedService<RtspServerService>();
        return builder;
    }
}
