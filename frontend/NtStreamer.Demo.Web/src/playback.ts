import type { PlaybackOption, PlaybackTrack } from './api';

export interface Candidate { path: string; hasAudio: boolean; score: number }

export function playbackCandidates(options: PlaybackOption[]): Candidate[] {
  if (typeof MediaSource === 'undefined') return [];
  const candidates: Candidate[] = [];
  for (const option of options.filter(item => item.id.startsWith('mse-'))) {
    const base = option.container?.toLowerCase() === 'webm' ? 'video/webm' : 'video/mp4';
    const supported = (tracks: PlaybackTrack[]) => tracks.length > 0 &&
      (tracks.some(track => !track.codecHint) || MediaSource.isTypeSupported(`${base}; codecs="${tracks.map(track => track.codecHint).join(',')}"`));
    const tracks = option.tracks ?? [];
    if (!tracks.length) { candidates.push({ path: option.path, hasAudio: false, score: 0 }); continue; }
    const usable = tracks.filter(track => supported([track]));
    const video = usable.filter(track => track.mediaType === 'video');
    const audio = usable.filter(track => track.mediaType === 'audio');
    const variants = [usable, ...video.flatMap(v => audio.map(a => [v, a])), video, ...video.map(v => [v]), audio, ...audio.map(a => [a])];
    const seen = new Set<string>();
    for (const variant of variants) {
      const selection = variant.map(track => track.index).join(',');
      if (seen.has(selection) || !supported(variant)) continue;
      seen.add(selection);
      const hasVideo = variant.some(track => track.mediaType === 'video');
      const hasAudio = variant.some(track => track.mediaType === 'audio');
      candidates.push({ path: `${option.path}${option.path.includes('?') ? '&' : '?'}tracks=${encodeURIComponent(selection)}`, hasAudio, score: (hasVideo ? 100 : 0) + (hasAudio ? 10 : 0) + variant.length });
    }
  }
  return candidates.sort((a, b) => b.score - a.score);
}
