import { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { Badge, Button, FluentProvider, Input, Spinner, webDarkTheme, webLightTheme } from '@fluentui/react-components';
import { EyeRegular, SearchRegular, VideoRegular, ArrowLeftRegular, WeatherSunnyRegular, WeatherMoonRegular } from '@fluentui/react-icons';
import { codec, get, parameters, withChannelParameters, type Channel } from './api';
import { useMetrics } from './useMetrics';
import { Player } from './Player';
import { useChannelRoute } from './useChannelRoute';
import './styles.css';

function App() {
  useEffect(() => {
    document.getElementById('splash')?.remove();
    delete document.documentElement.dataset.startupTheme;
  }, []);
  const [theme, setTheme] = useState<'light' | 'dark'>(() => {
    try {
      const saved = localStorage.getItem('ntstreamer-demo-theme');
      if (saved === 'light' || saved === 'dark') return saved;
    } catch { /* Storage may be disabled. */ }
    return window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
  });
  useEffect(() => {
    document.documentElement.style.colorScheme = theme;
    document.documentElement.style.backgroundColor = theme === 'dark' ? webDarkTheme.colorNeutralBackground2 : webLightTheme.colorNeutralBackground2;
    try { localStorage.setItem('ntstreamer-demo-theme', theme); } catch { /* Theme still works without storage. */ }
  }, [theme]);
  const [channels, setChannels] = useState<Channel[]>([]);
  const [selected, setSelected] = useChannelRoute();
  const [search, setSearch] = useState('');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [reload, setReload] = useState(0);
  const { update, status } = useMetrics(selected);
  useEffect(() => {
    const abort = new AbortController();
    setLoading(true); setError('');
    void get<Channel[]>('/api/v2/channels/', abort.signal).then(setChannels)
      .catch(() => { if (!abort.signal.aborted) setError('Не удалось загрузить каналы'); })
      .finally(() => { if (!abort.signal.aborted) setLoading(false); });
    return () => abort.abort();
  }, [reload]);
  const channel = channels.find(item => item.path === selected);
  const metrics = update?.data;
  const viewers = metrics ? Object.values(metrics.subscribersByProtocol).reduce((sum, count) => sum + count, 0) : null;
  return <FluentProvider theme={theme === 'dark' ? webDarkTheme : webLightTheme} className="app" data-theme={theme}>
    <header className="app-header"><VideoRegular fontSize={26} /><strong>NtStreamer</strong><span className="demo-label">LIVE DEMO</span><span className="connection" role="status">{status}</span><Button appearance="subtle" icon={theme === 'dark' ? <WeatherSunnyRegular /> : <WeatherMoonRegular />} aria-label={theme === 'dark' ? 'Включить светлую тему' : 'Включить тёмную тему'} title={theme === 'dark' ? 'Светлая тема' : 'Тёмная тема'} onClick={() => setTheme(value => value === 'dark' ? 'light' : 'dark')} /></header>
    <main className={selected ? 'layout has-selection' : 'layout'}>
      <aside className="sidebar">
        <div className="section-heading"><h2>Каналы</h2><span className="muted">{channels.length}</span></div>
        <Input aria-label="Поиск канала" placeholder="Поиск канала" contentBefore={<SearchRegular />} value={search} onChange={(_, data) => setSearch(data.value)} />
        {loading ? <Spinner size="small" label="Загрузка каналов" /> : error ? <div role="alert" className="empty"><p>{error}</p><Button onClick={() => setReload(n => n + 1)}>Повторить</Button></div> :
          <nav className="channel-list" aria-label="Каналы">{channels.filter(item => item.path.toLowerCase().includes(search.toLowerCase())).map(item =>
            <button key={item.path} className={`channel ${selected === item.path ? 'selected' : ''}`} aria-current={selected === item.path ? 'true' : undefined} onClick={() => setSelected(item.path)}>
              <span className={`dot ${item.isActive ? 'online' : ''}`} /><span className="channel-text"><strong>{item.path}</strong>
                {item.tracks?.length ? item.tracks.map((track, index) => {
                  const type = track.trackType ?? track.mediaType;
                  const description = parameters(track);
                  return <span className="channel-track" key={track.index ?? index} title={`${type === 'video' ? 'Видео' : type === 'audio' ? 'Аудио' : 'Трек'}: ${codec(track)}${description ? ` · ${description}` : ''}`}>
                    <span className={`codec-badge ${type === 'video' ? 'video' : type === 'audio' ? 'audio' : ''}`}>{codec(track)}</span>
                    <small>{description || (type === 'video' ? 'Видео' : type === 'audio' ? 'Аудио' : 'Трек')}</small>
                  </span>;
                }) : <small>{item.isActive ? 'В эфире' : 'Нет потока'}</small>}
              </span>
            </button>)}{!channels.length && <p className="muted">Каналов пока нет</p>}{channels.length > 0 && !channels.some(item => item.path.toLowerCase().includes(search.toLowerCase())) && <p className="muted">Ничего не найдено</p>}</nav>}
        <div className="sidebar-footer">Только просмотр</div>
      </aside>
      <section className="detail">
        {channel ? <>
          <Button className="back" icon={<ArrowLeftRegular />} appearance="subtle" onClick={() => setSelected(null)}>К каналам</Button>
          <div className="detail-heading"><div><span className="eyebrow">ПРЯМОЙ ЭФИР</span><h1>{channel.path}</h1></div><div className="stream-badges"><Badge appearance="tint" color={channel.isActive ? 'success' : 'subtle'}>{channel.isActive ? 'В эфире' : 'Нет потока'}</Badge><span className="viewers" title="Количество подписчиков потока"><EyeRegular />{viewers ?? '—'}</span></div></div>
          <Player key={channel.path} path={channel.path} />
          <section className="info-card" aria-label="Информация о потоке">
            <table className="stream-info"><tbody>
              <tr><th scope="row">Битрейт:</th><td colSpan={2}>{metrics ? `${(metrics.totalBitrate / 1_000_000).toLocaleString('ru-RU', { maximumFractionDigits: 2 })} Мбит/с` : '—'}</td></tr>
              {metrics?.tracks.map((track, index) => {
                const type = track.trackType ?? track.mediaType;
                return <tr key={track.trackIndex ?? index}>
                  <th scope="row">{type === 'video' ? 'Видео:' : type === 'audio' ? 'Аудио:' : 'Трек:'}</th>
                  <td className="codec-cell"><span className={`codec-badge ${type === 'video' ? 'video' : type === 'audio' ? 'audio' : ''}`}>{codec(track)}</span></td>
                  <td>{parameters(withChannelParameters(track, channel)) || 'Параметры отсутствуют'}</td>
                </tr>;
              })}
            </tbody></table>
            {!metrics && <p className="muted">Ожидание метрик выбранного канала…</p>}
            {metrics && !metrics.tracks.length && <p className="muted">Данные о треках пока отсутствуют</p>}
          </section>
        </> : <div className="placeholder"><VideoRegular fontSize={56} /><h1>{selected ? loading ? 'Загрузка канала…' : error ? 'Не удалось загрузить канал' : 'Канал не найден' : 'Выберите канал'}</h1>{selected ? <Button onClick={() => setSelected(null)}>К каналам</Button> : <p>Откройте канал слева, чтобы смотреть эфир и его метрики</p>}</div>}
      </section>
    </main>
  </FluentProvider>;
}

createRoot(document.getElementById('root')!).render(<App />);
