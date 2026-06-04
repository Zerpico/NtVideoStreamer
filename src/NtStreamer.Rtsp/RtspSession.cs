using Microsoft.Extensions.Logging;
using NetCoreServer;
using NtStreamer.Common;
using NtStreamer.Core;
using NtStreamer.Core.Media;
using NtStreamer.Rtsp.Messages;
using System.Net.Sockets;
using System.Text;

namespace NtStreamer.Rtsp.Session;

internal class RtspSession : TcpSession
{
    private readonly ILogger _logger;
    private readonly StreamingCore _streamingCore;
    private readonly RtspRtpParser _parser = new();
    private readonly Dictionary<string, Func<RtspRequestMessage, Task>> _rtspMessageHandle;

    private readonly RtspSdpParser _sdpParser = new();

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


    public RtspSession(TcpServer server, StreamingCore streamingCore, ILogger logger) : base(server)
    {
        _logger = logger;
        _streamingCore = streamingCore;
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
        var urlParser = new UrlParser(message.RtspUri);
        var channel = _streamingCore.TryGetChannel(urlParser.Path);

        if (channel == null)
        {
            await SendStreamNotFound(message);
            return;
        }

        var sdp = (channel.Tracks[0] as H264Track).BuildSdpMediaSection(96);
        _sdpParser.Parse(sdp);

        if (_sdpParser.SdpMedia.Count == 0)
        {
            await SendStreamNotFound(message);
            return;
        }

        var response = message.CreateResponse();
        response.Data = new Memory<byte>(Encoding.ASCII.GetBytes(sdp));
        SendAsync(response.GetResponseRaw());
    }

    private async Task SendStreamNotFound(RtspRequestMessage message)
    {
        var response = message.CreateResponse();
        response.ReturnCode = 404;
        response.AddHeader("Connection: Close");
        SendAsync(response.GetResponseRaw());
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