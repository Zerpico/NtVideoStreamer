using Microsoft.JSInterop;
using NtStreamer.Frontend.Shared.Helpers;
using NtStreamer.SDK;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Frontend.Shared.Services;

/// <summary>
/// Оркестратор MSE-воспроизведения канала: запрашивает способы доставки, выбирает
/// играемый поднабор треков, подключает/переключает кандидаты и обрабатывает колбэки JS.
///
/// Не знает о разметке: изменения транслирует через <see cref="Changed"/>, а фатальные
/// ошибки инициализации — через <see cref="Error"/>. Компонент <c>MsePlayer</c> остаётся
/// тонким — только разметка и проброс событий.
/// </summary>
public sealed class MsePlaybackSession : IAsyncDisposable
{
    private readonly INtStreamerClient _client;
    private readonly StreamUrlBuilder _streamUrls;

    public MsePlaybackSession(INtStreamerClient client, StreamUrlBuilder streamUrls)
    {
        _client = client;
        _streamUrls = streamUrls;
    }

    /// <summary>Состояние/набор треков потока изменились — компоненту нужно перерисоваться.</summary>
    public event Action? Changed;

    /// <summary>Фатальная ошибка инициализации (пробрасывается в <c>OnError</c> компонента).</summary>
    public event Func<string, Task>? Error;

    public string ConnectionState { get; private set; } = "connecting";
    public string? ErrorMessage { get; private set; }
    public bool AudioOnly { get; private set; }
    public bool VideoOnly { get; private set; }
    public bool PlaybackUnsupported { get; private set; }
    public string? UnsupportedReason { get; private set; }
    public IReadOnlyList<string> UnsupportedCodecs { get; private set; } = Array.Empty<string>();

    public string UnsupportedText
    {
        get
        {
            if (!string.IsNullOrEmpty(UnsupportedReason))
                return UnsupportedReason!;
            if (UnsupportedCodecs.Count > 0)
                return $"Браузер не поддерживает воспроизведение: {string.Join(", ", UnsupportedCodecs)}";
            return "Кодек не поддерживается для воспроизведения в браузере";
        }
    }

    // ── инфраструктура ──

    private IJSObjectReference? _js;
    private DotNetObjectReference<MsePlaybackSession>? _selfRef;
    private string _videoElementId = string.Empty;
    private string _channelPath = string.Empty;
    private string _tracksSignature = string.Empty;

    // ── воспроизведение ──

    private IReadOnlyList<PlaybackCandidate> _candidates = Array.Empty<PlaybackCandidate>();
    private int _candidateIndex;
    private PlaybackCandidate? _currentCandidate;
    private long _generation;
    private bool _initialized;

    /// <summary>Тот же ли это поток (канал + набор кодеков) — иначе нужен перезапуск.</summary>
    public bool Matches(string channelPath, string tracksSignature) =>
        _channelPath == channelPath && _tracksSignature == tracksSignature;

    public async Task StartAsync(
        IJSObjectReference js, string videoElementId, string channelPath, string tracksSignature)
    {
        _js = js;
        _videoElementId = videoElementId;
        _channelPath = channelPath;
        _tracksSignature = tracksSignature;

        ResetState();

        try
        {
            // Спрашиваем сервер, какими способами он умеет отдать канал и с какими треками.
            // Клиент сам выбирает поднабор, который умеет играть, — в приоритете вариант с видео.
            var options = await _client.GetPlaybackOptionsAsync(channelPath);
            _candidates = PlaybackCandidateSelector.Build(options?.Options);

            if (_candidates.Count == 0)
            {
                PlaybackUnsupported = true;
                UnsupportedReason = "Сервер не предлагает способов воспроизведения этого канала в браузере";
                Notify();
                return;
            }

            // Пробуем MIME каждого варианта через isTypeSupported: неподдерживаемое аудио
            // отбрасывается, видео сохраняется; ошибка — только если не играется ничего.
            _candidateIndex = await SelectFirstPlayableCandidateAsync();
            if (_candidateIndex < 0)
            {
                PlaybackUnsupported = true;
                UnsupportedReason = null;
                Notify();
                return;
            }

            await StartCurrentCandidateAsync();
        }
        catch (Exception ex)
        {
            ConnectionState = "failed";
            ErrorMessage = $"Ошибка подключения: {ex.Message}";
            if (Error is not null)
                await Error(ErrorMessage);
            Notify();
        }
    }

    public async Task StopAsync()
    {
        if (_initialized && _js is not null)
        {
            try { await _js.InvokeVoidAsync("stop", _videoElementId); }
            catch { /* уже остановлен/уничтожен */ }
        }

        _selfRef?.Dispose();
        _selfRef = null;
        _initialized = false;
    }

    public async Task ReconnectAsync()
    {
        await StopAsync();
        await StartAsync(_js!, _videoElementId, _channelPath, _tracksSignature);
    }

