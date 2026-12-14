using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NtStreamer.Rtmp;

public static class RtmpServerBuilderExtensions
{
    public static IHostApplicationBuilder UseRtmpServer(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHostedService<RtmpServerService>();
        return builder;
    }
}
