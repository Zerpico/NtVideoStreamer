export interface Track {
  trackIndex?: number;
  index?: number;
  trackType?: string;
  mediaType: string;
  codec?: string;
  codecType?: string;
  width?: number;
  height?: number;
  frameRate?: number;
  sampleRate?: number;
  channels?: number;
}
export interface Channel { path: string; enabled: boolean; isActive: boolean; tracks?: Track[] }
export interface Metrics {
  channelPath: string;
  totalBitrate: number;
  tracks: Track[];
  subscribersByProtocol: Record<string, number>;
}
export interface DetailUpdate {
  subscriptionId: string | null;
  capturedAtUtc: string;
  data: Metrics;
}
export interface PlaybackTrack { index: number; mediaType: string; codecType: string; codecHint?: string | null }
export interface PlaybackOption { id: string; path: string; container?: string; tracks: PlaybackTrack[] }

export async function get<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await fetch(path, { signal });
  if (!response.ok) throw new Error(`Сервер вернул ${response.status}`);
  return response.json() as Promise<T>;
}

export const channelUrl = (path: string) => `/api/v1/channels/${encodeURIComponent(path)}`;
export const codec = (track: Track) => (track.codec ?? track.codecType ?? '—').toUpperCase();
export function parameters(track: Track): string {
  return [track.width && track.height ? `${track.width} × ${track.height}` : '',
    track.frameRate ? `${track.frameRate.toLocaleString('ru-RU')} fps` : '',
    track.sampleRate ? `${(track.sampleRate / 1000).toLocaleString('ru-RU')} кГц` : '',
    track.channels ? `${track.channels} кан.` : ''].filter(Boolean).join(' · ');
}

// Some metrics snapshots don't yet contain media dimensions/rates. The channel
// description is the fallback; live values take precedence whenever available.
export function withChannelParameters(track: Track, channel: Channel): Track {
  const info = channel.tracks?.find(item => item.index === track.trackIndex);
  return { ...track,
    width: track.width || info?.width,
    height: track.height || info?.height,
    frameRate: track.frameRate || info?.frameRate,
    sampleRate: track.sampleRate || info?.sampleRate,
    channels: track.channels || info?.channels,
  };
}
