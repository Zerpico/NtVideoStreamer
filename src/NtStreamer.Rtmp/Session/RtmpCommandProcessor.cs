using System.Buffers.Binary;
using Microsoft.Extensions.Logging;
using NtStreamer.Application.Delivery;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Media;
using NtStreamer.Rtmp.Protocol;

namespace NtStreamer.Rtmp.Session;

/// <summary>
/// Обрабатывает AMF0-команды и управляющие сообщения RTMP. Не знает про сокет:
/// отправка и закрытие идут через <see cref="IRtmpSessionHost"/>.
/// </summary>
public sealed class RtmpCommandProcessor
{
    private const uint ControlChunkStreamId = 2;
    private const uint CommandChunkStreamId = 3;
    private const uint MediaStreamId = 1;
    private const uint WindowAcknowledgementSize = 5_000_000;
    private const uint OutChunkSize = 4096;

    private readonly IChannelRegistry _registry;
    private readonly IRtmpSessionHost _host;
    private readonly ILogger _logger;
    private readonly TimeSpan _configWait;
    private readonly object _stateLock = new();

    private bool _connected;
    private string _app = string.Empty;
    private volatile uint _streamId = MediaStreamId;
    private bool _playing;

    public RtmpCommandProcessor(IChannelRegistry registry, IRtmpSessionHost host, ILogger logger,
        TimeSpan? configWait = null)
    {
        _registry = registry;
        _host = host;
        _logger = logger;
        _configWait = configWait ?? TimeSpan.FromSeconds(5);
    }

    public bool IsPlaying
    {
        get
        {
            lock (_stateLock)
                return _playing;
        }
    }

    public uint StreamId => _streamId;

    private void SetPlaying(bool value)
    {
        lock (_stateLock)
            _playing = value;
    }

    public void Process(RtmpMessage message)
    {
        switch (message.Type)
        {
            case RtmpMessageType.Invoke:
                HandleCommand(message, skip: 0);
                break;
            case RtmpMessageType.FlexMessage:
                HandleCommand(message, skip: message.Payload.Length > 0 && message.Payload[0] == 0 ? 1 : 0);
                break;
            case RtmpMessageType.UserControl:
                HandleUserControl(message);
                break;
            case RtmpMessageType.WindowAckSize when message.Payload.Length >= 4:
                _host.WindowAckSize = BinaryPrimitives.ReadUInt32BigEndian(message.Payload);
                break;
            case RtmpMessageType.Acknowledgement:
            case RtmpMessageType.SetPeerBandwidth:
            case RtmpMessageType.SetChunkSize:
            case RtmpMessageType.Abort:
                break;
            default:
                _logger.LogTrace("Ignoring RTMP message type {Type} from {Session}", message.Type, _host.SessionId);
                break;
        }
    }

    private void HandleCommand(RtmpMessage message, int skip)
    {
        var payload = message.Payload.AsSpan(skip);
        if (!Amf0Reader.TryReadCommand(payload, out var command))
        {
            _logger.LogWarning("Invalid AMF0 command from {Session}", _host.SessionId);
            return;
        }

        if (!_connected && command.Name != "connect")
        {
            _logger.LogWarning("RTMP command {Command} before connect from {Session}", command.Name, _host.SessionId);
            return;
        }

        switch (command.Name)
        {
            case "connect":
                HandleConnect(command);
                break;
            case "createStream":
                HandleCreateStream(command);
                break;
            case "play":
                HandlePlay(message, command);
                break;
            case "publish":
                RejectPublish(command);
                break;
            case "FCPublish":
            case "releaseStream":
                _logger.LogDebug("Ignoring RTMP command {Command} from {Session}", command.Name, _host.SessionId);
                break;
            case "deleteStream":
            case "closeStream":
            case "FCUnsubscribe":
                Close();
                break;
            case "getStreamLength":
                SendCommand("_result", command.TransactionId, message.StreamId,
                    Amf0Value.Null, Amf0Value.Of(0d));
                break;
            case "pause":
                SendStatus(command.TransactionId, RtmpStatusCodes.PauseFailed, "error",
                    "Live stream cannot be paused.");
                break;
            case "seek":
                SendStatus(command.TransactionId, RtmpStatusCodes.SeekFailed, "error",
                    "Live stream cannot be seeked.");
                break;
            case "receiveAudio":
                _host.ReceiveAudio = FirstBooleanArgument(command, true);
                break;
            case "receiveVideo":
                _host.ReceiveVideo = FirstBooleanArgument(command, true);
                break;
            default:
                _logger.LogDebug("Unsupported RTMP command {Command} from {Session}", command.Name, _host.SessionId);
                break;
        }
    }

