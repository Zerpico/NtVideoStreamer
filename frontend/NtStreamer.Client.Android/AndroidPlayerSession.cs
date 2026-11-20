using System;
using System.ComponentModel;
using Android.Content;
using Android.Views;
using Android.Widget;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using AndroidX.Media3.ExoPlayer.Source;
using AndroidX.Media3.UI;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using NtStreamer.Client.Android.Playback;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Controls;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui.Services;

namespace NtStreamer.Client.Android;

/// <summary>
/// Android session on top of Media3 ExoPlayer: fMP4 over WebSocket, native video surface, native
/// audio and a native control bar drawn over the video by the PlayerView controller.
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
    private View? _nativeRoot;
    private AndroidPlayerHost? _host;
    private ImageButton? _reconnectButton;
    private ImageButton? _fullscreenButton;
    private TextView? _statusText;
    private Rect? _viewport;
    private (int L, int T, int R, int B)? _appliedClip;

    public AndroidPlayerSession(IUiDispatcher dispatcher, PlayerSource source, ShellOverlayState shellState) :
        base(dispatcher)
    {
        _source = source;
        _shellState = shellState;
        _stateTimer = new DispatcherTimer { Interval = PollInterval };
        _stateTimer.Tick += (_, _) => PollState();

        PropertyChanged += (_, e) => UpdateControls(e.PropertyName);
        _shellState.Changed += OnShellStateChanged;
    }

    protected override Control CreateView()
    {
        var host = new AndroidPlayerHost(this);
        host.EffectiveViewportChanged += OnEffectiveViewportChanged;
        // NativeControlHost repositions the native view only after the frame is rendered, so it lags a
        // frame behind the scroll and draws outside its card. Reposition it as soon as layout is done.
        host.LayoutUpdated += OnHostLayoutUpdated;
        return _host = host;
    }

    /// <summary>Builds the native view tree (PlayerView + our controls); called on the Android main thread.</summary>
    internal View CreateNativeView(Context context)
    {
        LayoutInflater inflater = LayoutInflater.From(context)
                                  ?? throw new InvalidOperationException("LayoutInflater недоступен");
        View root = inflater.Inflate(Resource.Layout.nt_player_view, null)
                    ?? throw new InvalidOperationException("Не удалось создать PlayerView");

        _nativeRoot = root;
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
        {
            _reconnectButton.Click += (_, _) => Reconnect();
        }

        if (_fullscreenButton is not null)
        {
            _fullscreenButton.Click += (_, _) => ToggleFullscreen();
        }

        UpdateFullscreenIcon();
        UpdateStatus();
        UpdateNativeClip();

        return root;
    }

    /// <summary>Creates and starts ExoPlayer once the native surface exists; re-attaches on re-host.</summary>
    internal void AttachPlayer(Context context)
    {
        if (_player is null)
        {
            IExoPlayer player = new ExoPlayerBuilder(context).Build()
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
        {
            _playerView.Player = _player;
        }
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
        if (_host is not null)
        {
            _host.EffectiveViewportChanged -= OnEffectiveViewportChanged;
            _host.LayoutUpdated -= OnHostLayoutUpdated;
        }

        _stateTimer.Stop();
        if (_playerView is not null)
        {
            _playerView.Player = null;
        }

        _player?.Release();
        _player = null;

        // Clear immersive fullscreen so the next page is not stuck without system bars.
        MainActivity? activity = MainActivity.Current;
        if (IsFullscreen && activity?.Window is { } window)
        {
            window.ClearFlags(WindowManagerFlags.Fullscreen);
        }

        IsFullscreen = false;
    }

    protected override void OnToggleFullscreen()
    {
        MainActivity? activity = MainActivity.Current;
        if (activity?.Window is not { } window)
        {
            return;
        }

        var fullscreen = !IsFullscreen;
        if (fullscreen)
        {
            window.AddFlags(WindowManagerFlags.Fullscreen);
        }
        else
        {
            window.ClearFlags(WindowManagerFlags.Fullscreen);
        }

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
        {
            return;
        }

        _fullscreenButton.SetImageResource(
            IsFullscreen ? Resource.Drawable.nt_fullscreen_exit : Resource.Drawable.nt_fullscreen);
    }

    private void UpdateStatus()
    {
        if (_statusText is not null)
        {
            _statusText.Text = StatusText;
        }
    }

    /// <summary>
    /// The native video is composited above the Avalonia canvas and is not clipped by the scroll
    /// viewer, so it would draw over the header/pane while the card scrolls. The native root is
    /// transparent and the PlayerView uses a TextureView, so clamping the root's clip bounds to the
    /// effective viewport crops the video exactly the way the surrounding Avalonia content is cropped.
    /// Audio keeps playing; only the drawn portion changes.
    /// </summary>
    private void OnShellStateChanged(object? sender, EventArgs e)
    {
        UpdateNativeClip();
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        _viewport = e.EffectiveViewport;
        UpdateNativeClip();
    }

    // Repositions the native view inside the current layout pass (transforms are up to date) instead
    // of letting NativeControlHost do it at AfterRender, which would trail the scroll by one frame.
    private void OnHostLayoutUpdated(object? sender, EventArgs e)
    {
        _host?.TryUpdateNativeControlPosition();
    }

    private void UpdateNativeClip()
    {
        View? root = _nativeRoot;
        if (root is null)
        {
            return;
        }

        (int L, int T, int R, int B)? clip = ComputeClipBounds();
        if (clip == _appliedClip)
        {
            return;
        }

        _appliedClip = clip;
        root.ClipBounds = clip is { } c ? new global::Android.Graphics.Rect(c.L, c.T, c.R, c.B) : null;
    }

    private (int L, int T, int R, int B)? ComputeClipBounds()
    {
        // Avalonia overlays (navigation pane, dialogs, notifications) draw below the native video:
        // clip the video away entirely while any of them is open.
        if (_shellState.IsOverlayOpen)
        {
            return (0, 0, 0, 0);
        }

        // Unknown viewport (not yet laid out, or fullscreen without a clipping ancestor): no clip.
        if (_viewport is not { } viewport || _host is null)
        {
            return null;
        }

        Size size = _host.Bounds.Size;
        var left = Math.Max(0, (int)Math.Floor(viewport.X));
        var top = Math.Max(0, (int)Math.Floor(viewport.Y));
        var right = Math.Min((int)Math.Ceiling(size.Width), (int)Math.Ceiling(viewport.Right));
        var bottom = Math.Min((int)Math.Ceiling(size.Height), (int)Math.Ceiling(viewport.Bottom));

        if (right <= left || bottom <= top)
        {
            return (0, 0, 0, 0);
        }

        // Fully visible: no clip needed.
        if (left <= 0 && top <= 0 && right >= size.Width && bottom >= size.Height)
        {
            return null;
        }

        return (left, top, right, bottom);
    }

    private void ApplySource()
    {
        if (_player is null)
        {
            return;
        }

        var factory = new ProgressiveMediaSource.Factory(new WebSocketDataSourceFactory(_source.Url));
        IMediaSource? source = factory.CreateMediaSource(MediaItem.FromUri(_source.Url));
        _player.SetMediaSource(source);
    }

    private void PollState()
    {
        IExoPlayer? player = _player;
        if (player is null)
        {
            return;
        }

        if (player.PlayerError is { } error)
        {
            ReportError(error.Message ?? "ошибка воспроизведения");
            return;
        }

        if (player.IsPlaying)
        {
            ReportPlaying();
        }
        else if (!player.PlayWhenReady)
        {
            ReportPaused();
        }
        else
        {
            ReportConnecting();
        }
    }
}
