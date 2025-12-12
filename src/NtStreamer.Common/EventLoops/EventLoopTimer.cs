namespace NtStreamer.Common.EventLoops;

/*
public class TimerTask
{
    //using Ptr = std::shared_ptr<TimerTask>;

    public TimerTask()
    {

    }

    //public:using timerHander = function<uint64_t()>;
    public bool Quit = false;
    ulong delay;
    ulong click;
    Func<ulong> hander;
};

public class EventLoopTimer : IDisposable
{
    private readonly Action<bool, object> _callback;
    private readonly TimeSpan _interval;
    private readonly bool _periodic;
    private CancellationTokenSource _cancellationTokenSource;
    private Task _timerTask;

    public EventLoopTimer(TimeSpan interval, Func<ulong> handler, bool periodic = false)
    {
        _interval = interval;
        _callback = callback;
        _periodic = periodic;
    }

    public void Start()
    {
        if (_timerTask != null)
            return;
        
        _cancellationTokenSource = new CancellationTokenSource();
        _timerTask = Task.Factory.StartNew(async () =>
        {
            try
            {
                do
                {
                    await Task.Delay(_interval, _cancellationTokenSource.Token);
                    if (!_cancellationTokenSource.Token.IsCancellationRequested)
                    {
                       _callback?.Invoke()
                    }
                } while (_periodic && !_cancellationTokenSource.Token.IsCancellationRequested);
            }
            catch (TaskCanceledException)
            {
                // Timer was cancelled, this is expected
            }
        });
    }

    public void Stop()
    {
        _cancellationTokenSource?.Cancel();
        _timerTask?.Wait(1000); // Wait for task to complete
        _timerTask?.Dispose();
        _timerTask = null;
        _cancellationTokenSource?.Dispose();
        _cancellationTokenSource = null;
    }

    public void Dispose()
    {
        Stop();
    }
}
*/