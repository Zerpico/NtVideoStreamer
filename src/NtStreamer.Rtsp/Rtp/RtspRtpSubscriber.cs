using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Media;

namespace NtStreamer.Rtsp.Rtp;

/// <summary>
/// Подписчик одного RTSP-клиента: упаковывает <see cref="PooledMediaPacket"/> в RTP
/// и отправляет через RTSP interleaved TCP (RFC 2326 §10.12).
///
/// Что делает:
///   * Слушает один или несколько треков канала (видео H.264 точно поддерживается,
///     остальные пока передаются «как есть» в одном RTP-пакете на access-unit —
///     заглушка для будущего AAC).
///   * Перед первым видео-keyframe вставляет SPS/PPS из <see cref="H264Track"/> —
///     это safety-net, если они не были inband.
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
    /// Состояние RTP-потока на ОДИН трек подписчика.
    /// </summary>
    public sealed class TrackBinding
    {
        public required int TrackIndex { get; init; }
        public required byte RtpChannel { get; init; }
        public required byte RtcpChannel { get; init; }
        public required byte PayloadType { get; init; }
        public required RtpStreamState State { get; init; }
        public H264RtpPacketizer? H264Packetizer { get; init; }

        // Для H.264: помним, что мы УЖЕ отправили SPS/PPS перед первым keyframe,
        // чтобы не дублировать на каждом keyframe (если они уже inband — тоже ок).
        public bool ParameterSetsSent;
    }

    private readonly Dictionary<int, TrackBinding> _bindings;
    private readonly SendInterleavedDelegate _send;

    public RtspRtpSubscriber(
        MediaChannel channel,
        string subscriberId,
        IReadOnlyList<TrackBinding> bindings,
        SendInterleavedDelegate sendDelegate,
        int queueCapacity = 512,
        ILogger? logger = null)
        : base(
            channel,
            subscriberId,
            trackIndices: ExtractIndices(bindings),
            queueCapacity: queueCapacity,
            logger: logger ?? NullLogger.Instance)
    {
        _send = sendDelegate ?? throw new ArgumentNullException(nameof(sendDelegate));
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

        var track = Channel.GetTrackByIndex(binding.TrackIndex);
        if (track == null) return ValueTask.CompletedTask;

        uint rtpTs = binding.State.ToRtpTimestamp(packet.Timestamp);

        switch (track.CodecType)
        {
            case CodecType.H264:
                SendH264(packet, binding, (H264Track)track, rtpTs);
                break;

            default:
                // Универсальная заглушка: один RTP-пакет на access-unit, без фрагментации.
                // Подходит для маленьких AAC-фреймов (но не RFC-корректно). Будущая работа.
                SendGeneric(packet, binding, rtpTs);
                break;
        }

        return ValueTask.CompletedTask;
    }

    // ───────────────── H.264 ─────────────────

    private void SendH264(PooledMediaPacket packet, TrackBinding binding, H264Track track, uint rtpTs)
    {
        var packetizer = binding.H264Packetizer
            ?? throw new InvalidOperationException("H264Packetizer must be provided for H.264 track");

        // Перед первым keyframe в стрим клиенту — добавим SPS/PPS из трека.
        // Дальше предполагаем, что либо они идут inband, либо клиент уже знает их из SDP.
        var nalus = H264NaluReader.ExtractNalus(packet.Memory.Slice(0, packet.DataLength));

        if (!binding.ParameterSetsSent && packet.IsKeyPacket)
        {
            // Если в access-unit'е НЕ нашлось своих SPS/PPS — добавим их в начало.
            bool hasSps = false, hasPps = false;
            foreach (var n in nalus)
            {
                if (n.IsEmpty) continue;
                int t = n.Span[0] & 0x1F;
                if (t == 7) hasSps = true;
                else if (t == 8) hasPps = true;
            }

            var injected = new List<ReadOnlyMemory<byte>>(nalus.Count + 2);
            if (!hasSps && track.Sps != null) injected.Add(track.Sps);
            if (!hasPps && track.Pps != null) injected.Add(track.Pps);
            injected.AddRange(nalus);
            nalus = injected;

            binding.ParameterSetsSent = true;
        }

        if (nalus.Count == 0) return;

        packetizer.Packetize(nalus, binding.State, rtpTs, rtpPacket =>
        {
            EmitInterleaved(binding.RtpChannel, rtpPacket);
            binding.State.OnPacketSent(rtpPacket.Length);
        });
    }

    // ───────────────── Generic / AAC заглушка ─────────────────

    private void SendGeneric(PooledMediaPacket packet, TrackBinding binding, uint rtpTs)
    {
        var data = packet.Data;
        int size = RtpHeader.HeaderSize + data.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            RtpHeader.Write(
                buffer.AsSpan(0, RtpHeader.HeaderSize),
                binding.PayloadType,
                marker: true,
                sequenceNumber: binding.State.NextSequence(),
                timestamp: rtpTs,
                ssrc: binding.State.Ssrc);
            data.CopyTo(buffer.AsSpan(RtpHeader.HeaderSize));

            EmitInterleaved(binding.RtpChannel, buffer.AsSpan(0, size));
            binding.State.OnPacketSent(size);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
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
