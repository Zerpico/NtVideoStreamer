using FluentAssertions;
using Microsoft.Extensions.Options;
using Mse.Tests.TestDoubles;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Buffers;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Delivery.Common.Buffers;
using NtStreamer.Delivery.Mse;

namespace Mse.Tests;

public class MseMuxerSubscriberTests
{
    [Fact]
    public async Task FullSocketQueueStopsClientAndReleasesQueuedLeases()
    {
        using var socket = new FakeWebSocket { BlockSends = true };
        var client = new MseWebSocketClient(socket, "slow", maxQueueBytes: 2);
        var token = client.StopToken;
        var first = MediaBufferLease.FromBytes(new byte[2]);
        var second = MediaBufferLease.FromBytes(new byte[2]);
        var third = MediaBufferLease.FromBytes(new byte[2]);
        try
        {
            client.Enqueue(first);
            await socket.SendStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            client.Enqueue(second);
            client.Enqueue(third);
            Assert.True(token.IsCancellationRequested);
            Assert.Equal(1, client.DroppedPackets);
        }
        finally
        {
            await client.StopAsync(TimeSpan.FromSeconds(5));
        }

        first.TryAddRef().Should().BeFalse();
        second.TryAddRef().Should().BeFalse();
        third.TryAddRef().Should().BeFalse();
    }

    [Fact]
    public async Task SubscriberReservesSharedBudgetAndReleasesItOnDispose()
    {
        var track = new FakeH264VideoTrack(Sps, Pps) { Index = 0, TrackId = "v0" };
        var channel = new FakeMediaChannel("budget-channel", track);
        var factory = new Fmp4MuxerFactory(Options.Create(new MuxerConfig { Fmp4FragmentMs = 0 }));
        var budget = new SegmentMemoryBudget(1024 * 1024);
        var subscriber = new MseMuxerSubscriber(
            channel, factory, new[] { track.Index }, logger: null, budget: budget);
        using var socket = new FakeWebSocket();
        var client = new MseWebSocketClient(socket, "127.0.0.1:1");
        subscriber.AddClient(client);

        using var reader = new TestPacketReader();
        reader.Add(CreatePacket(IdrSlice, 0, 0));
        reader.Add(CreatePacket(IdrSliceFrame1, 40, 40));
        reader.Add(CreatePacket(IdrSliceFrame0Again, 80, 80));
        subscriber.StartReading(reader);

        await ReadNextAsync(socket);
        await ReadNextAsync(socket);
        budget.ReservedBytes.Should().BeGreaterThan(0);

        subscriber.Dispose();
        await client.StopAsync(TimeSpan.FromSeconds(5));

        budget.ReservedBytes.Should().Be(0);
        subscriber.Dispose();
    }

    [Fact]
    public async Task LateClientReceivesCachedInitBeforeNextFragment()
    {
        using var subscriber = CreateSubscriber(out var firstSocket);
        using var reader = new TestPacketReader();
        reader.Add(CreatePacket(IdrSlice, 0, 0));
        reader.Add(CreatePacket(IdrSliceFrame1, 40, 40));
        reader.Add(CreatePacket(IdrSliceFrame0Again, 80, 80));
        subscriber.StartReading(reader);
        var init = await ReadNextAsync(firstSocket);
        await ReadNextAsync(firstSocket);

        using var lateSocket = new FakeWebSocket();
        var lateClient = new MseWebSocketClient(lateSocket, "127.0.0.1:2");
        try
        {
            Assert.True(subscriber.AddClient(lateClient));
            Assert.Equal(init, await ReadNextAsync(lateSocket));
            reader.Add(CreatePacket(IdrSliceFrame1, 120, 120));
            var fragment = await ReadNextAsync(lateSocket);
            Mp4BoxReader.ReadTopLevelBoxTypes(fragment).Should().Contain("moof");
            Mp4BoxReader.ReadTopLevelBoxTypes(fragment).Should().NotContain("moov");
        }
        finally
        {
            subscriber.RemoveClient(lateClient);
            await lateClient.StopAsync(TimeSpan.FromSeconds(5));
        }
    }

    // profile_idc=66 (baseline), level_idc=10, sps_id=0, 128x96, frame_mbs_only_flag=1, no VUI.
    private static readonly byte[] Sps = { 0x67, 0x42, 0x00, 0x0A, 0xF8, 0x41, 0xA2 };

