using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Codec.Media;
using NtStreamer.Rtmp.Protocol;
using NtStreamer.Rtmp.Session;
using Rtmp.Tests.TestDoubles;

namespace Rtmp.Tests;

public class RtmpCommandProcessorTests
{
    [Fact]
    public void Connect_SendsControlMessagesAndSuccess()
    {
        var host = new FakeHost();
        var processor = Processor(host);

        processor.Process(Command("connect", 1, Object(("app", "live"), ("tcUrl", "rtmp://host/live"))));

        var types = host.Messages.Select(m => m.Type).ToList();
        types.Should().Contain(RtmpMessageType.WindowAckSize);
        types.Should().Contain(RtmpMessageType.SetPeerBandwidth);
        types.Should().Contain(RtmpMessageType.SetChunkSize);
        types.Should().Contain(RtmpMessageType.Invoke);
        ParseCode(host.Messages[^1].Payload).Should().Be(RtmpStatusCodes.ConnectSuccess);
    }

    [Fact]
    public void Play_UnknownChannel_SendsErrorAndDisconnects()
    {
        var host = new FakeHost();
        var processor = Processor(host);
        Connect(processor);

        processor.Process(Command("play", 0, Amf0Value.Null, Amf0Value.Of("missing")));

        host.Disconnected.Should().BeTrue();
        ParseCode(host.Messages[^1].Payload).Should().Be(RtmpStatusCodes.PlayStreamNotFound);
    }

    [Fact]
    public void Play_KnownChannel_SendsStatusesAndSubscribes()
    {
        var host = new FakeHost();
        var registry = RegistryWith("cam");
        var processor = Processor(host, registry);
        Connect(processor);

        processor.Process(Command("play", 0, Amf0Value.Null, Amf0Value.Of("cam")));

        var codes = host.Messages.Where(m => m.Type == RtmpMessageType.Invoke)
            .Select(m => ParseCode(m.Payload)).ToList();
        codes.Should().Contain(RtmpStatusCodes.PlayReset);
        codes.Should().Contain(RtmpStatusCodes.PlayStart);
        host.Messages.Should().Contain(m => m.Type == RtmpMessageType.UserControl
            && m.Payload.Length == 6
            && m.Payload[0] == 0 && m.Payload[1] == 0
            && m.Payload[5] == 1);
        host.Subscribed!.Select(t => t.Index).Should().Equal(0, 1);
        processor.IsPlaying.Should().BeTrue();
    }

    [Fact]
    public void SecondPlay_IsRejectedWithoutDisconnect()
    {
        var host = new FakeHost();
        var processor = Processor(host, RegistryWith("cam"));
        Connect(processor);
        processor.Process(Command("play", 0, Amf0Value.Null, Amf0Value.Of("cam")));
        var before = host.Messages.Count;

        processor.Process(Command("play", 0, Amf0Value.Null, Amf0Value.Of("cam")));

        host.Disconnected.Should().BeFalse();
        processor.IsPlaying.Should().BeTrue();
        host.SubscribeCount.Should().Be(1);
        host.Messages.Skip(before).Should().ContainSingle();
        ParseCode(host.Messages[^1].Payload).Should().Be(RtmpStatusCodes.PlayFailed);
    }

    [Fact]
    public void Publish_IsRejected()
    {
        var host = new FakeHost();
        var processor = Processor(host);
        Connect(processor);

        processor.Process(Command("publish", 0, Amf0Value.Null, Amf0Value.Of("cam")));

        host.Disconnected.Should().BeTrue();
        ParseCode(host.Messages[^1].Payload).Should().Be(RtmpStatusCodes.PublishBadName);
    }

