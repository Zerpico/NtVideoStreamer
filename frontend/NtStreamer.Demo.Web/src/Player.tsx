import { useEffect, useRef, useState } from 'react';
import { Button } from '@fluentui/react-components';
import { Speaker2Regular, SpeakerMuteRegular, FullScreenMaximizeRegular, FullScreenMinimizeRegular, ArrowClockwiseRegular, PlayRegular } from '@fluentui/react-icons';
import { channelUrl, get, type PlaybackOption } from './api';
import { playbackCandidates, type Candidate } from './playback';

// Лид буфера выравниваем скоростью воспроизведения: обе дорожки идут одним SourceBuffer,
// поэтому синхронны, а декодер и таймлайн не рвутся. Пороги разнесены шире, чем фрагмент
// (300 мс) и с выдержкой: иначе скорость клацает на каждом фрагменте, и это слышно.
// Жёсткий seek - только когда позиция вышла за буфер или лид вырос непомерно.
const TARGET_LEAD = 0.8;
const MAX_LEAD = 8;
const RATE_DWELL_MS = 3000;
const MAX_QUEUE_BYTES = 32 << 20;
const MAX_RETRIES = 3;

export function Player({ path }: { path: string }) {
  const video = useRef<HTMLVideoElement>(null);
  const container = useRef<HTMLElement>(null);
  const [status, setStatus] = useState('Подключение');
  const [error, setError] = useState('');
  const [showError, setShowError] = useState(false);
  const [audio, setAudio] = useState<'none' | 'unsupported' | 'available' | 'loading'>('loading');
  const [muted, setMuted] = useState(false);
  const [volume, setVolume] = useState(1);
  const [fullscreen, setFullscreen] = useState(false);
  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    const changed = () => setFullscreen(document.fullscreenElement === container.current);
    document.addEventListener('fullscreenchange', changed);
    return () => document.removeEventListener('fullscreenchange', changed);
  }, []);
  const toggleFullscreen = async () => {
    try {
      if (document.fullscreenElement === container.current) await document.exitFullscreen();
      else await container.current?.requestFullscreen();
    } catch { setError('Полный экран недоступен'); }
  };
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      const target = event.target;
      if (event.repeat || event.ctrlKey || event.altKey || event.metaKey ||
        (target instanceof HTMLElement && (target.isContentEditable || target.closest('input, textarea, select, [role="textbox"]')))) return;
      if (event.code === 'KeyF') {
        event.preventDefault();
        void toggleFullscreen();
      }
    };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, []);
  useEffect(() => {
    const element = video.current!;
    const abort = new AbortController();
    let socket: WebSocket | undefined;
    let source: MediaSource | undefined;
    let buffer: SourceBuffer | undefined;
    let objectUrl: string | undefined;
    let queue: ArrayBuffer[] = [];
    let queueBytes = 0;
    let disposed = false;
    let candidate = 0;
    let option: Candidate | undefined;
    let options: Candidate[] = [];
    let channelHasAudio = false;
    let retries = 0;
    let catchingUp = false;
    let filling = false;
    let rateChangedAt = 0;
    setStatus('Подключение'); setError(''); setShowError(false); setAudio('loading');
    let timeout: ReturnType<typeof setTimeout>;
    const debug = (...args: unknown[]) => console.debug('[mse]', ...args);
    const release = () => {
      clearTimeout(timeout);
      if (socket) { socket.onclose = null; socket.onerror = null; socket.onmessage = null; socket.close(); }
      socket = undefined; buffer = undefined; source = undefined; queue = []; queueBytes = 0;
      catchingUp = false; filling = false; rateChangedAt = 0;
      element.playbackRate = 1;
      element.pause(); element.removeAttribute('src'); element.load();
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      objectUrl = undefined;
    };
    const syncClock = () => {
      if (disposed || !buffer || !buffer.buffered.length) return;
      const start = buffer.buffered.start(0);
      const end = buffer.buffered.end(buffer.buffered.length - 1);
      // Пока ничего не отыграно, прыжок к live-краю безопасен: реплей GOP не успевает
      // показаться. Это же поведение возвращает быстрый старт после переподключения.
      if (!element.played.length && end - start >= TARGET_LEAD) {
        debug('attach snap', { start, end });
        element.currentTime = Math.max(start, end - TARGET_LEAD);
        return;
      }
      if (element.currentTime < start - 0.05 || element.currentTime > end) {
        debug('resync', { start, end, currentTime: element.currentTime });
        element.currentTime = start;
        return;
      }
      if (element.paused) return;
      const lead = end - element.currentTime;
      if (lead > MAX_LEAD) {
        debug('resync, lead too high', lead.toFixed(2));
        element.currentTime = Math.max(start, end - TARGET_LEAD);
        return;
      }
      if (performance.now() - rateChangedAt < RATE_DWELL_MS) return;
      catchingUp = catchingUp ? lead > 1.6 : lead > 3;
      filling = filling ? lead < 0.5 : lead < 0.2;
      const rate = lead > 6 ? 1.08 : catchingUp ? 1.03 : filling ? 0.97 : 1;
      if (Math.abs(element.playbackRate - rate) > 0.001) {
        element.playbackRate = rate;
        rateChangedAt = performance.now();
        debug('rate', rate, 'lead', lead.toFixed(2));
      }
    };
    const fail = (message: string, permanent = false) => {
      if (disposed) return;
      release();
      if (!permanent && retries < MAX_RETRIES) {
        retries++;
        setStatus('Переподключение');
        timeout = setTimeout(() => connect(false), 400 * retries);
        return;
      }
      retries = 0;
      if (candidate < options.length) { connect(true); return; }
      setStatus('Ошибка'); setError(message);
    };
    const flush = () => {
      if (disposed || !buffer || buffer.updating || source?.readyState !== 'open') return;
      try {
        if (buffer.buffered.length) {
          const start = buffer.buffered.start(0);
          if (element.currentTime - start > 15) { buffer.remove(start, element.currentTime - 5); return; }
        }
        const next = queue[0];
        if (!next) return;
        buffer.appendBuffer(next);
        queue.shift();
        queueBytes = Math.max(0, queueBytes - next.byteLength);
      } catch (error) {
        // Квота буфера - не ошибка декодирования: освобождаем уже проигранное и повторяем.
        if (error instanceof DOMException && error.name === 'QuotaExceededError' && buffer.buffered.length) {
          const start = buffer.buffered.start(0);
          const end = buffer.buffered.end(buffer.buffered.length - 1);
          const removeEnd = Math.min(end, Math.max(start + 1, element.currentTime - 2));
          debug('quota, removing', { start, removeEnd });
          if (removeEnd > start) { buffer.remove(start, removeEnd); return; }
        }
        fail('Не удалось декодировать поток', true);
      }
    };
    const connect = (next: boolean) => {
      setStatus(next ? 'Подключение' : 'Переподключение'); setError('');
      if (next) option = options[candidate++];
      if (!option) { setStatus('Ошибка'); setError('Нет поддерживаемых треков'); return; }
      debug(next ? 'connect' : 'retry', option.path, 'attempt', retries);
      setAudio(!channelHasAudio ? 'none' : option.hasAudio ? 'available' : 'unsupported');
      // Always use this origin, including the Vite WebSocket proxy in development.
      const url = new URL(option.path, window.location.origin);
      url.host = window.location.host; url.protocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
      const current = new WebSocket(url); socket = current;
      current.binaryType = 'arraybuffer';
      timeout = setTimeout(() => fail('Сервер не отвечает на запрос потока'), retries ? 8000 : 15000);
      current.onmessage = event => {
        if (disposed || socket !== current) return;
        if (typeof event.data !== 'string') {
          const data = event.data as ArrayBuffer;
          queue.push(data); queueBytes += data.byteLength;
          if (queueBytes > MAX_QUEUE_BYTES) { fail('Поток поступает быстрее, чем браузер его обрабатывает'); return; }
          flush(); return;
        }
        try {
          const message = JSON.parse(event.data) as { type: string; mime?: string; reason?: string };
          if (message.type === 'unsupported') { fail(message.reason ?? 'Формат потока не поддерживается', true); return; }
          if (message.type !== 'ready' || source) return;
          if (!message.mime || typeof MediaSource === 'undefined' || !MediaSource.isTypeSupported(message.mime)) {
            fail('Браузер не поддерживает кодеки этого потока', true); return;
          }
          clearTimeout(timeout);
          retries = 0;
          const mime = message.mime;
          const media = new MediaSource(); source = media;
          objectUrl = URL.createObjectURL(media); element.src = objectUrl;
          media.addEventListener('sourceopen', () => {
            if (disposed || source !== media) return;
            try {
              buffer = media.addSourceBuffer(mime);
              buffer.addEventListener('error', () => { if (source === media) fail('Ошибка декодирования', true); });
              buffer.addEventListener('updateend', () => { syncClock(); flush(); });
              flush();
              void element.play().catch(() => { if (source === media) setStatus('Нажмите ▶'); });
            } catch { fail('Не удалось открыть поток', true); }
          }, { once: true });
        } catch { fail('Некорректный ответ сервера', true); }
      };
      current.onerror = () => { if (socket === current) fail('Ошибка подключения к потоку'); };
      current.onclose = event => {
        if (socket !== current) return;
        debug('close', event.code, event.reason || 'no reason');
        fail('Поток отключён');
      };
    };
    element.addEventListener('timeupdate', syncClock);
    void get<{ options: PlaybackOption[] }>(`${channelUrl(path)}/playback`, abort.signal)
      .then(result => {
        if (disposed) return;
        channelHasAudio = result.options.some(option => option.tracks?.some(track => track.mediaType === 'audio'));
        options = playbackCandidates(result.options);
        if (!options.length) { setStatus('Ошибка'); setError('Нет поддерживаемых треков'); setAudio(channelHasAudio ? 'unsupported' : 'none'); }
        else connect(true);
      }).catch(() => { if (!disposed) { setStatus('Ошибка'); setError('Не удалось получить параметры воспроизведения'); } });
    return () => { disposed = true; element.removeEventListener('timeupdate', syncClock); abort.abort(); release(); };
  }, [path, attempt]);
  return <section className="player" ref={container}>
    <video ref={video} autoPlay muted={muted} playsInline onPlaying={() => { setStatus('В эфире'); setError(''); }} onVolumeChange={() => { if (video.current) { setMuted(video.current.muted); setVolume(video.current.volume); } }} />
    <div className="player-controls">
      <button className={`playback-state ${status === 'В эфире' ? 'live' : status === 'Подключение' ? 'connecting' : ''} ${error || status === 'Ошибка' ? 'failed' : ''}`} aria-label={error ? `${status}: подробнее` : status} aria-expanded={error ? showError : undefined} aria-controls={error ? 'playback-error' : undefined} onClick={() => { if (error) setShowError(value => !value); }}><span className="dot" />{status}</button>
      {status === 'Нажмите ▶' && <Button appearance="subtle" icon={<PlayRegular />} aria-label="Воспроизвести" onClick={() => { void video.current?.play().catch(() => setError('Воспроизведение заблокировано браузером')); }} />}
      <span className="audio-note">{audio === 'none' ? 'Нет аудио' : audio === 'unsupported' ? 'Аудио не поддерживается' : ''}</span>
      <div className="player-actions">
        {audio === 'available' && <>
          <Button appearance="subtle" icon={muted || volume === 0 ? <SpeakerMuteRegular /> : <Speaker2Regular />} aria-label={muted ? 'Включить звук' : 'Выключить звук'} onClick={() => { if (video.current) video.current.muted = !video.current.muted; }} />
          <input className="player-volume" aria-label="Громкость" type="range" min="0" max="1" step="0.01" value={volume} onChange={event => { if (video.current) { video.current.volume = Number(event.target.value); video.current.muted = false; } }} />
        </>}
        <Button appearance="subtle" icon={<ArrowClockwiseRegular />} aria-label="Переподключить" title="Переподключить" onClick={() => setAttempt(n => n + 1)} />
        <Button appearance="subtle" icon={fullscreen ? <FullScreenMinimizeRegular /> : <FullScreenMaximizeRegular />} aria-label={fullscreen ? 'Выйти из полного экрана' : 'Полный экран'} aria-keyshortcuts="f" title={fullscreen ? 'Выйти из полного экрана (F)' : 'Полный экран (F)'} onClick={() => void toggleFullscreen()} />
      </div>
    </div>
    {error && showError && <div id="playback-error" className="playback-error" role="status">{error}</div>}
  </section>;
}
