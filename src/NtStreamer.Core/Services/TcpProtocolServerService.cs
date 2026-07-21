using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions;

/// <summary>
/// Базовый <see cref="IHostedService"/> для TCP-серверов протоколов трансляции
/// (RTSP, RTMP и т.п.). Инкапсулирует общий жизненный цикл:
///   * запуск слушателя в выделенном (LongRunning) потоке с небольшой задержкой,
///     чтобы дать подняться остальным hosted-сервисам (StreamingCore и пр.);
///   * корректную остановку через <see cref="CancellationTokenSource"/>.
///
/// Конкретный протокол реализует только создание/старт/останов своего
/// TCP-сервера (тип сервера — деталь адаптера, поэтому база о нём не знает).
/// </summary>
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

    /// <inheritdoc />
    public abstract string ProtocolName { get; }

    /// <inheritdoc />
    public int Port { get; }

    /// <inheritdoc />
    public bool IsRunning => _isRunning;

    /// <summary>
    /// Начать приём соединений (реализация: <c>server.Start()</c>).
    /// Вызывается один раз из фонового потока после задержки старта.
    /// </summary>
    protected abstract void StartListening();

    /// <summary>
    /// Остановить и освободить сервер (реализация: <c>server.Dispose()</c>).
    /// </summary>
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