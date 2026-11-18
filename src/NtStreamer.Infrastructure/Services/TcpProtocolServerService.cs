using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Infrastructure.Contracts;

namespace NtStreamer.Infrastructure.Services;

public abstract class TcpProtocolServerService : IHostedService, IProtocolServer
{
    private volatile bool _isRunning;
    private int _stopped;

    protected TcpProtocolServerService(int port, ILogger logger)
    {
        Port = port;
        Logger = logger;
    }

    protected ILogger Logger { get; }

    public abstract string ProtocolName { get; }

    public int Port { get; }

    public bool IsRunning => _isRunning;

    protected abstract bool StartListening();

    protected abstract void StopListening();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _isRunning = StartListening();
            if (!_isRunning)
            {
                Logger.LogError("{Protocol} server failed to listen on port {Port}", ProtocolName, Port);
            }
        }
        catch (Exception ex)
        {
            _isRunning = false;
            Logger.LogError(ex, "{Protocol} server failed to start on port {Port}", ProtocolName, Port);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
            return Task.CompletedTask;

        try
        {
            StopListening();
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Failed to stop {Protocol} server", ProtocolName);
        }
        finally
        {
            _isRunning = false;
        }

        Logger.LogInformation("{Protocol} server has stopped", ProtocolName);
        return Task.CompletedTask;
    }
}
