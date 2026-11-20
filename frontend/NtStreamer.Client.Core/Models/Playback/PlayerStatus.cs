namespace NtStreamer.Client.Core.Models.Playback;

/// <summary>Состояние сессии воспроизведения канала.</summary>
public enum PlayerStatus
{
    /// <summary>Плеер ещё не запускался или уже закрыт.</summary>
    Idle,

    /// <summary>Устанавливается соединение / буферизация.</summary>
    Connecting,

    /// <summary>Поток воспроизводится.</summary>
    Playing,

    /// <summary>Воспроизведение приостановлено пользователем.</summary>
    Paused,

    /// <summary>Поток закончился или плеер закрыт.</summary>
    Ended,

    /// <summary>Ошибка подключения или декодирования.</summary>
    Error,

    /// <summary>Ни один из способов воспроизведения не поддержан.</summary>
    Unsupported,
}
