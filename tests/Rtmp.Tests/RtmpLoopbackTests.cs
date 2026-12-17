using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Rtmp;
using NtStreamer.Rtmp.Protocol;
using NtStreamer.Rtmp.Transport;
using Rtmp.Tests.TestDoubles;

namespace Rtmp.Tests;

public class RtmpLoopbackTests
{
    [Fact]
    public async Task Client_ConnectCreateStreamPlay_ReceivesStatusAndMedia()
    {
        var registry = new FakeChannelRegistry();
        registry.Add(LoopbackChannel.CreateReady("cam"));
        var port = FreeTcpPort();
        using var server = new RtmpServer(IPAddress.Loopback, port, registry, new NullMetricsSink(),
            NullLoggerFactory.Instance);
        server.Start().Should().BeTrue();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        var stream = client.GetStream();

        await HandshakeAsync(stream);
        await SendCommandAsync(stream, "connect", 1, 0,
            Object(("app", "live"), ("tcUrl", $"rtmp://127.0.0.1:{port}/live")));
        await SendCommandAsync(stream, "createStream", 2, 0);
        await SendCommandAsync(stream, "play", 0, 7, Amf0Value.Null, Amf0Value.Of("cam"));

        var received = await ReadMessagesAsync(stream, TimeSpan.FromSeconds(5),
            message => message.Type == RtmpMessageType.Audio
                       && message.Payload.Length > 1
                       && message.Payload[1] == 0x01);

        received.Should().Contain(m => m.Type == RtmpMessageType.Invoke && ParseName(m.Payload) == "onStatus");
        received.Should().Contain(m => m.Type == RtmpMessageType.Video && m.Payload[1] == 0x00);
        received.Should().Contain(m => m.Type == RtmpMessageType.Audio && m.Payload[1] == 0x00);
        received.Should().Contain(m => m.Type == RtmpMessageType.Video && m.Payload[1] == 0x01);
        received.Should().Contain(m => m.Type == RtmpMessageType.Audio && m.Payload[1] == 0x01);
        received.Where(m => m.Type is RtmpMessageType.Video or RtmpMessageType.Audio or RtmpMessageType.Data)
            .Should().OnlyContain(m => m.StreamId == 7);
        received.Should().Contain(m => m.Type == RtmpMessageType.UserControl
            && m.Payload.Length == 6
            && m.Payload[0] == 0 && m.Payload[1] == 0
            && m.Payload[2] == 0 && m.Payload[3] == 0 && m.Payload[4] == 0 && m.Payload[5] == 7);
    }

    [Fact]
    public async Task ServerWithAnyAddress_AcceptsIpv4AndIpv6()
    {
        if (!Socket.OSSupportsIPv6)
            return;

        var registry = new FakeChannelRegistry();
        var port = FreeTcpPort();
        using var server = new RtmpServer(IPAddress.Any, port, registry, new NullMetricsSink(),
            NullLoggerFactory.Instance);
        server.Start().Should().BeTrue();

        await ConnectAsync(IPAddress.Loopback, port);
        await ConnectAsync(IPAddress.IPv6Loopback, port);
    }

    private static async Task ConnectAsync(IPAddress address, int port)
    {
        using var client = new TcpClient(address.AddressFamily);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        await client.ConnectAsync(address, port, cts.Token);
        client.Connected.Should().BeTrue();
    }

    private static async Task HandshakeAsync(NetworkStream stream)
    {
        var c0c1 = new byte[1 + 1536];
        c0c1[0] = 3;
        Random.Shared.NextBytes(c0c1.AsSpan(1));
        await stream.WriteAsync(c0c1);

        var response = new byte[1 + 1536 + 1536];
        await ReadExactlyAsync(stream, response);
        await stream.WriteAsync(new byte[1536]);
    }

    private static async Task SendCommandAsync(NetworkStream stream, string name, double transaction,
        uint streamId, params Amf0Value[] arguments)
    {
        var amf = new Amf0Writer();
        amf.WriteString(name);
        amf.WriteNumber(transaction);
        foreach (var argument in arguments)
            amf.WriteValue(argument);

        var payload = amf.ToArray();
        var writer = new RtmpChunkWriter(chunkSize: 128);
        var buffer = new byte[writer.GetRequiredSize(3, 0, payload.Length)];
        var written = writer.Write(3, 0, RtmpMessageType.Invoke, streamId, payload, buffer);

        await stream.WriteAsync(buffer.AsMemory(0, written));
    }

    private static async Task<List<RtmpMessage>> ReadMessagesAsync(NetworkStream stream, TimeSpan timeout,
        Func<RtmpMessage, bool> stop)
    {
        var reader = new RtmpChunkReader();
        var messages = new List<RtmpMessage>();
        var buffer = new byte[16 * 1024];
        using var cts = new CancellationTokenSource(timeout);

        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer, cts.Token);
                if (read == 0)
                    break;

                reader.Feed(buffer.AsSpan(0, read), messages.Add);
                if (messages.Any(stop))
                    break;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }

        return messages;
    }

    private static async Task ReadExactlyAsync(NetworkStream stream, byte[] destination)
    {
        var offset = 0;
        while (offset < destination.Length)
        {
            var read = await stream.ReadAsync(destination.AsMemory(offset));
            if (read == 0)
                throw new IOException("Unexpected end of handshake.");
            offset += read;
        }
    }

    private static int FreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static Amf0Value Object(params (string Key, string Value)[] values) =>
        Amf0Value.Object(values.ToDictionary(v => v.Key, v => Amf0Value.Of(v.Value)));

    private static string ParseName(byte[] payload)
    {
        Amf0Reader.TryReadCommand(payload, out var command).Should().BeTrue();
        return command.Name;
    }
}
