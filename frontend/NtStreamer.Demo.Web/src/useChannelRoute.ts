import { useEffect, useState } from 'react';

function readChannel(): string | null {
  const path = window.location.pathname.slice(1);
  if (!path) return null;
  try { return decodeURIComponent(path); } catch { return path; }
}

export function useChannelRoute() {
  const [selected, setSelected] = useState(readChannel);
  useEffect(() => {
    const onPopState = () => setSelected(readChannel());
    window.addEventListener('popstate', onPopState);
    return () => window.removeEventListener('popstate', onPopState);
  }, []);

  const navigate = (channel: string | null) => {
    if (readChannel() === channel) return;
    window.history.pushState(null, '', channel === null ? '/' : `/${encodeURIComponent(channel)}`);
    setSelected(channel);
  };
  return [selected, navigate] as const;
}
