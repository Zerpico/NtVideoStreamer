using System.Buffers.Binary;
using NtStreamer.Rtmp.Protocol;

namespace NtStreamer.Rtmp.Transport;

/// <summary>
/// Инкрементальный разбор RTMP-чанков: принимает произвольные куски TCP-потока,
/// собирает сообщения по csid. SetChunkSize и Abort применяет сам.
/// </summary>
public sealed class RtmpChunkReader
{
    private const uint DefaultChunkSize = 128;
    private const uint MaxChunkSize = 8 * 1024 * 1024;
    private const uint MinChunkSize = 64;
    private const uint ExtendedTimestampMarker = 0xFFFFFF;

    private readonly uint _maxMessageSize;
    private readonly Dictionary<uint, ChunkState> _states = new();

    private byte[] _buffer = new byte[8192];
    private int _length;
    private uint _chunkSize = DefaultChunkSize;

    public RtmpChunkReader(uint maxMessageSize = 1_048_576)
    {
        _maxMessageSize = maxMessageSize;
    }

    public uint ChunkSize => _chunkSize;

    public void Feed(ReadOnlySpan<byte> data, Action<RtmpMessage> onCompleted)
    {
        Append(data);

        var offset = 0;
        while (TryProcess(ref offset, onCompleted))
        {
        }

        if (offset > 0)
        {
            Buffer.BlockCopy(_buffer, offset, _buffer, 0, _length - offset);
            _length -= offset;
        }
    }

    private bool TryProcess(ref int offset, Action<RtmpMessage> onCompleted)
    {
        var pos = offset;
        if (pos >= _length)
            return false;

        var basic = _buffer[pos++];
        var fmt = (byte)(basic >> 6);
        var csid = (uint)(basic & 0x3F);

        if (csid == 0)
        {
            if (pos + 1 > _length)
                return false;
            csid = 64 + (uint)_buffer[pos++];
        }
        else if (csid == 1)
        {
            if (pos + 2 > _length)
                return false;
            csid = 64 + (uint)_buffer[pos] + 256u * _buffer[pos + 1];
            pos += 2;
        }

        var state = GetState(csid);
        var timestamp = state.Timestamp;
        var delta = state.TimestampDelta;
        var extended = state.TimestampWasExtended;
        var length = state.Length;
        var type = state.Type;
        var streamId = state.StreamId;

        switch (fmt)
        {
            case 0:
            {
                if (pos + 11 > _length)
                    return false;
                timestamp = ReadUInt24(pos);
                length = (int)ReadUInt24(pos + 3);
                type = _buffer[pos + 6];
                streamId = BinaryPrimitives.ReadUInt32LittleEndian(_buffer.AsSpan(pos + 7, 4));
                delta = 0;
                extended = timestamp == ExtendedTimestampMarker;
                pos += 11;
                break;
            }
            case 1:
            {
                if (pos + 7 > _length)
                    return false;
                delta = ReadUInt24(pos);
                length = (int)ReadUInt24(pos + 3);
                type = _buffer[pos + 6];
                extended = delta == ExtendedTimestampMarker;
                pos += 7;
                break;
            }
            case 2:
            {
                if (pos + 3 > _length)
                    return false;
                delta = ReadUInt24(pos);
                extended = delta == ExtendedTimestampMarker;
                pos += 3;
                break;
            }
            default:
                break;
        }

        if (fmt <= 2 && extended)
        {
            if (pos + 4 > _length)
                return false;
            var extendedValue = BinaryPrimitives.ReadUInt32BigEndian(_buffer.AsSpan(pos, 4));
            pos += 4;
            if (fmt == 0)
                timestamp = extendedValue;
            else
                delta = extendedValue;
        }
        else if (fmt == 3 && extended)
        {
            if (pos + 4 > _length)
                return false;
            pos += 4;
        }

        if (fmt == 1 || fmt == 2)
            timestamp = state.Timestamp + delta;

        if (fmt == 0 || fmt == 1)
        {
            if (length < 0 || (uint)length > _maxMessageSize)
                throw new InvalidDataException($"RTMP message length {length} exceeds the limit {_maxMessageSize}.");
            if (fmt == 0 && state.Filled > 0)
            {
                state.Payload = [];
                state.Filled = 0;
            }
            state.Length = length;
            state.Type = type;
            state.StreamId = streamId;
        }

        if (state.Filled == 0)
        {
            state.Payload = new byte[state.Length];
        }
        else if (state.Filled > state.Length)
        {
            throw new InvalidDataException("RTMP chunk stream is out of sync.");
        }

        var remaining = state.Length - state.Filled;
        var payloadSize = (int)Math.Min(_chunkSize, (uint)remaining);
        if (_length - pos < payloadSize)
            return false;

        state.Timestamp = timestamp;
        state.TimestampDelta = delta;
        state.TimestampWasExtended = extended;

        if (payloadSize > 0)
        {
            Buffer.BlockCopy(_buffer, pos, state.Payload, state.Filled, payloadSize);
            state.Filled += payloadSize;
            pos += payloadSize;
        }

        offset = pos;

        if (state.Filled == state.Length)
        {
            var message = new RtmpMessage(csid, state.Timestamp, state.Type, state.StreamId, state.Payload);
            state.Payload = [];
            state.Filled = 0;
            // Length/Type/StreamId не сбрасываем: fmt2/fmt3 переиспользуют предыдущий заголовок.

            ApplyControlMessage(message);
            onCompleted(message);
        }

        return true;
    }

    private void ApplyControlMessage(RtmpMessage message)
    {
        switch (message.Type)
        {
            case RtmpMessageType.SetChunkSize when message.Payload.Length >= 4:
            {
                var chunkSize = BinaryPrimitives.ReadUInt32BigEndian(message.Payload);
                if (chunkSize is < MinChunkSize or > MaxChunkSize)
                    throw new InvalidDataException($"Invalid RTMP chunk size {chunkSize}.");
                _chunkSize = chunkSize;
                break;
            }
            case RtmpMessageType.Abort when message.Payload.Length >= 4:
            {
                var aborted = BinaryPrimitives.ReadUInt32BigEndian(message.Payload);
                if (_states.TryGetValue(aborted, out var state))
                {
                    state.Payload = [];
                    state.Filled = 0;
                    state.Length = 0;
                }
                break;
            }
        }
    }

    private ChunkState GetState(uint csid)
    {
        if (!_states.TryGetValue(csid, out var state))
        {
            state = new ChunkState();
            _states[csid] = state;
        }
        return state;
    }

    private uint ReadUInt24(int offset) =>
        (uint)((_buffer[offset] << 16) | (_buffer[offset + 1] << 8) | _buffer[offset + 2]);

    private void Append(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return;

        if (_length + data.Length > _buffer.Length)
        {
            var size = Math.Max(_buffer.Length * 2, _length + data.Length);
            Array.Resize(ref _buffer, size);
        }

        data.CopyTo(_buffer.AsSpan(_length));
        _length += data.Length;
    }

    private sealed class ChunkState
    {
        public uint Timestamp;
        public uint TimestampDelta;
        public bool TimestampWasExtended;
        public int Length;
        public byte Type;
        public uint StreamId;
        public byte[] Payload = [];
        public int Filled;
    }
}
