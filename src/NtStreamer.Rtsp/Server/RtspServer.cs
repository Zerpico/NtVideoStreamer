using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NetCoreServer;
using NtStreamer.Core;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NtStreamer.Rtsp;

public class RtspServerService : IHostedService
{
    private readonly TcpServer _server;
    private readonly ILogger _logger;

    private Task? _task;
    private CancellationTokenSource _lifetime = new();
    public RtspServerService(IOptions<ServerConfig> config, IChannelRegistry channelRegistry, ILoggerFactory loggerFactory)
    {
        int rtspPort = config.Value.Rtsp?.Port ?? 0;
        rtspPort = rtspPort > 0 ? rtspPort : 554;

        _logger = loggerFactory.CreateLogger<RtspServerService>();
        _server = new RtspServer(IPAddress.Any, rtspPort, channelRegistry, loggerFactory);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _task = Task.Factory
            .StartNew(cancellation =>
                    ExecuteAsync((CancellationToken)cancellation!),
                _lifetime.Token,
                TaskCreationOptions.LongRunning)
            .Unwrap();
        return Task.CompletedTask;
    }

    private async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(300, stoppingToken);
        var task = Interlocked.Exchange(ref _task, null);
        if (task == null)
            return;
        _server.Start();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var task = Interlocked.Exchange(ref _task, null);
        if (task == null)
            return;

        _logger.LogWarning("RtspServer has stopped");

        await _lifetime.CancelAsync();
        _server?.Dispose();
        await task;
        _lifetime.Dispose();
    }

    private static IPAddress GetPhysicalIpAddress()
    {
        var result = IPAddress.Any;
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





public class RtspServer : TcpServer
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly IChannelRegistry _channelRegistry;
    private readonly ILogger _logger;

    public RtspServer(IPAddress address, int port, IChannelRegistry channelRegistry, ILoggerFactory loggerFactory) : base(address, port)
    {
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<RtspServer>();
        _channelRegistry = channelRegistry;
    }

    protected override TcpSession CreateSession()
    {
        return new Session.RtspSession(this, _channelRegistry, _loggerFactory.CreateLogger<Session.RtspSession>());
    }

    protected override void OnError(SocketError error)
    {
        _logger.LogWarning($"RTSP server caught an error with code {error}");
    }

    protected override void OnStarted()
    {
        _logger.LogInformation("RTSP listening on {protocol}://{ip}:{port}", "rtsp", Address, Port);
    }
}

//public class NetProgram : IApplication
//{
//    private static ServerBuilder<NetProgram, User> server;
//    public static void Build()
//    {
//        //server = new ServerBuilder<NetProgram, User>();
//        //server.SetOptions(option =>
//        //    {
//        //        option.DefaultListen.Port = 9090;
//        //        option.DefaultListen.Host = "0.0.0.0";
//        //    })
//        //    .OnStreamReceive(e =>
//        //    {
//        //        Console.WriteLine($"session:{e.Session}\t application:{e.Application}");
//        //        StringBuilder builder = new StringBuilder("RTSP/1.0 200 OK");
//        //        builder.AppendLine("CSeq: 1");
//        //        builder.AppendLine("Public: OPTIONS,DESCRIBE,ANNOUNCE,SETUP,PLAY,PAUSE,TEARDOWN,GET_PARAMETER");
//        //        builder.AppendLine();
//        //        if (e.Reader.TryReadLine(out string name))
//        //        {
//        //            Console.WriteLine(name);
//        //            var data = Encoding.UTF8.GetBytes(builder.ToString());
//        //            e.Writer.Write(data);
//        //            e.Flush();
//        //        }
//        //    })
//        //    .Run();
//    }

//    public void Init(IServer server)
//    {
//        Console.WriteLine("application init");
//    }
//}

//public class User : ISessionToken
//{
//    public void Dispose()
//    {

//    }

