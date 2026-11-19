using System.Collections.Generic;
using System.Text;
using NtStreamer.Rtsp.Messages;
using NtStreamer.Rtsp.Transport;
using Xunit;

namespace NtStreamer.Rtsp.Tests;

/// <summary>
/// Парсер должен разделять в одном TCP-потоке текстовые RTSP-сообщения и бинарные
/// interleaved-кадры (RFC 2326 §10.12). Такая смесь приходит от клиента ("Domination"),
/// который шлёт RTCP receiver report между OPTIONS keep-alive.
/// </summary>
public class RtspRtpParserTests
{
    private const string Options1 =
        "OPTIONS rtsp://192.168.4.199/live/ch0/ RTSP/1.0\r\nCSeq: 1\r\nUser-Agent: Domination\r\n\r\n";
    private const string Options2 =
        "OPTIONS rtsp://192.168.4.199/live/ch0/ RTSP/1.0\r\nCSeq: 2\r\nUser-Agent: Domination\r\n\r\n";

    /// <summary>Interleaved-кадр: '$' | channel | length(2 BE) | data.</summary>
    private static byte[] Interleaved(byte channel, byte[] payload)
    {
        var frame = new byte[4 + payload.Length];
        frame[0] = (byte)'$';
        frame[1] = channel;
        frame[2] = (byte)(payload.Length >> 8);
        frame[3] = (byte)(payload.Length & 0xFF);
        System.Array.Copy(payload, 0, frame, 4, payload.Length);
        return frame;
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var ms = new List<byte>();
        foreach (var p in parts) ms.AddRange(p);
        return ms.ToArray();
    }

    [Fact]
    public void InterleavedRtcpBetweenOptions_ParsesBothOptions_AndCapturesFrame()
    {
        var rtcp = new byte[] { 0x81, 0xC9, 0x00, 0x07, 0xDE, 0xAD, 0xBE, 0xEF }; // фейковый RTCP RR
        var wire = Concat(
            Encoding.ASCII.GetBytes(Options1),
            Interleaved(channel: 1, rtcp),
            Encoding.ASCII.GetBytes(Options2));

        var (messages, frames) = Run(wire, chunkSize: int.MaxValue);

        Assert.Equal(2, messages.Count);
        Assert.All(messages, m => Assert.Equal("OPTIONS", m.Request));
        Assert.Equal(1, messages[0].CSeq);
        Assert.Equal(2, messages[1].CSeq);

        Assert.Single(frames);
        Assert.Equal(1, frames[0].channel);
        Assert.Equal(rtcp, frames[0].data);
    }

    [Fact]
    public void Stream_SplitByteByByte_StillFramesCorrectly()
    {
        var rtcp = new byte[] { 0x81, 0xC9, 0x00, 0x07, 0x11, 0x22, 0x33, 0x44 };
        var wire = Concat(
            Encoding.ASCII.GetBytes(Options1),
            Interleaved(channel: 3, rtcp),
            Encoding.ASCII.GetBytes(Options2));

        // Дробим поток по 1 байту - проверяем устойчивость к частичным чтениям из сокета.
        var (messages, frames) = Run(wire, chunkSize: 1);

        Assert.Equal(2, messages.Count);
        Assert.Single(frames);
        Assert.Equal(3, frames[0].channel);
        Assert.Equal(rtcp, frames[0].data);
    }

    [Fact]
    public void MultipleInterleavedFrames_BackToBack_AllCaptured()
    {
        var wire = Concat(
            Interleaved(1, new byte[] { 0x01, 0x02 }),
            Interleaved(3, new byte[] { 0x03, 0x04, 0x05 }),
            Encoding.ASCII.GetBytes(Options1));

        var (messages, frames) = Run(wire, chunkSize: int.MaxValue);

        Assert.Single(messages);
        Assert.Equal(2, frames.Count);
        Assert.Equal(2, frames[0].data.Length);
        Assert.Equal(3, frames[1].data.Length);
    }

    [Fact]
    public void ZeroLengthInterleavedFrame_IsConsumed()
    {
        var wire = Concat(
            Interleaved(2, System.Array.Empty<byte>()),
            Encoding.ASCII.GetBytes(Options1));

        var (messages, frames) = Run(wire, chunkSize: int.MaxValue);

        Assert.Single(messages);
        Assert.Single(frames);
        Assert.Empty(frames[0].data);
    }

    [Fact]
    public void RequestBody_IsCopiedBeforeBufferShift()
    {
        // Тело и следующий запрос в одном буфере: старый парсер отдавал срез в _buffer,
        // который RemoveFromBuffer затирал данными следующего сообщения.
        const string first =
            "OPTIONS rtsp://192.168.4.199/live/ch0/ RTSP/1.0\r\nCSeq: 1\r\nContent-Length: 5\r\n\r\nHELLO";

        var wire = Concat(Encoding.ASCII.GetBytes(first), Encoding.ASCII.GetBytes(Options2));

        var (messages, _) = Run(wire, chunkSize: int.MaxValue);

        Assert.Equal(2, messages.Count);
        Assert.Equal("HELLO", Encoding.ASCII.GetString(messages[0].Data.Span));
    }

    [Fact]
    public void TooLargeContentLength_IsRejected()
    {
        const string request =
            "OPTIONS rtsp://192.168.4.199/live/ch0/ RTSP/1.0\r\nCSeq: 1\r\nContent-Length: 100000000\r\n\r\n";

        var wire = Encoding.ASCII.GetBytes(request);

        using var parser = new RtspRtpParser();
        Assert.Throws<InvalidDataException>(() => parser.Parse(wire, 0, wire.Length));
    }

    [Fact]
    public void UnboundedHeader_IsRejected()
    {
        // Клиент не присылает "\r\n\r\n" и копит буфер: должен сработать предел заголовка,
        // а не рост памяти до OOM.
        var wire = new byte[32 * 1024];
        System.Array.Fill(wire, (byte)'A');

        using var parser = new RtspRtpParser();
        Assert.Throws<InvalidDataException>(() => parser.Parse(wire, 0, wire.Length));
    }

    private static (List<RtspRequestMessage> messages, List<(byte channel, byte[] data)> frames) Run(
        byte[] wire, int chunkSize)
    {
        using var parser = new RtspRtpParser();
        var messages = new List<RtspRequestMessage>();
        var frames = new List<(byte, byte[])>();
        parser.OnNewRtspMessage += m => messages.Add(m);
        parser.OnInterleavedFrame += (ch, data) => frames.Add((ch, data));

        int offset = 0;
        while (offset < wire.Length)
        {
            int n = System.Math.Min(chunkSize, wire.Length - offset);
            parser.Parse(wire, offset, n);
            offset += n;
        }

        return (messages, frames);
    }
}
