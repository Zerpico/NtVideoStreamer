using Microsoft.Extensions.Logging;
using NetCoreServer;
using NtStreamer.Common;
using NtStreamer.Rtsp.Messages;
using System.Net.Sockets;

namespace NtStreamer.Rtsp.Session;

internal class RtspSession : TcpSession
{
    private readonly ILogger _logger;
    private readonly RtspRtpParser _parser = new();
    private readonly Dictionary<string, Func<RtspRequestMessage, Task>> _rtspMessageHandle;

    //{"DESCRIBE", &RtspConnection::handleDescribe},
    //{ "ANNOUNCE", &RtspConnection::handleAnnounce},
    //{ "RECORD", &RtspConnection::handleRecord},
    //{ "SETUP", &RtspConnection::handleSetup},
    //{ "PLAY", &RtspConnection::handlePlay},
    //{ "PAUSE", &RtspConnection::handlePause},
    //{ "TEARDOWN", &RtspConnection::handleTeardown},
    //{ "GET", &RtspConnection::handleGet},
    //{ "POST", &RtspConnection::handlePost},
    //{ "SET_PARAMETER", &RtspConnection::handleSetParam},
    //{ "GET_PARAMETER", &RtspConnection::handleGetParam}


    public RtspSession(TcpServer server, ILogger logger) : base(server)
    {
        _logger = logger;
        _parser.OnNewRtspMessage += OnNewRtspMessage;
        _rtspMessageHandle = new Dictionary<string, Func<RtspRequestMessage, Task>>()
        {
            ["OPTIONS"] = HandleOption,
            ["DESCRIBE"] = HandleDescribe,
            ["SETUP"] = HandleSetup,
            ["PLAY"] = HandlePlay,
            ["PAUSE"] = HandlePause,
            ["TEARDOWN"] = HandleTeardown
        };
    }
    protected override void OnConnected()
    {
        _logger.LogInformation("Client {Id} from {Ip} connected", Id, this.Socket.RemoteEndPoint);
    }

    protected override void OnDisconnected()
    {
        if (!IsSocketDisposed)
            _logger.LogInformation("Client {Id} from {Ip} disconnected", Id, this.Socket?.RemoteEndPoint);
        else _logger.LogInformation("Client {Id} disconnected", Id);
    }


    protected override void OnReceived(byte[] buffer, long offset, long size)
    {
        _parser.Parse(buffer, (int)offset, (int)size);
    }

    protected override void OnError(SocketError error)
    {
        Console.WriteLine($"Chat TCP session caught an error with code {error}");
    }

    private void OnNewRtspMessage(RtspRequestMessage message)
    {
        _rtspMessageHandle[message.Method](message);
    }

    private Task HandleOption(RtspRequestMessage message)
    {
        var response = message.CreateResponse();
        SendAsync(response.GetResponseRaw());
        return Task.CompletedTask;
    }
    private async Task HandleDescribe(RtspRequestMessage message)
    {
        var response = message.CreateResponse();
        var urlParser = new UrlParser(message.RtspUri);
       
        //await MediaSource.GetOrCreateAsync(urlParser.Path, urlParser.Vhost, urlParser.Protocol, urlParser.Type,
        //    (c) =>
        //    {
        //        _loop.Async(() =>
        //        {

        //        });
        //    },
        //    null, this);
    }

    private Task HandleSetup(RtspRequestMessage message)
    {
        var response = message.CreateResponse();
        response.ReturnCode = 200;
        response.Headers["Transport"] = "RTP/AVP/TCP;unicast;client_port=554";
        SendAsync(response.GetResponseRaw());
        return Task.CompletedTask;
    }

    private Task HandlePlay(RtspRequestMessage message)
    {
        var response = message.CreateResponse();
        response.ReturnCode = 200;
        SendAsync(response.GetResponseRaw());
        return Task.CompletedTask;
    }

    private Task HandlePause(RtspRequestMessage message)
    {
        var response = message.CreateResponse();
        response.ReturnCode = 200;
        SendAsync(response.GetResponseRaw());
        return Task.CompletedTask;
    }

    private Task HandleTeardown(RtspRequestMessage message)
    {
        var response = message.CreateResponse();
        response.ReturnCode = 200;
        SendAsync(response.GetResponseRaw());
        // Close the connection after teardown
      //  DisconnectAsync();
        return Task.CompletedTask;
    }
}