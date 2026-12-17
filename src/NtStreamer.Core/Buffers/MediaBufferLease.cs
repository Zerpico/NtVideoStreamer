namespace NtStreamer.Core.Buffers;

/// <summary>
/// Reference-counted lease over a media buffer. The initial reference belongs to the
/// creator; consumers take their own reference with <see cref="TryAddRef"/> and release
/// it with <see cref="Release"/>. The owner is disposed and the optional callback runs
/// once, when the last reference is released.
/// </summary>
public sealed class MediaBufferLease : IDisposable
{
    private IDisposable? _owner;
    private ReadOnlyMemory<byte> _data;
    private readonly Action? _onReleased;
    private int _refCount = 1;
    private int _released;

    private MediaBufferLease(ReadOnlyMemory<byte> data, IDisposable? owner, Action? onReleased)
    {
        _data = data;
        _owner = owner;
        _onReleased = onReleased;
    }

    public static MediaBufferLease Create(
        ReadOnlyMemory<byte> data,
        IDisposable? owner = null,
        Action? onReleased = null) => new(data, owner, onReleased);

    public static MediaBufferLease FromBytes(byte[] data, Action? onReleased = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new MediaBufferLease(data, owner: null, onReleased);
    }

    public ReadOnlyMemory<byte> Data
    {
        get
        {
            if (Volatile.Read(ref _released) != 0)
                throw new ObjectDisposedException(nameof(MediaBufferLease));
            return _data;
        }
    }

    public bool TryAddRef()
    {
        while (true)
        {
            var current = Volatile.Read(ref _refCount);
            if (current <= 0)
                return false;
            if (Interlocked.CompareExchange(ref _refCount, current + 1, current) == current)
                return true;
        }
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _refCount) != 0)
            return;

        Interlocked.Exchange(ref _released, 1);
        _data = default;
        Interlocked.Exchange(ref _owner, null)?.Dispose();
        _onReleased?.Invoke();
    }

    public void Dispose() => Release();
}
