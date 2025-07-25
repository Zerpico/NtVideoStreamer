using BeetleX;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using NtStreamer.Rtsp.Authentications;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace NtStreamer.Rtsp;

public static class RtspServerBuilderExtensions
{
    public static IHostBuilder UseRtspServer(this IHostBuilder builder)
    {
        builder.ConfigureServices((_, services) =>
        {
            services.AddSingleton<ServerBuilder<NetProgram, User>>(s =>
            {
                var logger = s.GetService<ILogger<IServer>>();
                var serverConfig = s.GetRequiredService<IOptions<ServerConfig>>();
                var options = new ServerOptions
                {
                    DefaultListen =
                    {
                        Port = serverConfig.Value.RtspPort,
                        Host = GetPhysicalIpAddress()
                    },
                    ApplicationName = "Rtsp",
                    LogLevel = BeetleX.EventArgs.LogType.Error,
                    WriteLog = true,
                    LogToConsole = false,
                    Logger = logger
                };

                var server = new ServerBuilder<NetProgram, User>();
                server.ServerOptions = options;
                return server;
            });

        });

        return builder;
    }

    private static string GetPhysicalIpAddress()
    {
        var result = "0.0.0.0";
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            var address = ni.GetIPProperties().GatewayAddresses.FirstOrDefault();
            if (address == null || address.Address.ToString().Equals("0.0.0.0")) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            foreach (var ip in ni.GetIPProperties().UnicastAddresses)
            {
                if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    result = ip.Address.ToString();
                }
            }
        }
        return result;
    }
}