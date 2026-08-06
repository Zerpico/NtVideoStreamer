using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;
using NtStreamer.Infrastructure.Contracts;

namespace NtStreamer.Infrastructure.Services;

public abstract class TcpProtocolServerService : IHostedService, IProtocolServer
{
    private Task? _task;
    private readonly CancellationTokenSource _lifetime = new();
    private volatile bool _isRunning;

    protected TcpProtocolServerService(int port, ILogger logger)
    {
        Port = port;
        Logger = logger;
    }

    protected ILogger Logger { get; }

    public abstract string ProtocolName { get; }

    public int Port { get; }

    public bool IsRunning => _isRunning;

    protected abstract void StartListening();

    protected abstract void StopListening();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _task = Task.Factory
            .StartNew(() => ExecuteAsync(_lifetime.Token),
                _lifetime.Token,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default)
            .Unwrap();
        return Task.CompletedTask;
    }

    private async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(300, stoppingToken);
        var task = Interlocked.Exchange(ref _task, null);
        if (task == null)
            return;

        StartListening();
        _isRunning = true;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var task = Interlocked.Exchange(ref _task, null);
        if (task == null)
            return;

        Logger.LogWarning("{Protocol} server has stopped", ProtocolName);

        await _lifetime.CancelAsync();
        StopListening();
        _isRunning = false;
        await task;
        _lifetime.Dispose();
    }
}
