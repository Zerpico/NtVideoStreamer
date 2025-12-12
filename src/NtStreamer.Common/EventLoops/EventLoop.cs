using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;

namespace NtStreamer.Common.EventLoops;

public static class CurrentEventLoop
{
    private static readonly AsyncLocal<WeakReference<IEventLoop>> CurrentLoop = new();

    public static IEventLoop? GetCurrent()
    {
        var weakRef = CurrentLoop.Value;
        if (weakRef != null && weakRef.TryGetTarget(out var eventLoop))
            return eventLoop;
        return null;
    }

    public static void SetCurrent(IEventLoop eventLoop)
    {
        CurrentLoop.Value = new WeakReference<IEventLoop>(eventLoop);
    }
}

public interface IEventLoop : IDisposable
{
    bool IsCurrent { get; }
    int ThreadId { get; }
    int TaskQueueSize { get; }
    int TimerCount { get; }

    Task EnqueueAsync(Action action, bool sync = false, bool highPriority = false);
    Task<T> EnqueueAsync<T>(Func<T> func, bool sync = false, bool highPriority = false);

    Task<ITimerTask> AddTimerTaskAsync(TimeSpan delay, Func<TimeSpan?> handler, Action<bool, ITimerTask>? callback = null);
    Task<ITimerTask> AddTimerTaskAsync(TimeSpan delay, Func<Task<TimeSpan?>> handler, Action<bool, ITimerTask>? callback = null);

    void CancelTimer(ITimerTask timer);

    Task StartAsync(CancellationToken cancellationToken = default);
    Task StopAsync();

    // Метод для принудительного пробуждения (например, для добавления приоритетных задач)
    void WakeUp();

    // Статические методы для работы с текущим циклом
    static IEventLoop? GetCurrentLoop() => CurrentEventLoop.GetCurrent();
}

public interface ITimerTask : IDisposable
{
    TimeSpan Delay { get; }
    DateTimeOffset CreatedAt { get; }
    bool IsCancelled { get; }
    void Quit();
}

public class EventLoop : IEventLoop
{
    #region TimerRegistration
    private class TimerRegistration : ITimerTask
    {
        public long Id { get; }
        public TimeSpan Delay { get; }
        public DateTimeOffset CreatedAt { get; }
        public bool IsCancelled { get; private set; }
        private Func<Task<TimeSpan?>> Handler { get; }
        private readonly EventLoop _eventLoop;
        private bool _recurring = true;

        public TimerRegistration(
            long id,
            TimeSpan delay,
            Func<Task<TimeSpan?>> handler,
            EventLoop eventLoop)
        {
            Id = id;
            Delay = delay;
            CreatedAt = DateTimeOffset.UtcNow;
            Handler = handler;
            _eventLoop = eventLoop;
        }

        public void Quit()
        {
            _recurring = false;
        }

        public void Cancel()
        {
            if (IsCancelled) return;

            IsCancelled = true;
            _eventLoop._timers.TryRemove(Id, out _);

            // Будим event loop для пересчета таймеров
            _eventLoop.WakeUp();
        }

        public void Dispose() => Cancel();

        public async Task<TimeSpan?> ExecuteAsync()
        {
            if (IsCancelled || !_recurring)
                return null;

            try
            {
                return await Handler();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Timer handler failed: {ex}");
                return null;
            }
        }
    }
    #endregion

    private record WorkItem(
        Action Action,
        bool IsHighPriority,
        TaskCompletionSource<bool>? CompletionSource = null,
        TaskCompletionSource<object?>? ResultSource = null
    );

    private readonly Channel<WorkItem> _taskChannel;
    private readonly ConcurrentDictionary<long, TimerRegistration> _timers;
    private readonly PriorityQueue<ScheduledTimer, DateTimeOffset> _timerQueue;
    private readonly object _timerLock = new();
    private readonly ManualResetEventSlim _workAvailableEvent;
    private readonly ManualResetEventSlim _stopEvent;

    private Thread? _loopThread;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<bool>? _startTcs;
    private long _timerIdCounter;
    private int _currentThreadId;
    private volatile bool _running;
    private int _wakeUpCount;

    public bool IsCurrent => Thread.CurrentThread.ManagedThreadId == _currentThreadId;
    public int ThreadId => _currentThreadId;
    public int TaskQueueSize => _taskChannel.Reader.Count;
    public int TimerCount => _timers.Count;


