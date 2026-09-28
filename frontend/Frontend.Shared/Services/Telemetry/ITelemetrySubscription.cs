namespace NtStreamer.Frontend.Shared.Services.Telemetry;

/// <summary>
/// Одна подписка на поток телеметрии. Несмотря на имя, это не обязательно push: текущая
/// реализация опрашивает REST, будущая может получать данные через SignalR. Потребителю
/// важно только то, что есть <see cref="Current"/> и событие <see cref="Updated"/>.
/// </summary>
public interface ITelemetrySubscription<T> : IDisposable where T : class
{
    /// <summary>Последний полученный снапшот, чтобы UI не ждал первый тик</summary>
    T? Current { get; }

    /// <summary>Состояние доставки</summary>
    TelemetryState State { get; }

    /// <summary>Пришли новые данные</summary>
    event Action<T>? Updated;
}