//    public void Init(IServer server, ISession session)
//    {
//        var ip = session.RemoteEndPoint as IPEndPoint;
//        var iiip = ip.Address.ToString();

//        //server.Options.GetLogWriter().Add();
//        Console.WriteLine("session token init");
//    }
//}



//public class RtspServer : ServerHandlerBase
//{
//    private string sdpDescription; // Описание SDP (Session Description Protocol)
//    private string rtspURL => $"rtsp://{this.Server.Options.DefaultListen.Host}:{this.Server.Options.DefaultListen.Port}/live";

//    private readonly NetworkCredential _credentials;
//    private readonly Authentication _authentication;

//    public RtspServer()
//    {
//        //string userName, string password
//        _credentials = new NetworkCredential("admin", "admin");
//        _authentication = new AuthenticationDigest(_credentials, "DomRTSPServer", new Random().Next(100000000, 999999999).ToString(), string.Empty);
//    }

//    public override void SessionReceive(IServer server, SessionReceiveEventArgs e)
//    {
//        try
//        {
//            var session = e.Session;
//            var stream = e.Stream.ToPipeStream();
//            var reader = new BinaryReader(stream);
//            // string request = Encoding.ASCII.GetString(reader.ReadBytes((int)stream.Length)); // Читаем весь запрос сразу
//            // Console.WriteLine($"Received:\r\n{request}");
//            string request = "";

//            var rtspRequest = RtspRequestMessage.CreateRtspRequestMessage(stream);

//            if (rtspRequest == null)
//            {
//                // Отправляем ответ об ошибке, если запрос не распознан.
//                Console.WriteLine("Invalid RTSP request.");
//                SendRtspResponse(session, "RTSP/1.0 400 Bad Request\r\nCSeq: 0\r\n\r\n");
//                return;
//            }

//            Console.WriteLine($"Method: {rtspRequest.RequestTyped}, CSeq: {rtspRequest.CSeq}, URL: {rtspRequest.RtspUri}, ClientID: {session.ID}");

//            if (rtspRequest.RequestTyped == RtspRequestMessage.RequestType.OPTIONS)
//            {
//                HandleOptions(session, rtspRequest);
//                return;
//            }

//            if (!CheckAuthorization(session, rtspRequest))
//                return;

//            switch (rtspRequest.RequestTyped)
//            {
//                case RtspRequestMessage.RequestType.OPTIONS:
//                    HandleOptions(session, rtspRequest);
//                    break;
//                case RtspRequestMessage.RequestType.DESCRIBE:
//                    HandleDescribe(session, rtspRequest);
//                    break;
//                case RtspRequestMessage.RequestType.SETUP when rtspRequest is RtspRequestSetup requestSetup:
//                    HandleSetup(session, requestSetup);
//                    break;
//                // case "PLAY":
//                //     HandlePlay(session, rtspRequest.CSeq);
//                //     break;
//                // case "TEARDOWN":
//                //     HandleTeardown(session, rtspRequest.CSeq);
//                //     break;
//                default:
//                    HandleNotImplemented(session, rtspRequest);
//                    break;
//            }
//        }
//        catch (BXException)
//        {
//            //ignore
//        }
//        catch (Exception ex)
//        {
//            Console.WriteLine($"Error processing request: {ex.Message}");
//            SendRtspResponse(e.Session, "RTSP/1.0 500 Internal Server Error\r\nCSeq: 0\r\n\r\n");
//        }
//    }

