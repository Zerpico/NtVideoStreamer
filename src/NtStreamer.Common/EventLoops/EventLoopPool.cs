using System;
using System.Collections.Generic;
using System.Threading;

namespace NtStreamer.Common.EventLoops;

public class EventLoopPool : IDisposable
{
    private readonly List<EventLoop> _loops = new();
    private int _index;
    private int _threadSize;
    private long _startTime;
    private readonly object _lockObject = new();

    private static readonly Lazy<EventLoopPool> _instance = new(() => new EventLoopPool());
    public static EventLoopPool Instance => _instance.Value;

    private EventLoopPool()
    {
    }

    public void Init(int size = 0, int priority = 0, bool affinity = false)
    {
        lock (_lockObject)
        {
            if (_loops.Count > 0)
                return;

            var cpuCount = Environment.ProcessorCount;
            _threadSize = size > 0 ? size : cpuCount;

            for (int i = 0; i < _threadSize; i++)
            {
                var loop = new EventLoop();
                loop.EpollId = i;

                // Start the event loop
                loop.Start();

                _loops.Add(loop);
            }

            _startTime = TimeClock.Now();
        }
    }

    public void ForEachLoop(Action<EventLoop> callback, int count = 0)
    {
        var loopsToProcess = count > 0 ? Math.Min(count, _loops.Count) : _loops.Count;

        for (int i = 0; i < loopsToProcess; i++)
        {
            callback(_loops[i]);
        }
    }

    public EventLoop GetLoopByCircle()
    {
        if (_loops.Count == 0)
            throw new InvalidOperationException("EventLoopPool not initialized");

        int index = Interlocked.Increment(ref _index) & int.MaxValue;
        return _loops[index % _loops.Count];
    }

    public EventLoop GetLoopByHash(object key)
    {
        if (_loops.Count == 0)
            throw new InvalidOperationException("EventLoopPool not initialized");

        int hash = key?.GetHashCode() ?? 0;
        return _loops[Math.Abs(hash) % _loops.Count];
    }

    public int ThreadSize => _threadSize;

    public long StartTime
    {
        get
        {
            if (_startTime == 0)
            {
                _startTime = TimeClock.Now();
            }
            return _startTime;
        }
    }

    public void Dispose()
    {
        foreach (var loop in _loops)
        {
            loop.Dispose();
        }
        _loops.Clear();
    }
}