namespace NtStreamer.Common.EventLoops;
public class EventLoopTimer : IDisposable
{
    private readonly Action _callback;
    private readonly TimeSpan _interval;
    private readonly bool _periodic;
    private CancellationTokenSource _cancellationTokenSource;
    private Task _timerTask;

    public EventLoopTimer(TimeSpan interval, Action callback, bool periodic = false)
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
        _timerTask = Task.Run(async () =>
        {
            try
            {
                do
                {
                    await Task.Delay(_interval, _cancellationTokenSource.Token);
                    if (!_cancellationTokenSource.Token.IsCancellationRequested)
                    {
                        _callback?.Invoke();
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