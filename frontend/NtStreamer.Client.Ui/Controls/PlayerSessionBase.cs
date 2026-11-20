using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Core.Models.Playback;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// Общая часть сессии воспроизведения: observable-состояние и маршалинг в UI-поток.
/// Платформенные реализации (Browser, Android) переопределяют только транспортные операции и
/// создание видео-поверхности. Панель управления живёт на платформе и читает это состояние.
/// </summary>
public abstract class PlayerSessionBase : ObservableObject, IPlayerSession
{
    private readonly IUiDispatcher _dispatcher;

    private Control? _view;
    private PlayerStatus _status = PlayerStatus.Idle;
    private string? _error;
    private bool _isPlaying;
    private bool _isMuted;
    private bool _isFullscreen;
    private double _volume = 1;
    private bool _hasVideo;
    private bool _hasAudio;
    private bool _isVideoUnsupported;
    private bool _isAudioUnsupported;
    private string? _unsupportedText;
    private bool _disposed;

    protected PlayerSessionBase(IUiDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public Control View => _view ??= CreateView();

    public PlayerStatus Status
    {
        get => _status;
        protected set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(IsError));
            }
        }
    }

    public string StatusText => Status switch
    {
        PlayerStatus.Idle => "Остановлено",
        PlayerStatus.Connecting => "Подключение…",
        PlayerStatus.Playing => "В эфире",
        PlayerStatus.Paused => "Пауза",
        PlayerStatus.Ended => "Завершено",
        PlayerStatus.Error => Error ?? "Ошибка",
        PlayerStatus.Unsupported => UnsupportedText ?? "Не поддерживается",
        _ => string.Empty
    };

    public bool IsError => Status == PlayerStatus.Error;

    public string? Error
    {
        get => _error;
        protected set
        {
            if (SetProperty(ref _error, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public bool HasVideo
    {
        get => _hasVideo;
        protected set => SetProperty(ref _hasVideo, value);
    }

    public bool HasAudio
    {
        get => _hasAudio;
        protected set
        {
            if (SetProperty(ref _hasAudio, value))
                OnPropertyChanged(nameof(CanControlAudio));
        }
    }

    public bool IsVideoUnsupported
    {
        get => _isVideoUnsupported;
        protected set => SetProperty(ref _isVideoUnsupported, value);
    }

    public bool IsAudioUnsupported
    {
        get => _isAudioUnsupported;
        protected set
        {
            if (SetProperty(ref _isAudioUnsupported, value))
                OnPropertyChanged(nameof(CanControlAudio));
        }
    }

    public bool CanControlAudio => HasAudio && !IsAudioUnsupported;

    public string? UnsupportedText
    {
        get => _unsupportedText;
        protected set
        {
            if (SetProperty(ref _unsupportedText, value))
                OnPropertyChanged(nameof(StatusText));
        }
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        protected set => SetProperty(ref _isPlaying, value);
    }

    public bool IsMuted
    {
        get => _isMuted;
        protected set
        {
            if (SetProperty(ref _isMuted, value))
            {
                OnMuteChanged(value);
            }
        }
    }

    public bool IsFullscreen
    {
        get => _isFullscreen;
        protected set => SetProperty(ref _isFullscreen, value);
    }

    public double Volume
    {
        get => _volume;
        set
        {
            var clamped = Math.Clamp(value, 0d, 1d);
            if (SetProperty(ref _volume, clamped))
            {
                OnVolumeChanged(clamped);
            }
        }
    }

    /// <summary>По умолчанию полный экран организует общий <c>VideoPlayer</c> (overlay).</summary>
    public virtual bool UsesPlatformFullscreen => false;

    public void Play()
    {
        if (!_disposed)
        {
            OnPlay();
        }
    }

    public void Pause()
    {
        if (!_disposed)
        {
            OnPause();
        }
    }

    public void Reconnect()
    {
        if (!_disposed)
        {
            OnReconnect();
        }
    }

    public void ToggleMute()
    {
        IsMuted = !IsMuted;
    }

    public void ToggleFullscreen()
    {
        if (!_disposed)
        {
            OnToggleFullscreen();
        }
    }

    public void Close()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        OnClose();
        IsPlaying = false;
        Status = PlayerStatus.Ended;
    }

    public void Dispose()
    {
        Close();
    }

    /// <summary>Создаёт видео-поверхность платформы; вызывается один раз и на UI-потоке.</summary>
    protected abstract Control CreateView();

    protected abstract void OnPlay();

    protected abstract void OnPause();

    protected abstract void OnReconnect();

    protected virtual void OnClose()
    {
    }

    protected virtual void OnVolumeChanged(double volume)
    {
    }

    protected virtual void OnMuteChanged(bool muted)
    {
    }

    protected virtual void OnToggleFullscreen()
    {
    }

    /// <summary>Перепланирует действие на UI-поток (состояние приходит из колбэков платформы).</summary>
    protected void OnUiThread(Action action)
    {
        _dispatcher.Post(action);
    }

    /// <summary>
    /// Обновляет <see cref="IsMuted"/> по инициативе платформы (пользователь нажал mute в нативной/
    /// HTML-панели) без обратного вызова <see cref="OnMuteChanged"/>, чтобы не было эха.
    /// </summary>
    protected void ReportMuted(bool muted)
    {
        if (_isMuted == muted)
        {
            return;
        }

        _isMuted = muted;
        OnPropertyChanged(nameof(IsMuted));
    }

    /// <summary>Обновляет <see cref="Volume"/> по инициативе платформы без обратного эха.</summary>
    protected void ReportVolume(double volume)
    {
        var clamped = Math.Clamp(volume, 0d, 1d);
        if (Math.Abs(_volume - clamped) < double.Epsilon)
        {
            return;
        }

        _volume = clamped;
        OnPropertyChanged(nameof(Volume));
    }

    protected void ReportConnecting()
    {
        OnUiThread(() =>
        {
            Error = null;
            UnsupportedText = null;
            IsPlaying = false;
            Status = PlayerStatus.Connecting;
        });
    }

    protected void ReportPlaying()
    {
        OnUiThread(() =>
        {
            Error = null;
            IsPlaying = true;
            Status = PlayerStatus.Playing;
        });
    }

    protected void ReportPaused()
    {
        OnUiThread(() =>
        {
            IsPlaying = false;
            Status = PlayerStatus.Paused;
        });
    }

    protected void ReportEnded()
    {
        OnUiThread(() =>
        {
            IsPlaying = false;
            Status = PlayerStatus.Ended;
        });
    }

    protected void ReportError(string message)
    {
        OnUiThread(() =>
        {
            IsPlaying = false;
            UnsupportedText = null;
            Error = message;
            Status = PlayerStatus.Error;
        });
    }

    protected void ReportUnsupported(string message)
    {
        OnUiThread(() =>
        {
            IsPlaying = false;
            Error = null;
            UnsupportedText = message;
            Status = PlayerStatus.Unsupported;
        });
    }

    protected void ReportMedia(bool hasVideo, bool hasAudio, bool videoUnsupported, bool audioUnsupported)
    {
        OnUiThread(() =>
        {
            HasVideo = hasVideo;
            HasAudio = hasAudio;
            IsVideoUnsupported = videoUnsupported;
            IsAudioUnsupported = audioUnsupported;
        });
    }
}
