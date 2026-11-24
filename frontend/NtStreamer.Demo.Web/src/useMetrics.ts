import { useEffect, useRef, useState } from 'react';
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import type { DetailUpdate } from './api';
import { subscriptionId as createSubscriptionId } from './uuid';

// The connection survives selection changes; subscription operations are serialized.
export function useMetrics(path: string | null) {
  const [update, setUpdate] = useState<DetailUpdate | null>(null);
  const [status, setStatus] = useState('Подключение…');
  const [connection] = useState(() => new HubConnectionBuilder()
    .withUrl('/hubs/metrics/channels').withAutomaticReconnect([0, 2000, 5000, 10000])
    .configureLogging(LogLevel.Warning).build());
  const [session, setSession] = useState(0);
  const operations = useRef<Promise<unknown>>(Promise.resolve());

  useEffect(() => {
    let disposed = false;
    let retry: ReturnType<typeof setTimeout>;
    const start = async () => {
      try {
        await connection.start();
        if (disposed) { await connection.stop(); return; }
        setStatus('Подключено'); setSession(n => n + 1);
      } catch {
        if (!disposed) { setStatus('Нет связи · повторное подключение…'); retry = setTimeout(start, 4000); }
      }
    };
    connection.onreconnecting(() => { if (!disposed) { setStatus('Переподключение…'); setUpdate(null); } });
    connection.onreconnected(() => { if (!disposed) { setStatus('Подключено'); setSession(n => n + 1); } });
    connection.onclose(() => { if (!disposed) { setStatus('Нет связи'); retry = setTimeout(start, 4000); } });
    void start();
    return () => { disposed = true; clearTimeout(retry); void connection.stop(); };
  }, [connection]);

  useEffect(() => {
    setUpdate(null);
    if (!path || connection.state !== HubConnectionState.Connected) return;
    const subscriptionId = createSubscriptionId();
    let active = true;
    const onUpdate = (value: DetailUpdate) => {
      if (active && value.data.channelPath === path && (!value.subscriptionId || value.subscriptionId === subscriptionId)) {
        setUpdate(value); setStatus('Подключено');
      }
    };
    connection.on('ChannelDetailUpdated', onUpdate);
    const pending = operations.current.then(async () => {
      if (!active || connection.state !== HubConnectionState.Connected) return;
      await connection.invoke('SubscribeDetail', {
        subscriptionId, channelPath: path, interval: '00:00:04', includeSubscribers: false,
      });
    }).catch(() => { if (active) setStatus('Не удалось подписаться на метрики'); });
    operations.current = pending;
    return () => {
      active = false;
      connection.off('ChannelDetailUpdated', onUpdate);
      // Also handles a selection change before SubscribeDetail has returned.
      operations.current = pending.then(async () => {
        if (connection.state === HubConnectionState.Connected) {
          try { await connection.invoke('Unsubscribe', subscriptionId); } catch { /* Disconnect removes subscriptions. */ }
        }
      });
    };
  }, [connection, path, session]);
  return { update: update?.data.channelPath === path ? update : null, status };
}
