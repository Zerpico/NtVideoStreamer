using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace NtStreamer.Common.EventLoops;

public class EventLoop : IDisposable
{
    public delegate void AsyncEventFunc();
    public delegate void EventCallback(int events, object args);
    public delegate void PollCompleteCallback(bool success);
    public delegate void TaskCompleteCallback(bool success, object task);

    private readonly ConcurrentQueue<AsyncEventFunc> _asyncEvents = new();
    private readonly Dictionary<int, EventHandler> _eventHandlers = new();
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly ManualResetEventSlim _wakeEvent = new(false);
    private readonly object _lockObject = new();

    private Thread _loopThread;
    private bool _isRunning;
    private int _epollId;
    private long _lastWaitDuration;
    private long _lastRunDuration;

    public EventLoop()
    {
    }

    public void Start()
    {
        if (_isRunning)
            return;

        _isRunning = true;
        _loopThread = new Thread(RunLoop)
        {
            Name = $"EventLoop-{_epollId}",
            IsBackground = true
        };
        _loopThread.Start();
    }

    private void RunLoop()
    {
        // Set thread-local storage for current loop
        CurrentLoop = this;

        while (_isRunning && !_cancellationTokenSource.Token.IsCancellationRequested)
        {
            var waitStart = TimeClock.Now();

            // Process async events
            ProcessAsyncEvents();

            // Calculate wait time (simplified)
            var waitTime = CalculateWaitTime();
            _lastWaitDuration = TimeClock.Now() - waitStart;

            var runStart = TimeClock.Now();

            // Wait for events or timeout
            if (waitTime > 0)
            {
                _wakeEvent.Wait(waitTime, _cancellationTokenSource.Token);
                _wakeEvent.Reset();
            }

            // Process any events that occurred (simplified - in real implementation
            // this would handle I/O events from sockets, files, etc.)
            ProcessEvents();

            _lastRunDuration = TimeClock.Now() - runStart;
        }
    }

    private void ProcessAsyncEvents()
    {
        int processed = 0;
        const int maxProcessPerCycle = 1000;

        while (_asyncEvents.TryDequeue(out var func) && processed++ < maxProcessPerCycle)
        {
            try
            {
                func();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error processing async event: {ex.Message}");
            }
        }
    }

    private void ProcessEvents()
    {
        // In a real implementation, this would process I/O events
        // For now, we'll just process any pending async events again
        ProcessAsyncEvents();
    }

    private int CalculateWaitTime()
    {
        // Simplified - return fixed short interval
        return 10; // 10ms
    }

    public void Async(AsyncEventFunc func, bool sync = false, bool front = false)
    {
        if (sync && IsCurrent())
        {
            func();
            return;
        }

        if (front)
        {
            // For front queueing, we'd need a different data structure
            // For simplicity, we'll just enqueue normally
            _asyncEvents.Enqueue(func);
        }
        else
        {
            _asyncEvents.Enqueue(func);
        }

        // Wake up the event loop
        _wakeEvent.Set();
    }

    public void AddTimerTask(int milliseconds, Func<ulong> handler, Action<bool, object>? callback = null)
    {
        Async(() =>
        {
            try
            {
                var timer = new EventLoopTimer(TimeSpan.FromMilliseconds(milliseconds), handler, false);
                timer.Start();
                callback?.Invoke(true, timer);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error creating timer: {ex.Message}");
                callback?.Invoke(false, null);
            }
        });
    }

    // Simplified event management - in real implementation this would handle file descriptors
    public void AddEvent(int fd, int events, EventCallback callback, object? args = null)
    {
        Async(() =>
        {
            lock (_lockObject)
            {
                _eventHandlers[fd] = new EventHandler { Callback = callback, Args = args };
            }
            // In real implementation, register with epoll/kqueue/IOCP
        });
    }

    public void DeleteEvent(int fd, PollCompleteCallback? callback = null)
    {
        Async(() =>
        {
            bool success;
            lock (_lockObject)
            {
                success = _eventHandlers.Remove(fd);
            }
            callback?.Invoke(success);
        });
    }

    public bool IsCurrent()
    {
        return CurrentLoop == this;
    }

    public void GetLoad(out long lastWaitDuration, out long lastRunDuration, out long curWaitDuration, out long curRunDuration)
    {
        lastWaitDuration = _lastWaitDuration;
        lastRunDuration = _lastRunDuration;

        // Simplified current durations
        curWaitDuration = 0;
        curRunDuration = 0;
    }

    public int EpollId
    {
        get => _epollId;
        set => _epollId = value;
    }

    public static EventLoop CurrentLoop
    {
        get => _currentLoop.Value;
        private set => _currentLoop.Value = value;
    }

    private static readonly ThreadLocal<EventLoop> _currentLoop = new();

    public void Dispose()
    {
        _isRunning = false;
        _cancellationTokenSource.Cancel();
        _wakeEvent.Set();

        _loopThread?.Join(1000);
        _cancellationTokenSource.Dispose();
        _wakeEvent.Dispose();
    }

    private struct EventHandler
    {
        public EventCallback Callback;
        public object Args;
    }
}