    private void HandleConnect(Amf0Command command)
    {
        _app = ObjectStringArgument(command, "app");

        if (string.IsNullOrWhiteSpace(_app))
        {
            _logger.LogWarning("RTMP connect without app from {Session}", _host.SessionId);
            SendCommand("_error", command.TransactionId, 0,
                Amf0Value.Null,
                StatusObject("error", RtmpStatusCodes.ConnectRejected, "Application name is required."));
            _host.Disconnect();
            return;
        }

        _connected = true;

        Span<byte> window = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(window, WindowAcknowledgementSize);
        _host.SendMessage(RtmpMessageType.WindowAckSize, ControlChunkStreamId, 0, 0, window);

        Span<byte> peer = stackalloc byte[5];
        BinaryPrimitives.WriteUInt32BigEndian(peer, WindowAcknowledgementSize);
        peer[4] = 2; // dynamic
        _host.SendMessage(RtmpMessageType.SetPeerBandwidth, ControlChunkStreamId, 0, 0, peer);

        Span<byte> chunkSize = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(chunkSize, OutChunkSize);
        _host.SendMessage(RtmpMessageType.SetChunkSize, ControlChunkStreamId, 0, 0, chunkSize);

        SendCommand("_result", command.TransactionId, 0,
            Amf0Value.Object(new Dictionary<string, Amf0Value>
            {
                ["fmsVer"] = Amf0Value.Of("FMS/3,0,1,123"),
                ["capabilities"] = Amf0Value.Of(31d)
            }),
            Amf0Value.Object(new Dictionary<string, Amf0Value>
            {
                ["level"] = Amf0Value.Of("status"),
                ["code"] = Amf0Value.Of(RtmpStatusCodes.ConnectSuccess),
                ["description"] = Amf0Value.Of("Connection succeeded."),
                ["objectEncoding"] = Amf0Value.Of(0d)
            }));
    }

    private void HandleCreateStream(Amf0Command command)
    {
        _streamId = MediaStreamId;
        SendCommand("_result", command.TransactionId, 0, Amf0Value.Null, Amf0Value.Of((double)MediaStreamId));
    }

    private void HandlePlay(RtmpMessage message, Amf0Command command)
    {
        if (IsPlaying)
        {
            SendStatus(command.TransactionId, RtmpStatusCodes.PlayFailed, "error", "Already playing.");
            return;
        }

        var streamName = FirstStringArgument(command);
        var path = RtmpPathResolver.Resolve(_app, streamName);
        if (path is null)
        {
            RejectPlay($"Stream '{streamName}' not found.");
            return;
        }

        var channel = _registry.TryGetChannel(path);
        if (channel is null)
        {
            RejectPlay($"Channel '{path}' not found.");
            return;
        }

        var tracks = RtmpTrackSelection.Select(channel);
        if (tracks.Count == 0)
        {
            RejectPlay($"Channel '{path}' has no supported tracks.");
            return;
        }

        if (!WaitForConfig(tracks))
        {
            _logger.LogWarning("RTMP play {Path}: track configuration is not ready", path);
            SendStatus(command.TransactionId, RtmpStatusCodes.PlayFailed, "error",
                "Stream configuration is not ready.");
            _host.Disconnect();
            return;
        }

        _streamId = message.StreamId == 0 ? MediaStreamId : message.StreamId;

        SendStreamBegin();
        SendStatus(command.TransactionId, RtmpStatusCodes.PlayReset, "status",
            "Resetting and playing stream.");
        SendStatus(command.TransactionId, RtmpStatusCodes.PlayStart, "status", "Started playing.");

        SendSampleAccess();
        SendMetadata(tracks);

        if (!_host.Subscribe(channel, tracks))
        {
            _logger.LogWarning("RTMP play {Path}: subscribe failed", path);
            SendStatus(command.TransactionId, RtmpStatusCodes.PlayFailed, "error", "Subscribe failed.");
            _host.Disconnect();
            return;
        }

        SetPlaying(true);
        _logger.LogInformation("RTMP client {Session} plays '{Path}'", _host.SessionId, path);
    }

    private void SendStreamBegin() => SendUserControl(0, _streamId);

    private void SendStreamEof() => SendUserControl(1, _streamId);

    private void SendUserControl(ushort eventType, uint value)
    {
        Span<byte> payload = stackalloc byte[6];
        BinaryPrimitives.WriteUInt16BigEndian(payload, eventType);
        BinaryPrimitives.WriteUInt32BigEndian(payload[2..], value);
        _host.SendMessage(RtmpMessageType.UserControl, ControlChunkStreamId, 0, 0, payload);
    }

    /// <summary>Сообщает клиенту, что трансляция закончилась (канал выключили/удалили).</summary>
    public void NotifyPlaybackStopped()
    {
        bool wasPlaying;
        lock (_stateLock)
        {
            wasPlaying = _playing;
            _playing = false;
        }

        if (!wasPlaying)
            return;

        SendStatus(0, RtmpStatusCodes.PlayStop, "status", "Playback stopped.");
        SendStreamEof();
    }

    private void SendSampleAccess()
    {
        var writer = new Amf0Writer();
        writer.WriteString("|RtmpSampleAccess");
        writer.WriteBoolean(true);
        writer.WriteBoolean(true);
        _host.SendMessage(RtmpMessageType.Data, CommandChunkStreamId, _streamId, 0, writer.ToArray());
    }

