using System.Buffers;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Application;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Telemetry.Connection;

using NtStreamer.Rtp;

namespace NtStreamer.Rtsp.Session;

/// <summary>
/// Подписчик одного RTSP-клиента: упаковывает <see cref="PooledMediaPacket"/> в RTP
/// и отправляет через RTSP interleaved TCP (RFC 2326 §10.12).
///
/// Что делает:
///   * Для каждого трека вызывает его <see cref="RtpPacketizer"/> (создан в SETUP
///     фабрикой <see cref="RtpPacketizer.Create"/> по кодеку трека) — сам подписчик
///     НЕ знает деталей упаковки H.264/H.265/AAC.
///   * Готовые RTP-пакеты оборачивает в interleaved-фрейм и пишет в TCP.
///   * Считает SR-статистику (RtpStreamState), но RTCP пока не шлёт.
///
/// Interleaved framing:
///   <c>0x24 [channel:1] [length:2 BE] [RTP packet]</c>
/// Каналу на трек назначаются 2 номера: <c>rtpChannel</c> (RTP) и <c>rtcpChannel</c> (RTCP).
///
/// Поточность:
///   * <see cref="MediaSubscriberBase"/> гарантирует, что <see cref="SendPacketAsync"/>
///     вызывается единственным воркером.
///   * Делегат отправки в TCP-сокет должен быть thread-safe — мы пишем только из воркера,
///     но защиту lockом снаружи может обеспечивать сам адаптер.
/// </summary>
public sealed class RtspRtpSubscriber : MediaSubscriberBase
{
    /// <summary>Отправка готового interleaved-фрейма ($... + RTP) клиенту.</summary>
    /// <remarks>Должна быть синхронной по семантике — байты можно ОБРАБОТАТЬ только во время вызова.</remarks>
    public delegate bool SendInterleavedDelegate(ReadOnlySpan<byte> frame);

    /// <summary>
    /// Привязка одного трека подписчика: RTP-каналы, состояние потока и пакетизатор.
    /// </summary>
    public sealed class TrackBinding
    {
        public required int TrackIndex { get; init; }
        public required byte RtpChannel { get; init; }
        public required byte RtcpChannel { get; init; }
        public required RtpStreamState State { get; init; }
        public required RtpPacketizer Packetizer { get; init; }
    }

    private readonly Dictionary<int, TrackBinding> _bindings;
    private readonly SendInterleavedDelegate _send;
    private readonly ConnectionMetrics? _connectionMetrics;

    // ── RTCP Sender Report (A/V-синхронизация) ────────────────────────────────
    private const double SrIntervalSeconds = 5.0;
    // UTC, соответствующее PTS=0 продьюсера. Ставится по первому пакету ЛЮБОГО трека и
    // общий для всех треков — поэтому SR разных треков ложатся на одни стенные часы.
    private bool _epochSet;
    private DateTime _mediaEpochUtc;
    private readonly Dictionary<int, long> _lastSrTicks = new();

    public RtspRtpSubscriber(
        IMediaChannel channel,
        string subscriberId,
        IReadOnlyList<TrackBinding> bindings,
        SendInterleavedDelegate sendDelegate,
        string connectionId,
        ConnectionMetrics? connectionMetrics = null,
        int queueCapacity = 512,
        ILogger? logger = null)
        : base(
            channel,
            subscriberId,
            trackIndices: ExtractIndices(bindings),
            queueCapacity: queueCapacity,
            logger: logger ?? NullLogger.Instance,
            connectionId: connectionId)
    {
        _send = sendDelegate ?? throw new ArgumentNullException(nameof(sendDelegate));
        _connectionMetrics = connectionMetrics;
        _bindings = new Dictionary<int, TrackBinding>(bindings.Count);
        foreach (var b in bindings) _bindings[b.TrackIndex] = b;
    }

    private static IEnumerable<int> ExtractIndices(IReadOnlyList<TrackBinding> bindings)
    {
        if (bindings == null || bindings.Count == 0)
            throw new ArgumentException("At least one binding required", nameof(bindings));
        var arr = new int[bindings.Count];
        for (int i = 0; i < bindings.Count; i++) arr[i] = bindings[i].TrackIndex;
        return arr;
    }

    /// <inheritdoc/>
    protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        if (!_bindings.TryGetValue(packet.StreamIndex, out var binding))
            return ValueTask.CompletedTask;

        binding.Packetizer.Packetize(
            packet.Memory.Slice(0, packet.DataLength),
            packet.IsKeyPacket,
            packet.Timestamp,
            binding.State,
            rtpPacket =>
            {
                EmitInterleaved(binding.RtpChannel, rtpPacket);
                binding.State.OnPacketSent(rtpPacket.Length);
                _connectionMetrics?.RecordSend(rtpPacket.Length + 4); // +4 for interleaved header
            });

        // Записываем медиа-метрики (размер исходных медиа данных)
        _connectionMetrics?.RecordMediaSend(packet.DataLength);

        // Периодически шлём RTCP SR с парой NTP↔RTP — для синхронизации видео/аудио на клиенте.
        MaybeSendSenderReport(binding, packet.Timestamp);

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Отправить RTCP Sender Report для трека, если истёк интервал. SR несёт пару
    /// «NTP-время ↔ RTP-timestamp»: NTP вычисляется из общего media-эпохи (<see cref="_mediaEpochUtc"/>)
    /// и PTS пакета, поэтому видео и аудио ложатся на одни стенные часы → A/V-синхронизация.
    /// </summary>
    private void MaybeSendSenderReport(TrackBinding binding, TimeSpan pts)
    {
        if (!_epochSet)
        {
            // PTS=0 продьюсера соответствует «сейчас минус текущий PTS».
            _mediaEpochUtc = DateTime.UtcNow - pts;
            _epochSet = true;
        }

        long now = Stopwatch.GetTimestamp();
        if (_lastSrTicks.TryGetValue(binding.TrackIndex, out long last) &&
            Stopwatch.GetElapsedTime(last).TotalSeconds < SrIntervalSeconds)
        {
            return; // ещё рано
        }
        _lastSrTicks[binding.TrackIndex] = now;

        var state = binding.State;
        ulong ntp = Rtcp.ToNtpTimestamp(_mediaEpochUtc + pts);
        uint rtpTs = state.ToRtpTimestamp(pts);

        Span<byte> sr = stackalloc byte[Rtcp.SenderReportSize];
        Rtcp.WriteSenderReport(sr, state.Ssrc, ntp, rtpTs,
            (uint)state.PacketsSent, (uint)state.BytesSent);

        EmitInterleaved(binding.RtcpChannel, sr);
    }

    // ───────────────── Interleaved framing ─────────────────

    private void EmitInterleaved(byte channel, ReadOnlySpan<byte> rtpPacket)
    {
        int total = 4 + rtpPacket.Length;
        var frame = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            frame[0] = 0x24; // '$'
            frame[1] = channel;
            frame[2] = (byte)((rtpPacket.Length >> 8) & 0xFF);
            frame[3] = (byte)(rtpPacket.Length & 0xFF);
            rtpPacket.CopyTo(frame.AsSpan(4));

            if (!_send(frame.AsSpan(0, total)))
            {
                // Сокет умер — выбрасываем, чтобы worker base снял подписку.
                throw new System.IO.IOException("Interleaved send failed (socket closed?)");
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(frame);
        }
    }
}