    // pps_id=0, sps_id=0, entropy_coding_mode_flag=0 (CAVLC), no extras.
    private static readonly byte[] Pps = { 0x68, 0xCE, 0x38, 0x80 };

    // IDR slice_header: first_mb_in_slice=0, slice_type=7 (I), pps_id=0, frame_num=0,
    // idr_pic_id=0, pic_order_cnt_lsb=0, dec_ref_pic_marking=00, slice_qp_delta=0.
    private static readonly byte[] IdrSlice = { 0x65, 0x88, 0x84, 0x08 };

    // Тот же slice_header, что в IdrSlice, но frame_num=1 (изменён только бит, byte2 0x84->0x8C).
    // MSE writer может выдать фрагмент лишь после появления complete access unit, поэтому
    // между соседними VCL NAL меняется поле slice header (например frame_num). Две
    // байт-идентичные IDR-слайса не дают flush, поэтому frame_num должен расти.
    private static readonly byte[] IdrSliceFrame1 = { 0x65, 0x88, 0x8C, 0x08 };

    // Тот же slice_header, что в IdrSlice, но frame_num снова 0. H264Track эмитит
    // буферизованный NAL прошлого AU только на текущем NAL, пересекающем границу, а
    // FragmentedMp4Builder закрывает фрагмент лишь когда SampleSizes.Count > 0 на входе -
    // то есть на втором вызове ProcessRawSample для трека. Итого нужно 3 доставленных
    // пакета, чтобы получить 1 финальный фрагмент (байты packet1): packet2 пересекает
    // границу AU и делает packet1 сэмплом, packet3 - packet2.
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
        // Нулевая длина фрагмента: каждый сэмпл сразу закрывает фрагмент - тесту не нужно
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

        // Нужно 3 пакета с чередующимся frame_num, чтобы получить 1 финальный фрагмент -
        // см. комментарий у IdrSliceFrame0Again.
        using var reader = new TestPacketReader();
        reader.Add(packet1);
        reader.Add(packet2);
        reader.Add(packet3);
        subscriber.StartReading(reader);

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
        // B-frame контент приходит в DECODE-порядке, PTS впереди DTS. Без ctts браузер
        // считает composition time = decode time и показывает кадры не по порядку, поэтому
        // фрагмент должен нести per-sample composition offsets (trun flag 0x800).
        using var subscriber = CreateSubscriber(Sps, Pps, out var socket, out var logger);

        // Постоянный сдвиг PTS-DTS = 40 мс; timescale трека 90000, значит ожидаемый
        // offset на проводе 0.040 * 90000 = 3600 тиков. Шаг 40 мс между DTS даёт такую
        // же длительность сэмпла.
        var packet1 = CreatePacket(IdrSlice, dtsMs: 0, ptsMs: 40);
        var packet2 = CreatePacket(IdrSliceFrame1, dtsMs: 40, ptsMs: 80);
        var packet3 = CreatePacket(IdrSliceFrame0Again, dtsMs: 80, ptsMs: 120);

        using var reader = new TestPacketReader();
        reader.Add(packet1);
        reader.Add(packet2);
        reader.Add(packet3);
        subscriber.StartReading(reader);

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
        trun.Version.Should().Be(0, "positive composition offsets fit the unsigned version-0 field");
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
        // ParameterSets у FakeH264VideoTrack - единственный источник SPS/PPS: поток ниже
        // не несёт inband SPS/PPS (файловый источник). Без них slice header parser не
        // находит PicParameterSets[0] и бросает - воркер ловит и останавливается, клиент
        // не получает ничего. Контроль к Muxer_SendsValidInitSegmentThenFragment....
        using var subscriber = CreateSubscriber(sps: null, pps: null, out var socket, out _);

        var packet1 = PooledMediaPacket.Create(WrapAnnexB(IdrSlice), CodecType.H264, streamIndex: 0, TimeSpan.Zero, isKeyPacket: true);
        var packet2 = PooledMediaPacket.Create(WrapAnnexB(IdrSlice), CodecType.H264, streamIndex: 0, TimeSpan.FromMilliseconds(40), isKeyPacket: true);

        using var reader = new TestPacketReader();
        reader.Add(packet1);
        reader.Add(packet2);
        subscriber.StartReading(reader);

        var act = async () =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
            await socket.Sent.Reader.ReadAsync(cts.Token);
        };

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
