using System.Buffers.Binary;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Mse.Tests.TestDoubles;
using NtStreamer.Application.Mse;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace Mse.Tests;

/// <summary>
/// Регрессия на Opus-трек в fMP4: init-сегмент должен собираться без исключений и содержать
/// валидный dOps. Для channel mapping family 0 таблица маппинга на провод НЕ пишется
/// (RFC 7845 §5.1.1), поэтому размер бокса строго 19 байт; лишние байты делают OpusHead
/// невалидным, и браузер отсоединяет SourceBuffer на append.
/// </summary>
public class Fmp4AudioInitSegmentTests
{
    private static readonly byte[] Sps = { 0x67, 0x42, 0x00, 0x0A, 0xF8, 0x41, 0xA2 };
    private static readonly byte[] Pps = { 0x68, 0xCE, 0x38, 0x80 };

    private static readonly byte[] Idr0 = { 0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x08 };
    private static readonly byte[] Idr1 = { 0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x8C, 0x08 };
    private static readonly byte[] Idr2 = { 0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x08 };

    [Fact]
    public async Task OpusTrack_ProducesInitSegmentWithValidDops()
    {
        var video = new FakeH264VideoTrack(Sps, Pps) { Index = 0, TrackId = "v0" };
        var audio = new OpusTrack { Index = 1, TrackId = "a1" };
        var channel = new FakeMediaChannel("ch-opus", video, audio);

        var factory = new Fmp4MuxerFactory(Options.Create(new MuxerConfig { Fmp4FragmentMs = 0 }));
        using var subscriber = new MseMuxerSubscriber(channel, factory, new[] { 0, 1 });

        using var socket = new FakeWebSocket();
        subscriber.AddClient(new MseWebSocketClient(socket, "127.0.0.1:1"));

        // H264 нужно 3 пакета с frame_num dance, чтобы финализировать сэмпл; Opus keyframe
        // не требует, так что два сэмпла прогоняют аудио-трек через тот же builder.
        using var reader = new TestPacketReader();
        reader.Add(PooledMediaPacket.Create(Idr0, CodecType.H264, 0, TimeSpan.Zero, true));
        reader.Add(PooledMediaPacket.Create(Idr1, CodecType.H264, 0, TimeSpan.FromMilliseconds(40), true));
        reader.Add(PooledMediaPacket.Create(Idr2, CodecType.H264, 0, TimeSpan.FromMilliseconds(80), true));
        reader.Add(PooledMediaPacket.Create(new byte[80], CodecType.OPUS, 1, TimeSpan.Zero));
        reader.Add(PooledMediaPacket.Create(new byte[80], CodecType.OPUS, 1, TimeSpan.FromMilliseconds(20)));
        subscriber.StartReading(reader);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var init = await socket.Sent.Reader.ReadAsync(cts.Token);

        var boxes = Mp4BoxReader.ReadTopLevelBoxTypes(init);
        boxes.Should().Contain("ftyp").And.Contain("moov");

        var ascii = Encoding.ASCII.GetString(init);
        ascii.Should().Contain("Opus");
        ascii.Should().Contain("dOps");

        // "Encapsulation of Opus in ISOBMFF" §4.3.1: sample entry samplerate = 48000 << 16.
        IndexOf(init, new byte[] { 0xBB, 0x80, 0x00, 0x00 })
            .Should().BeGreaterThanOrEqualTo(0, "Opus sample entry must advertise 48000<<16");

        var dopsFourCC = Encoding.ASCII.GetBytes("dOps");
        var dopsIndex = IndexOf(init, dopsFourCC);
        dopsIndex.Should().BeGreaterThanOrEqualTo(4);

        var dopsSize = BinaryPrimitives.ReadUInt32BigEndian(init.AsSpan(dopsIndex - 4, 4));
        dopsSize.Should().Be(19, "family 0 OpusHead is 8-byte header + 11-byte payload, no mapping table");
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i + needle.Length <= haystack.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }
            if (match) return i;
        }
        return -1;
    }
}
