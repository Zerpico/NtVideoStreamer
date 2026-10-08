using System;
using System.Globalization;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Controls;
using NtStreamer.Client.Core.Models.Playback;

namespace NtStreamer.Client.Browser;

/// <summary>
/// Browser session: drives the "player" JS module (see wwwroot/player.js) and turns its state
/// callbacks into the common session state. The video surface is an HTML element positioned over
/// the Avalonia canvas, so the Avalonia view only reserves space and reports its bounds.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class BrowserPlayerSession : PlayerSessionBase
{
    private readonly PlayerSource _source;
    private int _handle;

    public BrowserPlayerSession(IUiDispatcher dispatcher, PlayerSource source) : base(dispatcher)
    {
        _source = source;
        _handle = Create(OnState);
    }

    public override bool UsesPlatformFullscreen => true;

    protected override Control CreateView()
    {
        return new BrowserPlayerSurface(this);
    }

    /// <summary>Opens the WebSocket and applies the initial volume/mute; called right after construction.</summary>
    internal void Start()
    {
        Open(_handle, _source.Url);
        SetVolume(_handle, Volume);
        SetMuted(_handle, IsMuted);
    }

    /// <summary>Reports the control rect (DIP) to JS so the video follows layout, scroll and resize.</summary>
    internal void UpdateBounds(Visual view)
    {
        if (TopLevel.GetTopLevel(view) is not { } top)
        {
            return;
        }

        if (view.TranslatePoint(default, top) is not { } origin)
        {
            return;
        }

        SetBounds(_handle, origin.X, origin.Y, view.Bounds.Width, view.Bounds.Height);
    }

    protected override void OnPlay()
    {
        Play(_handle);
    }

    protected override void OnPause()
    {
        Pause(_handle);
    }

    protected override void OnReconnect()
    {
        ReportConnecting();
        Reconnect(_handle, _source.Url);
    }

    protected override void OnClose()
    {
        // Leaving the page while fullscreen must also leave the browser fullscreen mode.
        if (IsFullscreen)
        {
            ToggleFullscreen(_handle);
        }

        Close(_handle);
    }

    protected override void OnVolumeChanged(double volume)
    {
        SetVolume(_handle, volume);
    }

    protected override void OnMuteChanged(bool muted)
    {
        SetMuted(_handle, muted);
    }

    protected override void OnToggleFullscreen()
    {
        ToggleFullscreen(_handle);
    }

    private void OnState(int handle, string state)
    {
        if (state.StartsWith("fullscreen:", StringComparison.Ordinal))
        {
            var fullscreen = state.EndsWith("true", StringComparison.Ordinal);
            OnUiThread(() => IsFullscreen = fullscreen);
            return;
        }

        if (state.StartsWith("muted:", StringComparison.Ordinal))
        {
            var muted = state.EndsWith("true", StringComparison.Ordinal);
            OnUiThread(() => ReportMuted(muted));
            return;
        }

        if (state.StartsWith("volume:", StringComparison.Ordinal))
        {
            if (double.TryParse(state.AsSpan("volume:".Length), NumberStyles.Float, CultureInfo.InvariantCulture,
                    out var volume))
            {
                OnUiThread(() => ReportVolume(volume));
            }

            return;
        }

        if (state.StartsWith("error:", StringComparison.Ordinal))
        {
            ReportError(state["error:".Length..]);
            return;
        }

        switch (state)
        {
            case "connecting":
                ReportConnecting();
                break;
            case "playing":
                ReportPlaying();
                break;
            case "paused":
                ReportPaused();
                break;
            case "ended":
                ReportEnded();
                break;
        }
    }

    [JSImport("create", "player")]
    private static partial int Create(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.String>>] Action<int, string> onState);

    [JSImport("open", "player")]
    private static partial void Open(int handle, string url);

    [JSImport("setBounds", "player")]
    private static partial void SetBounds(int handle, double x, double y, double width, double height);

    [JSImport("play", "player")]
    private static partial void Play(int handle);

    [JSImport("pause", "player")]
    private static partial void Pause(int handle);

    [JSImport("setVolume", "player")]
    private static partial void SetVolume(int handle, double volume);

    [JSImport("setMuted", "player")]
    private static partial void SetMuted(int handle, bool muted);

    [JSImport("toggleFullscreen", "player")]
    private static partial void ToggleFullscreen(int handle);

    [JSImport("reconnect", "player")]
    private static partial void Reconnect(int handle, string url);

    [JSImport("close", "player")]
    private static partial void Close(int handle);
}
