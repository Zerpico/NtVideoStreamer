using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NtStreamer.Rtsp;

public static class RtspServerBuilderExtensions
{
    public static IHostApplicationBuilder UseRtspServer(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHostedService<RtspServerService>();
        //builder.Services.AddSingleton<ServerBuilder<NetProgram, User>>(s =>
        //{
        //    var logger = s.GetService<ILogger<IServer>>();
        //    var serverConfig = s.GetRequiredService<IOptions<ServerConfig>>();
        //    var options = new ServerOptions
        //    {
        //        DefaultListen =
        //        {
        //            Port = serverConfig.Value.RtspPort,
        //            Host = GetPhysicalIpAddress()
        //        },
        //        ApplicationName = "Rtsp",
        //        LogLevel = BeetleX.EventArgs.LogType.Error,
        //        WriteLog = true,
        //        LogToConsole = false,
        //        Logger = logger
        //    };

        //    var server = new ServerBuilder<NetProgram, User>();
        //    server.ServerOptions = options;
        //    return server;
        //});

        return builder;
    }

    internal static IPAddress GetPhysicalIpAddress()
    {
        IPAddress result = IPAddress.Any;
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            var address = ni.GetIPProperties().GatewayAddresses.FirstOrDefault();
            if (address == null || address.Address.ToString().Equals("0.0.0.0")) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            foreach (var ip in ni.GetIPProperties().UnicastAddresses)
            {
                if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    result = ip.Address;
                }
            }
        }
        return result;
    }


}