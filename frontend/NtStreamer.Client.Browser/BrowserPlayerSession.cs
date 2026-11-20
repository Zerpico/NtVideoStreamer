using System;
using System.Globalization;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui.Controls;

namespace NtStreamer.Client.Browser;

/// <summary>
/// Drives the "player" JS module, walks the playback plan and reports media availability back to
/// the common session state. The HTML video is positioned over the Avalonia canvas by player.js.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed partial class BrowserPlayerSession : PlayerSessionBase
{
    private static readonly TimeSpan[] ReconnectDelays =
    [
        TimeSpan.Zero,
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(3)
    ];

    private readonly PlaybackPlan _plan;
    private readonly ShellOverlayState _shellState;
    private readonly int _handle;

    private int _candidateIndex = -1;
    private int _reconnectAttempts;
    private bool _closed;
    private bool _reconnectScheduled;
    private string? _lastFailure;
    private PlaybackCandidate? _candidate;

    // LayoutUpdated приходит часто; повторный JS-вызов с теми же координатами не нужен.
    private double _lastX = double.NaN;
    private double _lastY = double.NaN;
    private double _lastWidth = double.NaN;
    private double _lastHeight = double.NaN;

    public BrowserPlayerSession(IUiDispatcher dispatcher, ShellOverlayState shellState, PlaybackPlan plan) :
        base(dispatcher)
    {
        _plan = plan;
        _shellState = shellState;
        _handle = Create(OnState);
        _shellState.Changed += OnShellStateChanged;
    }

    public override bool UsesPlatformFullscreen => true;

    protected override Control CreateView()
    {
        return new BrowserPlayerSurface(this);
    }

    internal void Start()
    {
        if (_plan.IsEmpty)
        {
            Fail("Сервер не предлагает способов воспроизведения");
            return;
        }

        _candidateIndex = 0;
        StartCurrentCandidate();
    }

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

        double width = view.Bounds.Width;
        double height = view.Bounds.Height;
        if (width <= 0 || height <= 0)
            return;

        if (Math.Abs(origin.X - _lastX) < 0.5 &&
            Math.Abs(origin.Y - _lastY) < 0.5 &&
            Math.Abs(width - _lastWidth) < 0.5 &&
            Math.Abs(height - _lastHeight) < 0.5)
        {
            return;
        }

        _lastX = origin.X;
        _lastY = origin.Y;
        _lastWidth = width;
        _lastHeight = height;
        SetBounds(_handle, origin.X, origin.Y, width, height);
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
        if (_closed)
        {
            return;
        }

        _candidateIndex = 0;
        _reconnectAttempts = 0;
        _reconnectScheduled = false;
        StartCurrentCandidate();
    }

    protected override void OnClose()
    {
        _closed = true;
        _shellState.Changed -= OnShellStateChanged;

        if (IsFullscreen)
        {
            ToggleFullscreen(_handle);
        }

        Close(_handle);
    }

    private void OnShellStateChanged(object? sender, EventArgs e)
    {
        SetVisible(_handle, !_shellState.IsOverlayOpen);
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

    private void StartCurrentCandidate()
    {
        if (_closed || _candidateIndex < 0 || _candidateIndex >= _plan.Candidates.Count)
        {
            return;
        }

        _candidate = _plan.Candidates[_candidateIndex];
        _lastFailure = null;
        ReportConnecting();
        Open(_handle, _candidate.Url);
        SetVolume(_handle, Volume);
        SetMuted(_handle, IsMuted);
        SetMediaStatus(_handle, "");
        SetAudioState(_handle, false, false);
        SetVideoState(_handle, false, "");
        SetVisible(_handle, !_shellState.IsOverlayOpen);
    }

    private void AdvanceCandidate()
    {
        if (_closed)
        {
            return;
        }

        _reconnectAttempts = 0;
        _reconnectScheduled = false;
        _candidateIndex++;

        if (_candidateIndex >= _plan.Candidates.Count)
        {
            Fail(string.IsNullOrWhiteSpace(_lastFailure) ? "Кодек не поддерживается" : _lastFailure);
            return;
        }

        StartCurrentCandidate();
    }

    private void ScheduleReconnect()
    {
        if (_closed || _reconnectScheduled)
        {
            return;
        }

        if (_reconnectAttempts >= ReconnectDelays.Length)
        {
            Fail("Не удалось подключиться к потоку");
            return;
        }

        TimeSpan delay = ReconnectDelays[_reconnectAttempts++];
        _reconnectScheduled = true;
        _ = ReconnectAfterDelayAsync(delay);
    }

    private async Task ReconnectAfterDelayAsync(TimeSpan delay)
    {
        try
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay);
            }

            if (_closed)
            {
                return;
            }

            OnUiThread(StartCurrentCandidate);
        }
        catch (Exception exception)
        {
            // Задача запускается без await: без перехвата исключение станет unobserved,
            // а _reconnectScheduled навсегда останется true.
            System.Diagnostics.Trace.TraceError($"Browser reconnect failed: {exception}");

            try
            {
                OnUiThread(() => Fail("Не удалось переподключиться к потоку"));
            }
            catch (Exception failException)
            {
                System.Diagnostics.Trace.TraceError($"Browser reconnect reporting failed: {failException}");
            }
        }
        finally
        {
            _reconnectScheduled = false;
        }
    }

    private void Fail(string message)
    {
        ReportUnsupported(message);
        SetMediaStatus(_handle, "");
        SetAudioState(_handle, false, _plan.ChannelHasAudio);
        SetVideoState(_handle, false, "");
        SetError(_handle, message);
    }

    private void OnState(int handle, string state)
    {
        if (state == "closed")
        {
            OnUiThread(ScheduleReconnect);
            return;
        }

        if (state.StartsWith("ready:", StringComparison.Ordinal))
        {
            var payload = state["ready:".Length..];
            OnUiThread(() => ApplyReady(payload));
            return;
        }

        if (state.StartsWith("serverUnsupported:", StringComparison.Ordinal) ||
            state.StartsWith("clientUnsupported:", StringComparison.Ordinal) ||
            state.StartsWith("decoderError:", StringComparison.Ordinal))
        {
            _lastFailure = state[(state.IndexOf(':') + 1)..];
            OnUiThread(AdvanceCandidate);
            return;
        }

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
            OnUiThread(ScheduleReconnect);
            return;
        }

        switch (state)
        {
            case "connecting":
                ReportConnecting();
                break;
            case "playing":
                _reconnectAttempts = 0;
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

    private void ApplyReady(string payload)
    {
        if (_candidate is null)
        {
            return;
        }

        string? mime;
        try
        {
            using var document = JsonDocument.Parse(payload);
            mime = document.RootElement.TryGetProperty("mime", out var value) ? value.GetString() : null;
        }
        catch (JsonException)
        {
            return;
        }

        var hasCodecs = mime?.Contains("codecs=", StringComparison.OrdinalIgnoreCase) == true;
        var hasVideo = hasCodecs ? MimeHasVideo(mime) : _candidate.HasVideo;
        var hasAudio = hasCodecs ? MimeHasAudio(mime) : _candidate.HasAudio;

        var audioOnly = !hasVideo && hasAudio;
        var videoUnsupported = _plan.ChannelHasVideo && !hasVideo;
        var audioUnsupported = _plan.ChannelHasAudio && !hasAudio;

        ReportMedia(hasVideo, hasAudio, videoUnsupported, audioUnsupported);

        SetMediaStatus(
            _handle,
            audioOnly
                ? ""
                : MediaStatus(hasVideo, hasAudio, _plan.ChannelHasVideo, _plan.ChannelHasAudio));
        SetAudioState(_handle, hasAudio, audioUnsupported);
        SetVideoState(_handle, audioOnly, videoUnsupported
            ? _plan.ChannelVideoCodec is { } codec
                ? $"Видео ({SourceConfigDisplay.GetCodecLabel(codec)}) не поддерживается"
                : "Видео не поддерживается"
            : "В канале нет видео");
        _reconnectAttempts = 0;
        ReportConnecting();
    }

    private static string MediaStatus(
        bool hasVideo, bool hasAudio, bool optionHasVideo, bool optionHasAudio)
    {
        var videoMissing = optionHasVideo && !hasVideo;
        var audioMissing = optionHasAudio && !hasAudio;

        return videoMissing && audioMissing
            ? "Кодек не поддерживается"
            : videoMissing
                ? "Видео не поддерживается"
                : audioMissing
                    ? "Звук не поддерживается"
                    : "";
    }

    private static bool MimeHasVideo(string? mime) => mime is not null &&
        Regex.IsMatch(mime, "(avc1|avc3|hev1|hvc1|vp8|vp9|vp09|av01)", RegexOptions.IgnoreCase);

    private static bool MimeHasAudio(string? mime) => mime is not null &&
        Regex.IsMatch(mime, "(mp4a|opus|vorbis|ac-3|ec-3|flac|mp3)", RegexOptions.IgnoreCase);

    [JSImport("create", "player")]
    private static partial int Create(
        [JSMarshalAs<JSType.Function<JSType.Number, JSType.String>>] Action<int, string> onState);

    [JSImport("open", "player")]
    private static partial void Open(int handle, string url);

    [JSImport("setBounds", "player")]
    private static partial void SetBounds(int handle, double x, double y, double width, double height);

    [JSImport("setVisible", "player")]
    private static partial void SetVisible(int handle, bool visible);

    [JSImport("setMediaStatus", "player")]
    private static partial void SetMediaStatus(int handle, string text);

    [JSImport("setAudioState", "player")]
    private static partial void SetAudioState(int handle, bool available, bool unsupported);

    [JSImport("setVideoState", "player")]
    private static partial void SetVideoState(int handle, bool audioOnly, string caption);

    [JSImport("setError", "player")]
    private static partial void SetError(int handle, string message);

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

    [JSImport("close", "player")]
    private static partial void Close(int handle);
}