    [Fact]
    public void Play_H265Opus_WritesCorrectMetadataCodecIds()
    {
        var host = new FakeHost();
        var registry = new FakeChannelRegistry();
        var video = new H265Track { Index = 0, TrackId = "v0" };
        video.SetParameterSets([0x40, 0x01, 0x0C],
            [0x42, 0x01, 0x01, 0x60, 0, 0, 0, 0x90, 0, 0, 0, 0, 0, 0x5A], [0x44, 0x01, 0xC0]);
        var audio = new OpusTrack { Index = 1, TrackId = "a1" };
        registry.Add(new FakeChannel("cam", video, audio));
        var processor = Processor(host, registry);
        Connect(processor);

        processor.Process(Command("play", 0, Amf0Value.Null, Amf0Value.Of("cam")));

        var data = host.Messages.First(m => m.Type == RtmpMessageType.Data
            && Amf0Reader.TryReadValue(m.Payload, out var first, out _)
            && first.String == "onMetaData");
        Amf0Reader.TryReadValue(data.Payload, out var name, out var read);
        name.String.Should().Be("onMetaData");
        Amf0Reader.TryReadValue(data.Payload.AsSpan(read), out var metadata, out _);
        var values = metadata.Properties!.ToDictionary(p => p.Key, p => p.Value);
        values["videocodecid"].Number.Should().Be(12);
        values["audiocodecid"].Number.Should().Be(13);
    }

    [Fact]
    public void Fcpublish_IsIgnored()
    {
        var host = new FakeHost();
        var processor = Processor(host);
        Connect(processor);
        var before = host.Messages.Count;

        processor.Process(Command("FCPublish", 2, Amf0Value.Null, Amf0Value.Of("cam")));

        host.Disconnected.Should().BeFalse();
        host.Messages.Count.Should().Be(before);
    }

    [Fact]
    public void Pause_IsRejected()
    {
        var host = new FakeHost();
        var processor = Processor(host, RegistryWith("cam"));
        Connect(processor);
        processor.Process(Command("play", 0, Amf0Value.Null, Amf0Value.Of("cam")));

        processor.Process(Command("pause", 0, Amf0Value.Null, Amf0Value.Of(true), Amf0Value.Of(0d)));

        ParseCode(host.Messages[^1].Payload).Should().Be(RtmpStatusCodes.PauseFailed);
        host.Disconnected.Should().BeFalse();
        processor.IsPlaying.Should().BeTrue();
    }

    [Fact]
    public void Seek_IsRejected()
    {
        var host = new FakeHost();
        var processor = Processor(host, RegistryWith("cam"));
        Connect(processor);
        processor.Process(Command("play", 0, Amf0Value.Null, Amf0Value.Of("cam")));

        processor.Process(Command("seek", 0, Amf0Value.Null, Amf0Value.Of(1000d)));

        ParseCode(host.Messages[^1].Payload).Should().Be(RtmpStatusCodes.SeekFailed);
        host.Disconnected.Should().BeFalse();
    }

    [Fact]
    public void NotifyPlaybackStopped_SendsStatusAndStreamEof()
    {
        var host = new FakeHost();
        var processor = Processor(host, RegistryWith("cam"));
        Connect(processor);
        processor.Process(Command("play", 0, Amf0Value.Null, Amf0Value.Of("cam")));

        processor.NotifyPlaybackStopped();

        host.Messages.Where(m => m.Type == RtmpMessageType.Invoke)
            .Select(m => ParseCode(m.Payload)).Should().Contain(RtmpStatusCodes.PlayStop);
        host.Messages.Should().Contain(m => m.Type == RtmpMessageType.UserControl
            && m.Payload.Length == 6
            && m.Payload[0] == 0 && m.Payload[1] == 1);
        processor.IsPlaying.Should().BeFalse();
    }

    [Fact]
    public void Amf3WrappedCommand_IsHandledAsAmf0()
    {
        var host = new FakeHost();
        var processor = Processor(host);
        Connect(processor);
        var payload = Command("createStream", 2).Payload;
        var wrapped = new byte[payload.Length + 1];
        wrapped[0] = 0x00;
        payload.CopyTo(wrapped, 1);

        processor.Process(new RtmpMessage(3, 0, RtmpMessageType.FlexMessage, 0, wrapped));

        ParseResultValue(host.Messages[^1].Payload).Should().Be(1);
    }

