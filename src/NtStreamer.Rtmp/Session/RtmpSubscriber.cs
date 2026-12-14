using Microsoft.Extensions.Logging;
using NtStreamer.Application;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;
using NtStreamer.Rtmp.Media;

namespace NtStreamer.Rtmp.Session;

public delegate bool RtmpMessageSendDelegate(byte messageType, uint chunkStreamId, uint timestamp,
    ReadOnlySpan<byte> payload);

/// <summary>
/// Подписчик RTMP-сессии: пакеты канала превращаются в сообщения и уходят через
/// делегат сессии. Один экземпляр на зрителя.
/// </summary>
public sealed class RtmpSubscriber : MediaSubscriberBase
{
    private readonly RtmpMessageSendDelegate _send;
    private readonly RtmpMediaPayloadWriter _writer;
    private readonly RtmpPayloadEmit _emit;
    private int _packetErrors;

    public RtmpSubscriber(IMediaChannel channel, string subscriberId, IReadOnlyList<int> trackIndices,
        RtmpMessageSendDelegate send, string connectionId, ILogger? logger = null)
        : base(channel, subscriberId, trackIndices, logger, connectionId)
    {
        _send = send ?? throw new ArgumentNullException(nameof(send));

        MediaTrack? video = null;
        MediaTrack? audio = null;
        foreach (var index in trackIndices)
        {
            var track = channel.GetTrackByIndex(index);
            if (track is null)
                continue;

            if (video is null && track.MediaType == MediaType.Video)
                video = track;
            else if (audio is null && track.MediaType == MediaType.Audio)
                audio = track;
        }

        _writer = new RtmpMediaPayloadWriter(video, audio);
        _emit = Emit;
    }

    protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
    {
        try
        {
            _writer.Write(packet, _emit);
        }
        catch (IOException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Один битый пакет не должен ни рвать подписку, ни спамить лог на каждом кадре.
            var errors = Interlocked.Increment(ref _packetErrors);
            if (errors <= 3 || errors % 100 == 0)
            {
                Logger.LogWarning(ex, "RTMP subscriber '{Id}' dropped a packet of type {Codec} (error #{Count})",
                    SubscriberId, packet.CodecType, errors);
            }
        }

        return ValueTask.CompletedTask;
    }

    private void Emit(byte messageType, uint chunkStreamId, uint timestamp, ReadOnlySpan<byte> payload)
    {
        if (!_send(messageType, chunkStreamId, timestamp, payload))
            throw new IOException("RTMP send failed (socket closed?)");
    }
}
