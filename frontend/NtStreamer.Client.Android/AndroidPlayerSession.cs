using System;
using System.ComponentModel;
using Android.Content;
using Android.Views;
using Android.Widget;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using AndroidX.Media3.ExoPlayer.Rtsp;
using AndroidX.Media3.UI;
using Avalonia.Controls;
using Avalonia.Threading;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Models;
using NtStreamer.Client.Ui.Player;
using NtStreamer.Client.Ui.Services;

namespace NtStreamer.Client.Android;

/// <summary>
/// Android session on top of Media3 ExoPlayer: RTSP source, native video surface, native audio and a
/// native control bar drawn over the video by the PlayerView controller (see Resources/layout).
/// The player is created together with the native host view (both need the Android main thread) and
/// released on close. Playback state is polled for the status text; the controller keeps play/pause
/// in sync by itself.
/// </summary>
internal sealed class AndroidPlayerSession : PlayerSessionBase
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(400);

    private readonly PlayerSource _source;
    private readonly ShellOverlayState _shellState;
    private readonly DispatcherTimer _stateTimer;

    private IExoPlayer? _player;
    private PlayerView? _playerView;
    private AndroidPlayerHost? _host;
    private ImageButton? _reconnectButton;
    private ImageButton? _fullscreenButton;
    private TextView? _statusText;

    public AndroidPlayerSession(IUiDispatcher dispatcher, PlayerSource source, ShellOverlayState shellState) : base(dispatcher)
    {
        _source = source;
        _shellState = shellState;
        _stateTimer = new DispatcherTimer { Interval = PollInterval };
        _stateTimer.Tick += (_, _) => PollState();

        PropertyChanged += (_, e) => UpdateControls(e.PropertyName);
        _shellState.Changed += OnShellStateChanged;
    }

    protected override Control CreateView() => _host = new AndroidPlayerHost(this);

    /// <summary>Builds the native view tree (PlayerView + our controls); called on the Android main thread.</summary>
    internal View CreateNativeView(Context context)
    {
        var inflater = LayoutInflater.From(context)
                       ?? throw new InvalidOperationException("LayoutInflater недоступен");
        var root = inflater.Inflate(Resource.Layout.nt_player_view, null)
                   ?? throw new InvalidOperationException("Не удалось создать PlayerView");

        _playerView = root.FindViewById<PlayerView>(Resource.Id.nt_player_view);
        _reconnectButton = root.FindViewById<ImageButton>(Resource.Id.nt_reconnect);
        _fullscreenButton = root.FindViewById<ImageButton>(Resource.Id.nt_fullscreen);
        _statusText = root.FindViewById<TextView>(Resource.Id.nt_status);

        if (_playerView is not null)
        {
            _playerView.Player = _player;
            _playerView.ControllerShowTimeoutMs = 3000;
            // Media3's own fullscreen buttons stay hidden (no listener set); ours below owns fullscreen.
        }

        if (_reconnectButton is not null)
            _reconnectButton.Click += (_, _) => Reconnect();
        if (_fullscreenButton is not null)
            _fullscreenButton.Click += (_, _) => ToggleFullscreen();

        UpdateFullscreenIcon();
        UpdateStatus();
        ApplyOverlayState();

        return root;
    }

    /// <summary>Creates and starts ExoPlayer once the native surface exists; re-attaches on re-host.</summary>
    internal void AttachPlayer(Context context)
    {
        if (_player is null)
        {
            var player = new ExoPlayerBuilder(context).Build()
                         ?? throw new InvalidOperationException("Не удалось создать ExoPlayer");
            _player = player;

            ApplySource();
            player.Volume = (float)Volume;
            player.Prepare();
            player.PlayWhenReady = true;

            ReportConnecting();
            _stateTimer.Start();
        }

        if (_playerView is not null)
            _playerView.Player = _player;
    }

    protected override void OnPlay()
    {
        _player?.Play();
        ReportPlaying();
    }

    protected override void OnPause()
    {
        _player?.Pause();
        ReportPaused();
    }

    protected override void OnReconnect()
    {
        if (_player is null)
        {
            AttachPlayer(MainActivity.Current ?? global::Android.App.Application.Context);
            return;
        }

        ReportConnecting();
        ApplySource();
        _player.Prepare();
        _player.PlayWhenReady = true;
    }

    protected override void OnClose()
    {
        _shellState.Changed -= OnShellStateChanged;
        _stateTimer.Stop();
        if (_playerView is not null)
            _playerView.Player = null;
        _player?.Release();
        _player = null;

        // Clear immersive fullscreen so the next page is not stuck without system bars.
        var activity = MainActivity.Current;
        if (IsFullscreen && activity?.Window is { } window)
            window.ClearFlags(WindowManagerFlags.Fullscreen);
        IsFullscreen = false;
    }

    protected override void OnToggleFullscreen()
    {
        var activity = MainActivity.Current;
        if (activity?.Window is not { } window)
            return;

        var fullscreen = !IsFullscreen;
        if (fullscreen)
            window.AddFlags(WindowManagerFlags.Fullscreen);
        else
            window.ClearFlags(WindowManagerFlags.Fullscreen);

        IsFullscreen = fullscreen;
    }

    private void UpdateControls(string? propertyName)
    {
        switch (propertyName)
        {
            case nameof(IsFullscreen):
                UpdateFullscreenIcon();
                break;
            case nameof(StatusText):
                UpdateStatus();
                break;
        }
    }

    private void UpdateFullscreenIcon()
    {
        if (_fullscreenButton is null)
            return;

        _fullscreenButton.SetImageResource(
            IsFullscreen ? Resource.Drawable.nt_fullscreen_exit : Resource.Drawable.nt_fullscreen);
    }

    private void UpdateStatus()
    {
        if (_statusText is not null)
            _statusText.Text = StatusText;
    }

    /// <summary>
    /// Native video is composited above the Avalonia canvas, so while the navigation pane is open over
    /// the content the native host is hidden (Avalonia sets the native view to Gone, keeping the player
    /// alive) to let the pane and its scrim render on top of it.
    /// </summary>
    private void OnShellStateChanged(object? sender, EventArgs e) => ApplyOverlayState();

    private void ApplyOverlayState()
    {
        if (_host is not null)
            _host.IsVisible = !_shellState.IsNavigationPaneOpen;
    }

    private void ApplySource()
    {
        if (_player is null)
            return;

        var factory = new RtspMediaSource.Factory();
        factory.SetForceUseRtpTcp(true);
        var source = factory.CreateMediaSource(MediaItem.FromUri(_source.Url));
        _player.SetMediaSource(source);
    }

    private void PollState()
    {
        var player = _player;
        if (player is null)
            return;

        if (player.PlayerError is { } error)
        {
            ReportError(error.Message ?? "ошибка воспроизведения");
            return;
        }

        if (player.IsPlaying)
            ReportPlaying();
        else if (!player.PlayWhenReady)
            ReportPaused();
        else
            ReportConnecting();
    }
}