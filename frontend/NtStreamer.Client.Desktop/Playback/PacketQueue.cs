using System;
using System.Collections.Concurrent;
using System.Threading;

namespace NtStreamer.Client.Desktop.Playback;

/// <summary>
/// Thread-safe compressed-packet queue. For video it drops whole GOPs, never individual
/// inter-frames: the queue always tries to leave a keyframe at the head after a drop.
/// </summary>
internal sealed class PacketQueue : IDisposable
{
    private readonly object _gate = new();
    private readonly ConcurrentQueue<CompressedPacket> _queue = new();
    private readonly int _capacity;
    private readonly bool _dropWholeGops;

    private int _count;
    private long _droppedPackets;
    private bool _completed;
    private bool _disposed;

    public PacketQueue(int capacity, bool dropWholeGops)
    {
        _capacity = Math.Max(1, capacity);
        _dropWholeGops = dropWholeGops;
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    public long DroppedPackets => Interlocked.Read(ref _droppedPackets);

    public bool IsCompleted
    {
        get
        {
            lock (_gate)
            {
                return _completed;
            }
        }
    }

    public bool TryEnqueue(CompressedPacket packet)
    {
        lock (_gate)
        {
            if (_disposed || _completed)
            {
                packet.Dispose();
                return false;
            }

            while (_count >= _capacity)
            {
                if (_dropWholeGops)
                {
                    DropOneGopLocked();
                }
                else
                {
                    DropOneLocked();
                }

                if (_count == 0)
                {
                    break;
                }
            }

            _queue.Enqueue(packet);
            _count++;
            Monitor.PulseAll(_gate);
            return true;
        }
    }

    public bool TryDequeue(out CompressedPacket? packet, int timeoutMs, CancellationToken ct)
    {
        packet = null;

        lock (_gate)
        {
            while (_queue.IsEmpty && !_completed && !ct.IsCancellationRequested)
            {
                if (!Monitor.Wait(_gate, timeoutMs))
                {
                    return false;
                }
            }

            if (_queue.TryDequeue(out packet))
            {
                _count--;
                return true;
            }

            return false;
        }
    }

    public void CompleteAdding()
    {
        lock (_gate)
        {
            _completed = true;
            Monitor.PulseAll(_gate);
        }
    }

    public void Drain()
    {
        lock (_gate)
        {
            while (_queue.TryDequeue(out CompressedPacket? packet))
            {
                packet.Dispose();
            }

            _count = 0;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _completed = true;

            while (_queue.TryDequeue(out CompressedPacket? packet))
            {
                packet.Dispose();
            }

            _count = 0;
            Monitor.PulseAll(_gate);
        }
    }

    private void DropOneGopLocked()
    {
        while (_queue.TryPeek(out CompressedPacket? head) && !head.IsKeyFrame)
        {
            DropOneLocked();
        }

        if (_queue.TryPeek(out CompressedPacket? key) && key.IsKeyFrame)
        {
            DropOneLocked();

            while (_queue.TryPeek(out CompressedPacket? next) && !next.IsKeyFrame)
            {
                DropOneLocked();
            }
        }
    }

    private void DropOneLocked()
    {
        if (_queue.TryDequeue(out CompressedPacket? dropped))
        {
            dropped.Dispose();
            _count--;
            Interlocked.Increment(ref _droppedPackets);
        }
    }
}
