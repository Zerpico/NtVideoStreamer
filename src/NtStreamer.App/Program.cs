
using BeetleX;
using Microsoft.Extensions.Logging;
using NtStreamer.Rtsp;
using Serilog;

Log.Logger = new LoggerConfiguration()
          .Enrich.FromLogContext()
          .WriteTo.Console()
          .CreateLogger();

var loggerFactory = LoggerFactory.Create(builder => builder.AddSerilog(Log.Logger));
var logger = loggerFactory.CreateLogger<IServer>();

var options = new ServerOptions();
options.DefaultListen.Port = 9090;
options.DefaultListen.Host = "*";
options.LogLevel = BeetleX.EventArgs.LogType.Error;
options.WriteLog = true;
options.LogToConsole = false;

var server = SocketFactory.CreateTcpServer<RtspServer>(options, logger);
//server.Options.DefaultListen.Port = 9090;
//server.Options.DefaultListen.Host = "127.0.0.1";
server.Open();
Console.Read();