using System;
using System.ComponentModel;
using Avalonia.Controls;
using NtStreamer.Client.Core.Models.Playback;

namespace NtStreamer.Client.Ui.Abstractions;

/// <summary>
/// Сессия воспроизведения: платформо-независимое состояние (статус, звук, громкость, пауза,
/// переподключение, полный экран) плюс платформенная видео-поверхность <see cref="View"/>.
/// Панель управления рисует сама платформа поверх видео (HTML в браузере, нативный controller
/// Media3 на Android) и читает состояние/команды из этого интерфейса.
/// </summary>
public interface IPlayerSession : INotifyPropertyChanged, IDisposable
{
    /// <summary>Видеоповерхность платформы.</summary>
    Control View { get; }

    PlayerStatus Status { get; }

    /// <summary>Подпись состояния для UI («Подключение…», «В эфире», …).</summary>
    string StatusText { get; }

    bool IsError { get; }

    string? Error { get; }

    bool HasVideo { get; }

    bool HasAudio { get; }

    bool IsVideoUnsupported { get; }

    bool IsAudioUnsupported { get; }

    /// <summary>Можно ли управлять звуком: аудио есть и оно реально играет.</summary>
    bool CanControlAudio { get; }

    string? UnsupportedText { get; }

    bool IsPlaying { get; }

    bool IsMuted { get; }

    /// <summary>Громкость 0..1.</summary>
    double Volume { get; set; }

    bool IsFullscreen { get; }

    /// <summary>
    /// True, если платформа сама разворачивает видео на весь экран (браузерный HTML-fullscreen).
    /// Тогда общий <c>VideoPlayer</c> не переносит свою разметку в overlay; иначе полный экран
    /// обрабатывает платформа (Android: immersive + overlay).
    /// </summary>
    bool UsesPlatformFullscreen { get; }

    /// <summary>Запускает воспроизведение (используется для авто-старта при появлении плеера).</summary>
    void Play();

    /// <summary>Приостанавливает воспроизведение.</summary>
    void Pause();

    /// <summary>Переподключает поток.</summary>
    void Reconnect();

    /// <summary>Переключает звук.</summary>
    void ToggleMute();

    /// <summary>Переключает полноэкранный режим.</summary>
    void ToggleFullscreen();

    /// <summary>Останавливает воспроизведение и освобождает ресурсы платформы.</summary>
    void Close();
}
