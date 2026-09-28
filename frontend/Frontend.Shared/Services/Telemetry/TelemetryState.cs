namespace NtStreamer.Frontend.Shared.Services.Telemetry;

/// <summary>Состояние канала доставки телеметрии: идёт ли опрос/push и есть ли связь.</summary>
public enum TelemetryState
{
    /// <summary>Подписок ещё не было или данных пока нет</summary>
    Idle,

    /// <summary>Идёт установка соединения (актуально для push-реализации)</summary>
    Connecting,

    /// <summary>Данные приходят</summary>
    Live,

    /// <summary>Последний запрос/соединение не удались</summary>
    Offline
}
