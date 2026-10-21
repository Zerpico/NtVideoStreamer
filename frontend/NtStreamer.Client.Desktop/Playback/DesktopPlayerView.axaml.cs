using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace NtStreamer.Client.Desktop.Playback;

public partial class DesktopPlayerView : UserControl
{
    private readonly DispatcherTimer _hideTimer;

    public DesktopPlayerView()
    {
        InitializeComponent();

        _hideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _hideTimer.Tick += OnHideTimerTick;
        Loaded += (_, _) => ShowControls();
    }

    public DesktopPlayerView(DesktopPlayerSession session) : this()
    {
        DataContext = session;
        session.PropertyChanged += OnSessionPropertyChanged;
    }

    public Image VideoImageControl => VideoImage;

    private DesktopPlayerSession? Session => DataContext as DesktopPlayerSession;

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (
            nameof(DesktopPlayerSession.IsPlaying) or
            nameof(DesktopPlayerSession.IsBuffering) or
            nameof(DesktopPlayerSession.IsError) or
            nameof(DesktopPlayerSession.StatusText)))
        {
            return;
        }

        if (Session is { IsPlaying: true, IsBuffering: false, IsError: false })
        {
            ScheduleHide();
        }
        else
        {
            ShowControls();
        }
    }

    private void OnRootPointerEntered(object? sender, PointerEventArgs e) => ShowControls();

    private void OnRootPointerMoved(object? sender, PointerEventArgs e) => ShowControls();

    private void OnRootPointerExited(object? sender, PointerEventArgs e) => ScheduleHide();

    private void ShowControls()
    {
        ControlBar.Opacity = 1;
        ControlBar.IsHitTestVisible = true;
        ScheduleHide();
    }

    private void ScheduleHide()
    {
        _hideTimer.Stop();

        if (Session is { IsPlaying: true, IsBuffering: false, IsError: false })
        {
            _hideTimer.Start();
        }
    }

    private void OnHideTimerTick(object? sender, EventArgs e)
    {
        _hideTimer.Stop();

        if (Session is not { IsPlaying: true, IsBuffering: false, IsError: false })
        {
            return;
        }

        ControlBar.Opacity = 0;
        ControlBar.IsHitTestVisible = false;
    }

    private void OnPlayPauseClick(object? sender, RoutedEventArgs e)
    {
        if (Session is not { } session)
        {
            return;
        }

        if (session.IsPlaying)
        {
            session.Pause();
        }
        else
        {
            session.Play();
        }

        ShowControls();
    }

    private void OnMuteClick(object? sender, RoutedEventArgs e)
    {
        Session?.ToggleMute();
        ShowControls();
    }

    private void OnReconnectClick(object? sender, RoutedEventArgs e)
    {
        Session?.Reconnect();
        ShowControls();
    }

    private void OnFullscreenClick(object? sender, RoutedEventArgs e)
    {
        Session?.ToggleFullscreen();
        ShowControls();
    }
}