    [Fact]
    public void PingRequest_IsAnsweredWithPong()
    {
        var host = new FakeHost();
        var processor = Processor(host);
        var payload = new byte[] { 0x00, 0x06, 0x00, 0x00, 0x00, 0x2A };

        processor.Process(new RtmpMessage(2, 0, RtmpMessageType.UserControl, 0, payload));

        host.Messages.Single().Type.Should().Be(RtmpMessageType.UserControl);
        host.Messages[0].Payload.Should().Equal(0x00, 0x07, 0x00, 0x00, 0x00, 0x2A);
    }

    [Fact]
    public void GetStreamLength_ReturnsZeroDuration()
    {
        var host = new FakeHost();
        var processor = Processor(host);
        Connect(processor);

        processor.Process(Command("getStreamLength", 3, Amf0Value.Null, Amf0Value.Of("cam")));

        Amf0Reader.TryReadCommand(host.Messages[^1].Payload, out var result).Should().BeTrue();
        result.Arguments[0].Type.Should().Be(Amf0Type.Null);
        result.Arguments[1].Number.Should().Be(0);
    }

    [Fact]
    public void ReceiveAudioFalse_DisablesAudioOnHost()
    {
        var host = new FakeHost();
        var processor = Processor(host);
        Connect(processor);

        processor.Process(Command("receiveAudio", 0, Amf0Value.Null, Amf0Value.Of(false)));

        host.ReceiveAudio.Should().BeFalse();
    }

    private static RtmpCommandProcessor Processor(FakeHost host, FakeChannelRegistry? registry = null) =>
        new(registry ?? new FakeChannelRegistry(), host, NullLogger.Instance, TimeSpan.FromMilliseconds(50));

    private static FakeChannelRegistry RegistryWith(string path)
    {
        var registry = new FakeChannelRegistry();
        registry.Add(ReadyChannel(path));
        return registry;
    }

    private static FakeChannel ReadyChannel(string path)
    {
        var video = new H264Track { Index = 0, TrackId = "v0" };
        video.SetParameterSets([0x67, 0x64, 0x00, 0x1F], [0x68, 0xEE]);
        var audio = new AACTrack { Index = 1, TrackId = "a1" };
        audio.Configure(44100, 2, [0x12, 0x10]);
        return new FakeChannel(path, video, audio);
    }

    private static void Connect(RtmpCommandProcessor processor) =>
        processor.Process(Command("connect", 1, Object(("app", "live"), ("tcUrl", "rtmp://host/live"))));

    private static Amf0Value Object(params (string Key, string Value)[] values) =>
        Amf0Value.Object(values.ToDictionary(v => v.Key, v => Amf0Value.Of(v.Value)));

    private static RtmpMessage Command(string name, double transaction, params Amf0Value[] arguments)
    {
        var writer = new Amf0Writer();
        writer.WriteString(name);
        writer.WriteNumber(transaction);
        foreach (var argument in arguments)
            writer.WriteValue(argument);
        return new RtmpMessage(3, 0, RtmpMessageType.Invoke, 0, writer.ToArray());
    }

    private static string ParseCode(byte[] payload)
    {
        Amf0Reader.TryReadCommand(payload, out var command).Should().BeTrue();
        foreach (var argument in command.Arguments)
        {
            if (argument.Properties is null)
                continue;
            foreach (var (name, value) in argument.Properties)
            {
                if (name == "code" && value.String is { } code)
                    return code;
            }
        }

        return string.Empty;
    }

    private static double ParseResultValue(byte[] payload)
    {
        Amf0Reader.TryReadCommand(payload, out var command).Should().BeTrue();
        return command.Arguments.Last(a => a.Type == Amf0Type.Number).Number;
    }
}