    private void SendMetadata(IReadOnlyList<MediaTrack> tracks)
    {
        var metadata = new Dictionary<string, Amf0Value>
        {
            ["duration"] = Amf0Value.Of(0d)
        };

        var video = tracks.OfType<VideoTrack>().FirstOrDefault();
        if (video is not null)
        {
            metadata["width"] = Amf0Value.Of((double)video.Width);
            metadata["height"] = Amf0Value.Of((double)video.Height);
            metadata["framerate"] = Amf0Value.Of(video.FrameRate);
            metadata["videocodecid"] = Amf0Value.Of(VideoCodecId(video.CodecType));
        }

        var audio = tracks.OfType<AudioTrack>().FirstOrDefault();
        if (audio is not null)
        {
            metadata["audiosamplerate"] = Amf0Value.Of((double)audio.SampleRate);
            metadata["audiocodecid"] = Amf0Value.Of(AudioCodecId(audio.CodecType));
            metadata["stereo"] = Amf0Value.Of(audio.Channels > 1);
        }

        var writer = new Amf0Writer();
        writer.WriteString("onMetaData");
        writer.WriteEcmaArray(metadata);
        _host.SendMessage(RtmpMessageType.Data, CommandChunkStreamId, _streamId, 0, writer.ToArray());
    }

    // legacy FLV codec id: H.264=7, HEVC=12, VP9=15; Enhanced RTMP сам кодек уточняет fourcc в тегах.
    private static double VideoCodecId(CodecType codec) => codec switch
    {
        CodecType.H264 => 7,
        CodecType.HEVC => 12,
        CodecType.VP9 => 15,
        _ => 0
    };

    private static double AudioCodecId(CodecType codec) => codec switch
    {
        CodecType.AAC => 10,
        CodecType.OPUS => 13,
        CodecType.MP3 => 2,
        CodecType.PCM_ALAW => 7,
        CodecType.PCM_MULAW => 8,
        _ => 0
    };

    private void HandleUserControl(RtmpMessage message)
    {
        if (message.Payload.Length < 2)
            return;

        var control = BinaryPrimitives.ReadUInt16BigEndian(message.Payload);
        if (control != 6 || message.Payload.Length < 6)
            return;

        var response = new byte[6];
        BinaryPrimitives.WriteUInt16BigEndian(response, 7); // ping response
        message.Payload.AsSpan(2, 4).CopyTo(response.AsSpan(2));
        _host.SendMessage(RtmpMessageType.UserControl, ControlChunkStreamId, 0, 0, response);
    }

    private void RejectPlay(string description)
    {
        _logger.LogWarning("RTMP play rejected: {Description}", description);
        SendStatus(0, RtmpStatusCodes.PlayStreamNotFound, "error", description);
        _host.Disconnect();
    }

    private void RejectPublish(Amf0Command command)
    {
        _logger.LogWarning("RTMP publish rejected from {Session}", _host.SessionId);
        SendStatus(command.TransactionId, RtmpStatusCodes.PublishBadName, "error",
            "This server does not accept publishing.");
        _host.Disconnect();
    }

    private void Close()
    {
        _host.Unsubscribe();
        _host.Disconnect();
    }

    private void SendStatus(double transactionId, string code, string level, string description)
    {
        SendCommand("onStatus", transactionId, _streamId,
            Amf0Value.Null,
            StatusObject(level, code, description));
    }

    private static Amf0Value StatusObject(string level, string code, string description) =>
        Amf0Value.Object(new Dictionary<string, Amf0Value>
        {
            ["level"] = Amf0Value.Of(level),
            ["code"] = Amf0Value.Of(code),
            ["description"] = Amf0Value.Of(description)
        });

    private void SendCommand(string name, double transactionId, uint streamId, params Amf0Value[] arguments)
    {
        var writer = new Amf0Writer();
        writer.WriteString(name);
        writer.WriteNumber(transactionId);
        foreach (var argument in arguments)
            writer.WriteValue(argument);

        _host.SendMessage(RtmpMessageType.Invoke, CommandChunkStreamId, streamId, 0, writer.ToArray());
    }

    private bool WaitForConfig(IReadOnlyList<MediaTrack> tracks)
    {
        var deadline = Environment.TickCount64 + (long)_configWait.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (tracks.All(track => track.IsConfigReady))
                return true;
            Thread.Sleep(20);
        }

        return tracks.All(track => track.IsConfigReady);
    }

    private static string FirstStringArgument(Amf0Command command)
    {
        foreach (var argument in command.Arguments)
        {
            if (argument.Type is Amf0Type.String or Amf0Type.LongString && argument.String is { } value)
                return value;
        }

        return string.Empty;
    }

    private static bool FirstBooleanArgument(Amf0Command command, bool fallback)
    {
        foreach (var argument in command.Arguments)
        {
            if (argument.Type == Amf0Type.Boolean)
                return argument.Boolean;
        }

        return fallback;
    }

    private static string ObjectStringArgument(Amf0Command command, string key)
    {
        foreach (var argument in command.Arguments)
        {
            if (argument.Properties is null)
                continue;
            foreach (var (name, value) in argument.Properties)
            {
                if (name == key && value.String is { } text)
                    return text;
            }
        }

        return string.Empty;
    }
}
