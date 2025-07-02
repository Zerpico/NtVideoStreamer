using BeetleX;
using Microsoft.Extensions.Hosting;
using NtStreamer.Rtsp.Authentications;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace NtStreamer.Rtsp;

public static class RtspServerBuilderExtensions
{
    public static IHostBuilder UseRtspServer(this IHostBuilder builder)
    {
        var options = new ServerOptions
        {
            DefaultListen =
            {
                Port = 554,
                Host = GetPhysicalIpAddress()
            },
            ApplicationName = "Rtsp",
            LogLevel = BeetleX.EventArgs.LogType.Error,
            WriteLog = true,
            LogToConsole = false
        };

        var rtspServ = new RtspServer("admin", "admin");
        //var auth = Authentication.Create(new System.Net.NetworkCredential("admin", "admin"), "Digest realm=DomRTSPServer, nonce=000057c3Y810622bff50b36005eb5efeae118626a161bf");
        

        builder.ConfigureServices((_, services) =>
        {
            services.AddSingleton<IServer>(s => SocketFactory.CreateTcpServer(rtspServ, null, options, s.GetService<ILogger<IServer>>()));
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