    private readonly record struct ScheduledTimer(long TimerId, DateTimeOffset DueTime);

    public EventLoop(int maxQueueSize = 10000)
    {
        _taskChannel = Channel.CreateBounded<WorkItem>(new BoundedChannelOptions(maxQueueSize)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

        _timers = new ConcurrentDictionary<long, TimerRegistration>();
        _timerQueue = new PriorityQueue<ScheduledTimer, DateTimeOffset>();
        _workAvailableEvent = new ManualResetEventSlim(false);
        _stopEvent = new ManualResetEventSlim(false);
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_startTcs != null)
            return _startTcs.Task;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _startTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _running = true;

        _loopThread = new Thread(RunEventLoop)
        {
            IsBackground = true,
            Name = $"EventLoop-{Guid.NewGuid():N}"
        };

        _loopThread.Start();
        return _startTcs.Task;
    }

    private void RunEventLoop()
    {
        _currentThreadId = Thread.CurrentThread.ManagedThreadId;
        CurrentEventLoop.SetCurrent(this);
        _startTcs?.TrySetResult(true);

        var reader = _taskChannel.Reader;
        var waitHandles = new WaitHandle[] { _workAvailableEvent.WaitHandle, _stopEvent.WaitHandle };

        while (_running)
        {
            try
            {
                // 1. Обрабатываем все доступные задачи немедленно
                bool processedTasks = ProcessAvailableTasks(reader);

                // 2. Обрабатываем таймеры
                DateTimeOffset? nextTimerDue = ProcessTimers();

                // 3. Если были задачи или таймеры, продолжаем без ожидания
                if (processedTasks || nextTimerDue.HasValue)
                {
                    // Небольшая пауза для предотвращения полного загрузки CPU
                    if (!processedTasks && !_taskChannel.Reader.TryPeek(out _))
                    {
                        Thread.Sleep(1); // 1ms sleep когда нет работы
                    }
                    continue;
                }

                // 4. Нет работы - ждем сигнала
                ResetWorkAvailableEvent();
                int signaledHandle = WaitHandle.WaitAny(waitHandles, Timeout.Infinite);

                if (signaledHandle == 1) // _stopEvent
                {
                    break;
                }
                // Если _workAvailableEvent - продолжаем цикл
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"EventLoop error: {ex}");
            }
        }

