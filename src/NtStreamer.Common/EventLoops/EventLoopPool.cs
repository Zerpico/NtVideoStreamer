using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Threading;

namespace NtStreamer.Common.EventLoops;

public class EventLoopPool : IDisposable
{
    private readonly List<EventLoop> _eventLoops = new();
    private readonly List<Task> _runningTasks = new();
    private int _currentIndex;
    private readonly object _lock = new();
    private DateTimeOffset? _startTime;

    public int Size => _eventLoops.Count;
    public DateTimeOffset StartTime => _startTime ?? DateTimeOffset.UtcNow;

    private static Lazy<EventLoopPool>? _lazyInstance;

    public static EventLoopPool Create(int size = 0, bool setAffinity = false)
    {
        if (size <= 0)
            size = Environment.ProcessorCount;

        var pool = new EventLoopPool();
        pool.Initialize(size, setAffinity);
        _lazyInstance ??= new Lazy<EventLoopPool>(pool);
        return pool;
    }

    public static EventLoopPool Instance
    {
        get
        {
            _lazyInstance ??= new Lazy<EventLoopPool>(() => Create());
            return _lazyInstance.Value;
        }
    }

    private void Initialize(int size, bool setAffinity)
    {
        _startTime = DateTimeOffset.UtcNow;

        for (int i = 0; i < size; i++)
        {
            var eventLoop = new EventLoop();
            _eventLoops.Add(eventLoop);

            var task = eventLoop.StartAsync();
            _runningTasks.Add(task);

            // Опционально: установка привязки к ядру для уменьшения переключений контекста
            if (setAffinity)
            {
                task.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully)
                    {
                        TrySetThreadAffinity(i % Environment.ProcessorCount);
                    }
                }, TaskScheduler.Default);
            }
        }
    }

    [SupportedOSPlatform("linux")]
    [SupportedOSPlatform("windows")]
    private static void TrySetThreadAffinity(int processorIndex)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            process.ProcessorAffinity = new IntPtr(1 << (processorIndex % Environment.ProcessorCount));
        }
        catch
        {
            // Игнорируем ошибки установки affinity
        }
    }

    public EventLoop GetNext()
    {
        lock (_lock)
        {
            var index = Interlocked.Increment(ref _currentIndex);
            return _eventLoops[Math.Abs(index) % _eventLoops.Count];
        }
    }

    public EventLoop GetLeastLoaded()
    {
        lock (_lock)
        {
            if (_eventLoops.Count == 0)
                throw new InvalidOperationException("No event loops available");

            EventLoop? leastLoaded = null;
            int minLoad = int.MaxValue;

            foreach (var loop in _eventLoops)
            {
                var load = loop.TaskQueueSize;
                if (load < minLoad)
                {
                    minLoad = load;
                    leastLoaded = loop;
                }
            }

            return leastLoaded!;
        }
    }

    public async Task ForEachAsync(Func<EventLoop, Task> action, int count = 0)
    {
        var tasks = new List<Task>();
        var loopsToProcess = count > 0 && count < _eventLoops.Count
            ? _eventLoops.GetRange(0, count)
            : _eventLoops;

        foreach (var eventLoop in loopsToProcess)
        {
            tasks.Add(action(eventLoop));
        }

        await Task.WhenAll(tasks);
    }

    public async Task StopAllAsync()
    {
        var stopTasks = new List<Task>();
        foreach (var eventLoop in _eventLoops)
        {
            stopTasks.Add(eventLoop.StopAsync());
        }

        await Task.WhenAll(stopTasks);
    }

    public void Dispose()
    {
        StopAllAsync().GetAwaiter().GetResult();

        foreach (var eventLoop in _eventLoops)
        {
            eventLoop.Dispose();
        }

        _eventLoops.Clear();
        _runningTasks.Clear();

        GC.SuppressFinalize(this);
    }
}