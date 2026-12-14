namespace NtStreamer.Rtmp.Transport;

public readonly record struct HandshakeResult(byte[]? Response, ReadOnlyMemory<byte> Remainder);

/// <summary>
/// Simple RTMP handshake: C0/C1 → S0/S1/S2 → C2. Digest не поддерживается.
/// </summary>
public sealed class RtmpHandshake
{
    private const int HandshakeSize = 1536;
    private const byte Version = 3;

    private byte[] _buffer = new byte[4096];
    private int _length;
    private bool _responseSent;
    private bool _complete;

    public bool IsComplete => _complete;

    public HandshakeResult Feed(ReadOnlySpan<byte> data)
    {
        Append(data);

        if (!_responseSent)
        {
            if (_length < 1 + HandshakeSize)
                return new HandshakeResult(null, ReadOnlyMemory<byte>.Empty);

            if (_buffer[0] != Version)
                throw new InvalidDataException($"Unsupported RTMP version {_buffer[0]}.");

            var response = BuildResponse(_buffer.AsSpan(1, HandshakeSize));
            Consume(1 + HandshakeSize);
            _responseSent = true;

            if (_length < HandshakeSize)
                return new HandshakeResult(response, ReadOnlyMemory<byte>.Empty);

            Consume(HandshakeSize);
            _complete = true;
            return new HandshakeResult(response, TakeRemainder());
        }

        if (_length < HandshakeSize)
            return new HandshakeResult(null, ReadOnlyMemory<byte>.Empty);

        Consume(HandshakeSize);
        _complete = true;
        return new HandshakeResult(null, TakeRemainder());
    }

    private static byte[] BuildResponse(ReadOnlySpan<byte> c1)
    {
        var response = new byte[1 + HandshakeSize + HandshakeSize];
        response[0] = Version;

        // S1: время (4), нули (4), случайные байты; S2: эхо C1.
        var random = response.AsSpan(1 + 8, HandshakeSize - 8);
        Random.Shared.NextBytes(random);
        c1.CopyTo(response.AsSpan(1 + HandshakeSize));

        return response;
    }

    private ReadOnlyMemory<byte> TakeRemainder()
    {
        if (_length == 0)
            return ReadOnlyMemory<byte>.Empty;

        var remainder = _buffer.AsSpan(0, _length).ToArray();
        _length = 0;
        return remainder;
    }

    private void Consume(int count)
    {
        if (count >= _length)
        {
            _length = 0;
            return;
        }

        Buffer.BlockCopy(_buffer, count, _buffer, 0, _length - count);
        _length -= count;
    }

    private void Append(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return;

        if (_length + data.Length > _buffer.Length)
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + data.Length));

        data.CopyTo(_buffer.AsSpan(_length));
        _length += data.Length;
    }
}
