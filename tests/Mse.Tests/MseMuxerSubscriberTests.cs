using FluentAssertions;
using Microsoft.Extensions.Options;
using Mse.Tests.TestDoubles;
using NtStreamer.Application.Mse;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace Mse.Tests;

public class MseMuxerSubscriberTests
{
    // profile_idc=66 (baseline), level_idc=10, sps_id=0, 128x96, frame_mbs_only_flag=1, no VUI.
    private static readonly byte[] Sps = { 0x67, 0x42, 0x00, 0x0A, 0xF8, 0x41, 0xA2 };

    // pps_id=0, sps_id=0, entropy_coding_mode_flag=0 (CAVLC), no extras.
    private static readonly byte[] Pps = { 0x68, 0xCE, 0x38, 0x80 };

    // IDR slice_header: first_mb_in_slice=0, slice_type=7 (I), pps_id=0, frame_num=0,
    // idr_pic_id=0, pic_order_cnt_lsb=0, dec_ref_pic_marking=00, slice_qp_delta=0.
    private static readonly byte[] IdrSlice = { 0x65, 0x88, 0x84, 0x08 };

    // Same slice_header as IdrSlice but frame_num=1 (only bit changed, byte2 0x84->0x8C).
    // H264Track's access-unit boundary detector (SharpMP4/Tracks/H264Track.cs:295-316) only
    // flushes the buffered NAL to a fragment sample when a slice-header field like frame_num
    // changes between consecutive VCL NALs — two byte-identical IDR slices never trigger a
    // flush, so a real stream (and this test) needs frame_num to advance between samples.
    private static readonly byte[] IdrSliceFrame1 = { 0x65, 0x88, 0x8C, 0x08 };

    // Same slice_header as IdrSlice (frame_num back to 0) — H264Track.ProcessSample only ever
    // *emits* the previous access unit's buffered NAL when the CURRENT nal's fields cross a
    // boundary (see IdrSliceFrame1 comment). So sample N's bytes only become a builder sample
    // on sample N+1's call, and FragmentedMp4Builder.ProcessRawSample only closes a fragment
    // once SampleSizes.Count > 0 on entry — i.e. only on its *second* call for a track. Netting
    // out: it takes 3 delivered packets to observe 1 finalized fragment (packet1's bytes) —
    // packet2 crosses the AU boundary to turn packet1 into a builder sample (1st ProcessRawSample
    // call, buffers it), packet3 crosses the boundary again to turn packet2 into a sample (2nd
    // ProcessRawSample call, which finalizes packet1's buffered sample into a real fragment).
    private static readonly byte[] IdrSliceFrame0Again = { 0x65, 0x88, 0x84, 0x08 };

    private static readonly byte[] AnnexBStartCode = { 0x00, 0x00, 0x00, 0x01 };

    private static byte[] WrapAnnexB(byte[] nal)
    {
        var result = new byte[AnnexBStartCode.Length + nal.Length];
        AnnexBStartCode.CopyTo(result, 0);
        nal.CopyTo(result, AnnexBStartCode.Length);
        return result;
    }

    private static MseMuxerSubscriber CreateSubscriber(out FakeWebSocket socket) =>
        CreateSubscriber(Sps, Pps, out socket, out _);

    private static MseMuxerSubscriber CreateSubscriber(byte[]? sps, byte[]? pps, out FakeWebSocket socket, out CapturingLogger logger)
    {
        var track = new FakeH264VideoTrack(sps, pps) { Index = 0, TrackId = "v0" };
        var channel = new FakeMediaChannel("test-channel", track);

        logger = new CapturingLogger();
        // Нулевая длина фрагмента: каждый сэмпл сразу закрывает фрагмент — тесту не нужно
        // ждать накопления по времени.
        var engineFactory = new Fmp4MuxerFactory(Options.Create(new MuxerConfig { Fmp4FragmentMs = 0 }));
        var subscriber = new MseMuxerSubscriber(channel, engineFactory, new[] { track.Index }, logger: logger);

        socket = new FakeWebSocket();
        var client = new MseWebSocketClient(socket, "127.0.0.1:1");
        subscriber.AddClient(client);
        return subscriber;
    }