    public async Task SetMutedAsync(bool muted)
    {
        if (_js is not null)
            await _js.InvokeVoidAsync("setMuted", _videoElementId, muted);
    }

    public async Task RequestFullscreenAsync()
    {
        if (_js is not null)
            await _js.InvokeVoidAsync("requestFullscreen", _videoElementId);
    }

    private void ResetState()
    {
        ConnectionState = "connecting";
        ErrorMessage = null;
        AudioOnly = false;
        VideoOnly = false;
        PlaybackUnsupported = false;
        UnsupportedReason = null;
        UnsupportedCodecs = Array.Empty<string>();
        _currentCandidate = null;
        _candidateIndex = 0;
    }

    private async Task<int> SelectFirstPlayableCandidateAsync()
    {
        var unknownHint = -1;
        for (var i = 0; i < _candidates.Count; i++)
        {
            var hint = _candidates[i].MimeHint;
            if (hint is null)
            {
                unknownHint = unknownHint < 0 ? i : unknownHint;
                continue;
            }

            if (await _js!.InvokeAsync<bool>("isTypeSupported", hint))
                return i;
        }

        return unknownHint;
    }

    private async Task StartCurrentCandidateAsync()
    {
        if (_initialized || _js is null || _candidateIndex < 0 || _candidateIndex >= _candidates.Count)
            return;

        _currentCandidate = _candidates[_candidateIndex];
        VideoOnly = _currentCandidate.HasVideo && !_currentCandidate.HasAudio;
        _selfRef ??= DotNetObjectReference.Create(this);

        // Новое поколение потока: колбэки от предыдущего запуска будут проигнорированы.
        var generation = ++_generation;

        // Путь из /playback + выбранный набор треков + сетевые точки входа → абсолютный ws-адрес.
        var wsUrl = AppendTracks(await _streamUrls.BuildAbsoluteAsync(_currentCandidate.Option), _currentCandidate);

        await _js.InvokeVoidAsync("start", _videoElementId, wsUrl, _selfRef, generation);

        _initialized = true;
        Notify();
    }

    private static string AppendTracks(string url, PlaybackCandidate candidate)
    {
        if (candidate.TrackIndices.Count == 0)
            return url;

        var separator = url.Contains('?') ? '&' : '?';
        return $"{url}{separator}tracks={Uri.EscapeDataString(candidate.SelectionKey)}";
    }

    /// <summary>
    /// Перейти к следующему варианту (браузер или сервер отверг текущий). Пока варианты не
    /// исчерпаны — переподключаемся; иначе показываем ошибку.
    /// </summary>
    private async Task TryAdvanceCandidateAsync()
    {
        if (_candidateIndex + 1 < _candidates.Count)
        {
            _candidateIndex++;
            PlaybackUnsupported = false;
            UnsupportedReason = null;
            AudioOnly = false;
            VideoOnly = false;
            await StopAsync();
            _currentCandidate = null;
            await StartCurrentCandidateAsync();
            return;
        }

        PlaybackUnsupported = true;
        Notify();
    }

    [JSInvokable]
    public void OnConnectionStateChanged(string state, long generation)
    {
        if (generation != _generation)
            return;

        ConnectionState = state;
        // Успешно переподключились — старое сообщение об ошибке уже неактуально.
        if (state is "connected" or "connecting")
            ErrorMessage = null;
        Notify();
    }

    [JSInvokable]
    public void OnServerError(string message, long generation)
    {
        if (generation != _generation)
            return;

        ErrorMessage = message;
        Notify();
    }

    /// <summary>Сервер не умеет отдать канал в выбранном контейнере/наборе — пробуем следующий вариант.</summary>
    [JSInvokable]
    public async Task OnUnsupported(string reason, string[]? codecs, long generation)
    {
        if (generation != _generation)
            return;

        UnsupportedReason = reason;
        UnsupportedCodecs = codecs ?? Array.Empty<string>();
        await TryAdvanceCandidateAsync();
    }

    /// <summary>Поток валиден, но браузер не умеет играть его MIME — пробуем вариант без него.</summary>
    [JSInvokable]
    public async Task OnBrowserUnsupported(string[]? codecs, long generation)
    {
        if (generation != _generation)
            return;

        UnsupportedReason = null;
        UnsupportedCodecs = codecs ?? Array.Empty<string>();
        await TryAdvanceCandidateAsync();
    }

    /// <summary>В потоке только аудио — показываем режим «только звук».</summary>
    [JSInvokable]
    public void OnAudioOnly(long generation)
    {
        if (generation != _generation)
            return;

        AudioOnly = true;
        VideoOnly = false;
        Notify();
    }

    private void Notify() => Changed?.Invoke();

    public async ValueTask DisposeAsync()
    {
        if (_initialized && _js is not null)
        {
            try { await _js.InvokeVoidAsync("stop", _videoElementId); }
            catch { /* ignore */ }
        }

        _selfRef?.Dispose();
        _selfRef = null;
        _js = null;
        _initialized = false;
    }
}