//    private bool CheckAuthorization(ISession session, RtspRequestMessage rtspRequest)
//    {
//        if (rtspRequest.Headers.ContainsKey("Authorization"))
//        {
//            if (!_authentication.IsValid(rtspRequest))
//            {
//                // Send a 401 Authentication Failed reply, then close the RTSP Socket
//                var authorizationResponse = rtspRequest.CreateResponse();
//                authorizationResponse.AddHeader("WWW-Authenticate", _authentication.GetServerResponse()); // 'Basic' or 'Digest'
//                authorizationResponse.ReturnCode = 401;
//                session.Send(authorizationResponse);
//                return false;
//            }
//        }
//        else
//        {
//            // Send a 401 Authentication Failed with extra info in WWW-Authenticate to tell the Client if we are using Basic or Digest Authentication
//            var authorizationResponse = rtspRequest.CreateResponse();
//            authorizationResponse.AddHeader("WWW-Authenticate", _authentication.GetServerResponse());
//            authorizationResponse.ReturnCode = 401;
//            session.Send(authorizationResponse);
//            return false;
//        }

//        return true;
//    }

//    private void HandleNotImplemented(ISession session, RtspRequestMessage requestMessage)
//    {
//        var response = requestMessage.CreateResponse();
//        response.ReturnCode = 501;
//        session.Send(response);
//    }

//    private void HandleOptions(ISession session, RtspRequestMessage requestMessage)
//    {
//        var response = requestMessage.CreateResponse();
//        session.Send(response);
//    }

//    private void HandleDescribe(ISession session, RtspRequestMessage requestMessage)
//    {
//        var describeResponse = requestMessage.CreateResponse();
//        describeResponse.AddHeader("Content-Base", $"{requestMessage.RtspUri}");
//        describeResponse.AddHeader("Content-Type", "application/sdp");
//        describeResponse.Body = GenerateSDP();
//        session.Send(describeResponse);
//    }

//    private string GenerateSDP()
//    {
//        return @"x-Accept-Dynamic-Rate: 1
//x-Accept-Retransmit: our-retransmit
//v=0
//o=- 0 0 IN IP4 0.0.0.0
//c=IN IP4 0.0.0.0
//t=0 0
//a=range:npt=now-
//a=control:*
//m=video 0 RTP/AVP 96
//a=fmtp:96 packetization-mode=1; profile-level-id=42C016; sprop-parameter-sets=Z0LAFo2NUFAekIAAAAMAgAAACkeEAhU=,aM4xsg==
//a=rtpmap:96 H264/90000
//a=control:trackID=0";
//    }

//    private void HandleSetup(ISession session, RtspRequestSetup requestMessage)
//    {
//        var transport = requestMessage.GetTransports()[0];
//        RtspTransport transportReply = null;
//        IRtpTransport rtpTransport = null;
//        if (transport.LowerTransport == RtspTransport.LowerTransportType.TCP)
//        {
//            // Debug.Assert(transport.Interleaved != null, "If transport.Interleaved is null here the program did not handle well connection problem");
//            // rtpTransport = new RtpTcpTransport(listener)
//            // {
//            //     DataChannel = transport.Interleaved.First,
//            //     ControlChannel = transport.Interleaved.Second,
//            // };
//            // // RTP over RTSP mode
//            // transportReply = new RtspTransport()
//            // {
//            //     SSrc = SSRC.ToString("X8"), // Convert to Hex, padded to 8 characters
//            //     LowerTransport = RtspTransport.LowerTransportType.TCP,
//            //     Interleaved = new PortCouple(transport.Interleaved.First, transport.Interleaved.Second)
//            // };
//        }

//        // var setupResponse = requestMessage.CreateResponse();
//        // session.Send(setupResponse);
//        // // Здесь должна быть логика установки RTP, но для простоты мы просто отправляем OK
//        // string response = $"RTSP/1.0 200 OK\r\nCSeq: {cseq}\r\nTransport: RTP/AVP;unicast;client_port=8000-8001\r\nSession: 12345678\r\n\r\n";
//        // SendRtspResponse(session, response);
//    }

//    private void SendRtspResponse(ISession session, string response)
//    {
//        Console.WriteLine($"Sending:\r\n{response}");
//        session.Server.Send(Encoding.ASCII.GetBytes(response), session);
//        //server.Send(Encoding.ASCII.GetBytes(response), session);
//    }
//}