    private static async Task<byte[]> ReadNextAsync(FakeWebSocket socket)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        return await socket.Sent.Reader.ReadAsync(cts.Token);
    }

    [Fact]
    public async Task Muxer_SendsValidInitSegmentThenFragment_ToAttachedBrowserClient()
    {
        using var subscriber = CreateSubscriber(Sps, Pps, out var socket, out var logger);

        var packet1 = PooledMediaPacket.Create(WrapAnnexB(IdrSlice), CodecType.H264, streamIndex: 0, TimeSpan.Zero, isKeyPacket: true);
        var packet2 = PooledMediaPacket.Create(WrapAnnexB(IdrSliceFrame1), CodecType.H264, streamIndex: 0, TimeSpan.FromMilliseconds(40), isKeyPacket: true);
        var packet3 = PooledMediaPacket.Create(WrapAnnexB(IdrSliceFrame0Again), CodecType.H264, streamIndex: 0, TimeSpan.FromMilliseconds(80), isKeyPacket: true);

        // DeliverSnapshot exits priming mode (required before any packet reaches SendPacketAsync)
        // and opens the video keyframe gate. It takes 3 packets with alternating frame_num to
        // observe 1 finalized fragment — see the IdrSliceFrame0Again comment for why.
        subscriber.DeliverSnapshot(new[] { packet1 });
        subscriber.Deliver(packet2);
        subscriber.Deliver(packet3);

        byte[] initSegment, fragment;
        try
        {
            initSegment = await ReadNextAsync(socket);
            fragment = await ReadNextAsync(socket);
        }
        catch (OperationCanceledException)
        {
            throw new Exception("Timed out waiting for output. Logged messages:\n" + string.Join('\n', logger.Messages));
        }

        var initBoxes = Mp4BoxReader.ReadTopLevelBoxTypes(initSegment);
        initBoxes.Should().Contain("ftyp");
        initBoxes.Should().Contain("moov");

        var fragmentBoxes = Mp4BoxReader.ReadTopLevelBoxTypes(fragment);
        fragmentBoxes.Should().Contain("moof");
        fragmentBoxes.Should().Contain("mdat");
        fragmentBoxes.IndexOf("moof").Should().BeLessThan(fragmentBoxes.IndexOf("mdat"));
    }

    [Fact]
    public async Task Muxer_WritesCompositionOffsets_WhenPtsDiffersFromDts()
    {
        // B-frame content arrives in DECODE order with PTS ahead of DTS. Without a ctts the
        // browser treats composition time as decode time and shows frames out of order, so the
        // fragment must carry per-sample composition offsets (trun flag 0x800).
        using var subscriber = CreateSubscriber(Sps, Pps, out var socket, out var logger);

        // Constant PTS-DTS skew of 40 ms; the track's timescale is 90000, so the expected
        // offset on the wire is 0.040 * 90000 = 3600 ticks. Same 40 ms step between DTS values
        // means the sample duration must come out to 3600 as well.
        var packet1 = CreatePacket(IdrSlice, dtsMs: 0, ptsMs: 40);
        var packet2 = CreatePacket(IdrSliceFrame1, dtsMs: 40, ptsMs: 80);
        var packet3 = CreatePacket(IdrSliceFrame0Again, dtsMs: 80, ptsMs: 120);

        subscriber.DeliverSnapshot(new[] { packet1 });
        subscriber.Deliver(packet2);
        subscriber.Deliver(packet3);

        byte[] fragment;
        try
        {
            await ReadNextAsync(socket); // init segment
            fragment = await ReadNextAsync(socket);
        }
        catch (OperationCanceledException)
        {
            throw new Exception("Timed out waiting for output. Logged messages:\n" + string.Join('\n', logger.Messages));
        }

        var trun = Mp4BoxReader.ReadTrun(fragment);
        trun.Version.Should().Be(1, "signed composition offsets require trun version 1");
        (trun.Flags & 0x800).Should().NotBe(0, "sample_composition_time_offset must be present");

        trun.Entries.Should().NotBeEmpty();
        trun.Entries[0].CompositionOffset.Should().Be(3600);
        trun.Entries[0].Duration.Should().Be(3600);
    }

    private static PooledMediaPacket CreatePacket(byte[] nal, int dtsMs, int ptsMs)
    {
        var packet = PooledMediaPacket.Create(WrapAnnexB(nal), CodecType.H264, streamIndex: 0,
            TimeSpan.FromMilliseconds(ptsMs), isKeyPacket: true);
        packet.DecodeTimestamp = TimeSpan.FromMilliseconds(dtsMs);
        return packet;
    }

    [Fact]
    public async Task Muxer_WithoutInjectedParameterSets_NeverProducesAFragment()
    {
        // Baseline: FakeH264VideoTrack's ParameterSets is the ONLY source of SPS/PPS here —
        // the packet stream below never carries inband SPS/PPS NALs (this is the file-source /
        // non-inband scenario). With no sps/pps at all, MseMuxerSubscriber's constructor-time
        // injection (CreateSharpTrack) has nothing to feed the H264Track/H264Context, so the
        // slice header parse's `PicParameterSets[0]` lookup has no entry and throws — the
        // background worker catches it, logs, and stops, so the client never receives anything.
        // This is the control for Muxer_SendsValidInitSegmentThenFragment_ToAttachedBrowserClient,
        // which uses the same track/packets but WITH parameter sets and succeeds.
        using var subscriber = CreateSubscriber(sps: null, pps: null, out var socket, out _);

        var packet1 = PooledMediaPacket.Create(WrapAnnexB(IdrSlice), CodecType.H264, streamIndex: 0, TimeSpan.Zero, isKeyPacket: true);
        var packet2 = PooledMediaPacket.Create(WrapAnnexB(IdrSlice), CodecType.H264, streamIndex: 0, TimeSpan.FromMilliseconds(40), isKeyPacket: true);

        subscriber.DeliverSnapshot(new[] { packet1 });
        subscriber.Deliver(packet2);

        var act = async () =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            await socket.Sent.Reader.ReadAsync(cts.Token);
        };

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
