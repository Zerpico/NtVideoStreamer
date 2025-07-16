using BeetleX;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Rtsp.Authentications;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace NtStreamer.Rtsp;

public static class RtspServerBuilderExtensions
{
    public static IHostBuilder UseRtspServer(this IHostBuilder builder)
    {
        


        //var server = new ServerBuilder<NetProgram, User>();
        //server.SetOptions(option =>
        //    {
        //        option.DefaultListen.Port = 9090;
        //        option.DefaultListen.Host = "0.0.0.0";
        //    })
        //    .OnStreamReceive(e =>
        //    {
        //        Console.WriteLine($"session:{e.Session}\t application:{e.Application}");
        //        StringBuilder builder = new StringBuilder("RTSP/1.0 200 OK");
        //        builder.AppendLine("CSeq: 1");
        //        builder.AppendLine("Public: OPTIONS,DESCRIBE,ANNOUNCE,SETUP,PLAY,PAUSE,TEARDOWN,GET_PARAMETER");
        //        builder.AppendLine();
        //        if (e.Reader.TryReadLine(out string name))
        //        {
        //            Console.WriteLine(name);
        //            var data = Encoding.UTF8.GetBytes(builder.ToString());
        //            e.Writer.Write(data);
        //            e.Flush();
        //        }
        //    });


        //var server = new ServerBuilder<NetProgram, User>();
        //server.SetOptions(option =>
        //    {
        //        //option = options;
        //        option.WriteLog = true;
        //    })
        //    .OnStreamReceive(e =>
        //    {
        //        Console.WriteLine($"session:{e.Session}\t application:{e.Application}");
        //        StringBuilder builder = new StringBuilder("RTSP/1.0 200 OK");
        //        builder.AppendLine("CSeq: 1");
        //        builder.AppendLine("Public: OPTIONS,DESCRIBE,ANNOUNCE,SETUP,PLAY,PAUSE,TEARDOWN,GET_PARAMETER");
        //        builder.AppendLine();
        //        if (e.Reader.TryReadLine(out string name))
        //        {
        //            Console.WriteLine(name);
        //            var data = Encoding.UTF8.GetBytes(builder.ToString());
        //            e.Writer.Write(data);
        //            e.Flush();
        //        }
        //    })
        //    .Run();

        //var fff = SocketFactory.CreateTcpServer<RtspServer>(options);
        //fff.Open();
        //var rtspServ = new RtspServer();
        //var auth = Authentication.Create(new System.Net.NetworkCredential("admin", "admin"), "Digest realm=DomRTSPServer, nonce=000057c3Y810622bff50b36005eb5efeae118626a161bf");
        //NetProgram.Build();

        builder.ConfigureServices((_, services) =>
        {
            services.AddSingleton<ServerBuilder<NetProgram, User>>(s =>
            {
                var logger = s.GetService<ILogger<IServer>>();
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
                    LogToConsole = false,
                    Logger = logger
                };

                var server = new ServerBuilder<NetProgram, User>();
                server.ServerOptions = options;
                return server;
            });


            //services.AddSingleton<IServer>(s => SocketFactory.CreateTcpServer<RtspServer>(options, s.GetService<ILogger<IServer>>()));
            //services.AddSingleton<IServer>(s => SocketFactory.CreateTcpServer(rtspServ, null, options, s.GetService<ILogger<IServer>>()));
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