        // Очистка при завершении
        Cleanup();
    }


    private bool ProcessAvailableTasks(ChannelReader<WorkItem> reader)
    {
        bool processed = false;

        // Обрабатываем все доступные задачи без ожидания
        while (reader.TryRead(out var workItem))
        {
            ProcessWorkItem(workItem);
            processed = true;
        }

        return processed;
    }

    private DateTimeOffset? ProcessTimers()
    {
        var now = DateTimeOffset.UtcNow;
        List<TimerRegistration> dueTimers = new();

        lock (_timerLock)
        {
            // Собираем все просроченные таймеры
            while (_timerQueue.TryPeek(out var scheduled, out var dueTime) && dueTime <= now)
            {
                _timerQueue.Dequeue();

                if (_timers.TryGetValue(scheduled.TimerId, out var registration))
                {
                    dueTimers.Add(registration);
                }
            }
        }

        // Выполняем обработчики таймеров асинхронно
        foreach (var timer in dueTimers)
        {
            if (timer.IsCancelled)
                continue;

            // Выполняем обработчик в пуле потоков, чтобы не блокировать event loop
            Task.Run(async () =>
            {
                var nextDelay = await timer.ExecuteAsync();

                if (nextDelay.HasValue && nextDelay.Value > TimeSpan.Zero && !timer.IsCancelled)
                {
                    lock (_timerLock)
                    {
                        _timerQueue.Enqueue(
                            new ScheduledTimer(timer.Id, DateTimeOffset.UtcNow + nextDelay.Value),
                            DateTimeOffset.UtcNow + nextDelay.Value
                        );
                    }

                    // Будим event loop для пересчета таймеров
                    WakeUp();
                }
                else
                {
                    // Таймер завершен
                    timer.Cancel();
                }
            });
        }

        // Возвращаем время следующего таймера
        lock (_timerLock)
        {
            if (_timerQueue.TryPeek(out _, out var nextDue))
                return nextDue;
            return null;
        }
    }


    private void ProcessWorkItem(WorkItem workItem)
    {
        try
        {
            workItem.Action();
            workItem.CompletionSource?.TrySetResult(true);
            workItem.ResultSource?.TrySetResult(null);
        }
        catch (Exception ex)
        {
            workItem.CompletionSource?.TrySetException(ex);
            workItem.ResultSource?.TrySetException(ex);

            Debug.WriteLine($"Work item failed: {ex}");
        }
    }

    private void ResetWorkAvailableEvent()
    {
        // Сбрасываем событие только если нет ожидающих задач
        if (_taskChannel.Reader.Count == 0 && !HasImmediateTimers())
        {
            Interlocked.Exchange(ref _wakeUpCount, 0);
            _workAvailableEvent.Reset();
        }
    }

    private bool HasImmediateTimers()
    {
        lock (_timerLock)
        {
            if (_timerQueue.TryPeek(out _, out var nextDue))
            {
                return (nextDue - DateTimeOffset.UtcNow) <= TimeSpan.Zero;
            }
            return false;
        }
    }

    public void WakeUp()
    {
        if (Interlocked.Increment(ref _wakeUpCount) == 1)
        {
            _workAvailableEvent.Set();
        }
    }

    public Task EnqueueAsync(Action action, bool sync = false, bool highPriority = false)
    {
        if (sync && IsCurrent)
        {
            action();
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workItem = new WorkItem(action, highPriority, tcs);

        if (!_taskChannel.Writer.TryWrite(workItem))
        {
            tcs.TrySetException(new InvalidOperationException("EventLoop queue is full"));
            return tcs.Task;
        }

        // Будим event loop
        WakeUp();

        return tcs.Task;
    }

    public Task<T> EnqueueAsync<T>(Func<T> func, bool sync = false, bool highPriority = false)
    {
        if (sync && IsCurrent)
        {
            return Task.FromResult(func());
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workItem = new WorkItem(
            () => tcs.TrySetResult(func()),
            highPriority,
            null
        );

        if (!_taskChannel.Writer.TryWrite(workItem))
        {
            tcs.TrySetException(new InvalidOperationException("EventLoop queue is full"));
            return tcs.Task;
        }

        // Будим event loop
        WakeUp();

        return tcs.Task;
    }

    public Task<ITimerTask> AddTimerTaskAsync(TimeSpan delay, Func<TimeSpan?> handler, Action<bool, ITimerTask>? callback = null)
    {
        return AddTimerTaskAsync(delay, () => Task.FromResult(handler()), callback);
    }

    public Task<ITimerTask> AddTimerTaskAsync(TimeSpan delay, Func<Task<TimeSpan?>> handler, Action<bool, ITimerTask>? callback = null)
    {
        return EnqueueAsync<ITimerTask>(() =>
        {
            var timerId = Interlocked.Increment(ref _timerIdCounter);
            var registration = new TimerRegistration(timerId, delay, handler, this);

            if (!_timers.TryAdd(timerId, registration))
                throw new InvalidOperationException("Failed to register timer");

            lock (_timerLock)
            {
                var dueTime = DateTimeOffset.UtcNow + delay;
                _timerQueue.Enqueue(new ScheduledTimer(timerId, dueTime), dueTime);
            }

            // Будим event loop для пересчета таймеров
            WakeUp();

            // Вызываем колбэк
            callback?.Invoke(true, registration);

            return registration;
        });
    }

    public void CancelTimer(ITimerTask timer)
    {
        if (timer is TimerRegistration registration)
        {
            registration.Cancel();
        }
    }

    public async Task StopAsync()
    {
        if (!_running)
            return;

        _running = false;
        _stopEvent.Set();

        if (_loopThread?.IsAlive == true)
        {
            await Task.Run(() => _loopThread.Join(TimeSpan.FromSeconds(5)));
        }

        Cleanup();
    }

    private void Cleanup()
    {
        lock (_timerLock)
        {
            _timerQueue.Clear();
            foreach (var timer in _timers.Values)
            {
                timer.Dispose();
            }
            _timers.Clear();
        }
    }

    public void Dispose()
    {
        _running = false;
        _stopEvent.Set();
        _workAvailableEvent.Set();

        _cts?.Cancel();
        _taskChannel.Writer.TryComplete();

        if (_loopThread?.IsAlive == true)
        {
            _loopThread.Join(100);
        }

        _workAvailableEvent.Dispose();
        _stopEvent.Dispose();
        _cts?.Dispose();

        Cleanup();

        GC.SuppressFinalize(this);
    }
}