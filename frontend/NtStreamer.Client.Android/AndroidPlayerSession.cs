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
    private readonly DispatcherTimer _stateTimer;

    private IExoPlayer? _player;
    private PlayerView? _playerView;
    private ImageButton? _muteButton;
    private SeekBar? _volumeBar;
    private ImageButton? _reconnectButton;
    private ImageButton? _fullscreenButton;
    private TextView? _statusText;

    public AndroidPlayerSession(IUiDispatcher dispatcher, PlayerSource source) : base(dispatcher)
    {
        _source = source;
        _stateTimer = new DispatcherTimer { Interval = PollInterval };
        _stateTimer.Tick += (_, _) => PollState();

        PropertyChanged += (_, e) => UpdateControls(e.PropertyName);
    }

    protected override Control CreateView() => new AndroidPlayerHost(this);

    /// <summary>Builds the native view tree (PlayerView + our controls); called on the Android main thread.</summary>
    internal View CreateNativeView(Context context)
    {
        var inflater = LayoutInflater.From(context)
                       ?? throw new InvalidOperationException("LayoutInflater недоступен");
        var root = inflater.Inflate(Resource.Layout.nt_player_view, null)
                   ?? throw new InvalidOperationException("Не удалось создать PlayerView");

        _playerView = root.FindViewById<PlayerView>(Resource.Id.nt_player_view);
        _muteButton = root.FindViewById<ImageButton>(Resource.Id.nt_mute);
        _volumeBar = root.FindViewById<SeekBar>(Resource.Id.nt_volume);
        _reconnectButton = root.FindViewById<ImageButton>(Resource.Id.nt_reconnect);
        _fullscreenButton = root.FindViewById<ImageButton>(Resource.Id.nt_fullscreen);
        _statusText = root.FindViewById<TextView>(Resource.Id.nt_status);

        if (_playerView is not null)
        {
            _playerView.Player = _player;
            _playerView.ControllerShowTimeoutMs = 3000;
            // Media3's own fullscreen buttons stay hidden (no listener set); ours below owns fullscreen.
        }

        if (_muteButton is not null)
            _muteButton.Click += (_, _) => ToggleMute();
        if (_reconnectButton is not null)
            _reconnectButton.Click += (_, _) => Reconnect();
        if (_fullscreenButton is not null)
            _fullscreenButton.Click += (_, _) => ToggleFullscreen();
        if (_volumeBar is not null)
            _volumeBar.ProgressChanged += OnVolumeProgressChanged;

        UpdateMuteIcon();
        UpdateVolumeBar();
        UpdateFullscreenIcon();
        UpdateStatus();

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

    protected override void OnVolumeChanged(double volume)
    {
        if (_player is not null)
            _player.Volume = (float)volume;
    }

    protected override void OnMuteChanged(bool muted)
    {
        if (_player is not null)
            _player.Volume = muted ? 0f : (float)Volume;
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

    private void OnVolumeProgressChanged(object? sender, SeekBar.ProgressChangedEventArgs e)
    {
        if (!e.FromUser)
            return;

        if (IsMuted && e.Progress > 0)
            IsMuted = false;

        Volume = e.Progress / 100.0;
    }

    private void UpdateControls(string? propertyName)
    {
        switch (propertyName)
        {
            case nameof(IsMuted):
                UpdateMuteIcon();
                break;
            case nameof(Volume):
                UpdateVolumeBar();
                break;
            case nameof(IsFullscreen):
                UpdateFullscreenIcon();
                break;
            case nameof(StatusText):
                UpdateStatus();
                break;
        }
    }

    private void UpdateMuteIcon()
    {
        if (_muteButton is null)
            return;

        _muteButton.SetImageResource(IsMuted ? Resource.Drawable.nt_mute : Resource.Drawable.nt_volume);
    }

    private void UpdateVolumeBar()
    {
        if (_volumeBar is null)
            return;

        var progress = (int)Math.Round(Volume * 100);
        if (_volumeBar.Progress != progress)
            _volumeBar.Progress = progress;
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