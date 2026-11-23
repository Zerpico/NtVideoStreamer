import { useEffect, useRef, useState } from 'react';
import { Button } from '@fluentui/react-components';
import { Speaker2Regular, SpeakerMuteRegular, FullScreenMaximizeRegular, FullScreenMinimizeRegular, ArrowClockwiseRegular, PlayRegular } from '@fluentui/react-icons';
import { channelUrl, get, type PlaybackOption } from './api';
import { playbackCandidates, type Candidate } from './playback';

export function Player({ path }: { path: string }) {
  const video = useRef<HTMLVideoElement>(null);
  const container = useRef<HTMLElement>(null);
  const [status, setStatus] = useState('Подключение');
  const [error, setError] = useState('');
  const [showError, setShowError] = useState(false);
  const [audio, setAudio] = useState<'none' | 'unsupported' | 'available' | 'loading'>('loading');
  const [muted, setMuted] = useState(true);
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
    let disposed = false;
    let candidate = 0;
    let options: Candidate[] = [];
    let channelHasAudio = false;
    setStatus('Подключение'); setError(''); setShowError(false); setAudio('loading');
    let timeout: ReturnType<typeof setTimeout>;
    const release = () => {
      clearTimeout(timeout);
      if (socket) { socket.onclose = null; socket.onerror = null; socket.onmessage = null; socket.close(); }
      socket = undefined; buffer = undefined; source = undefined; queue = [];
      element.pause(); element.removeAttribute('src'); element.load();
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      objectUrl = undefined;
    };
    const fail = (message: string) => {
      if (disposed) return;
      release();
      if (candidate < options.length) connect();
      else { setStatus('Ошибка'); setError(message); }
    };
    const flush = () => {
      if (disposed || !buffer || buffer.updating || source?.readyState !== 'open') return;
      try {
        if (buffer.buffered.length) {
          const start = buffer.buffered.start(0);
          const end = buffer.buffered.end(buffer.buffered.length - 1);
          if (!element.paused && (element.currentTime < start || end - element.currentTime > 3)) element.currentTime = Math.max(start, end - 0.2);
          if (element.currentTime - start > 15) { buffer.remove(start, element.currentTime - 5); return; }
        }
        const next = queue.shift();
        if (next) buffer.appendBuffer(next);
      } catch { fail('Не удалось декодировать поток'); }
    };
    const connect = () => {
      setStatus('Подключение'); setError('');
      const option = options[candidate++];
      setAudio(!channelHasAudio ? 'none' : option.hasAudio ? 'available' : 'unsupported');
      // Always use this origin, including the Vite WebSocket proxy in development.
      const url = new URL(option.path, window.location.origin);
      url.host = window.location.host; url.protocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
      const current = new WebSocket(url); socket = current;
      current.binaryType = 'arraybuffer';
      timeout = setTimeout(() => fail('Сервер не отвечает на запрос потока'), 15000);
      current.onmessage = event => {
        if (disposed || socket !== current) return;
        if (typeof event.data !== 'string') {
          queue.push(event.data as ArrayBuffer);
          if (queue.length > 64) { fail('Поток поступает быстрее, чем браузер его обрабатывает'); return; }
          flush(); return;
        }
        try {
          const message = JSON.parse(event.data) as { type: string; mime?: string; reason?: string };
          if (message.type === 'unsupported') { fail(message.reason ?? 'Формат потока не поддерживается'); return; }
          if (message.type !== 'ready' || source) return;
          if (!message.mime || typeof MediaSource === 'undefined' || !MediaSource.isTypeSupported(message.mime)) {
            fail('Браузер не поддерживает кодеки этого потока'); return;
          }
          clearTimeout(timeout);
          const mime = message.mime;
          const media = new MediaSource(); source = media;
          objectUrl = URL.createObjectURL(media); element.src = objectUrl;
          media.addEventListener('sourceopen', () => {
            if (disposed || source !== media) return;
            try {
              buffer = media.addSourceBuffer(mime);
              buffer.addEventListener('error', () => { if (source === media) fail('Ошибка декодирования'); });
              buffer.addEventListener('updateend', flush);
              flush();
              void element.play().catch(() => { if (source === media) setStatus('Нажмите ▶'); });
            } catch { fail('Не удалось открыть поток'); }
          }, { once: true });
        } catch { fail('Некорректный ответ сервера'); }
      };
      current.onerror = () => fail('Ошибка подключения к потоку');
      current.onclose = () => fail('Поток отключён');
    };
    void get<{ options: PlaybackOption[] }>(`${channelUrl(path)}/playback`, abort.signal)
      .then(result => {
        if (disposed) return;
        channelHasAudio = result.options.some(option => option.tracks?.some(track => track.mediaType === 'audio'));
        options = playbackCandidates(result.options);
        if (!options.length) { setStatus('Ошибка'); setError('Нет поддерживаемых треков'); setAudio(channelHasAudio ? 'unsupported' : 'none'); }
        else connect();
      }).catch(() => { if (!disposed) { setStatus('Ошибка'); setError('Не удалось получить параметры воспроизведения'); } });
    return () => { disposed = true; abort.abort(); release(); };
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
