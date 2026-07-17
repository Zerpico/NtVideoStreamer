using System;
using System.Collections.Generic;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Services;

public sealed class GopCache : IDisposable
{
    private sealed class Gop
    {
        public readonly TimeSpan StartPts;
        public readonly List<PooledMediaPacket> Packets = new(32);
        public Gop(TimeSpan startPts) => StartPts = startPts;
    }

    private sealed class TrackBuffer
    {
        public readonly int Index;
        public readonly List<PooledMediaPacket> Packets = new(64);
        public TrackBuffer(int index) => Index = index;
    }

    private readonly object _lock = new();
    private readonly int _anchorIndex = -1;
    private readonly List<Gop> _gops = new(4);
    private readonly Dictionary<int, TrackBuffer> _others;
    private readonly bool _hasVideoTrack;
    private readonly int _maxGops;
    private readonly int _maxPackets;
    private readonly TimeSpan _maxDuration;
    private bool _disposed;

    public GopCache(
        IEnumerable<(int Index, MediaType Type)> tracks,
        int maxGops = 1,
        int maxPackets = 1024,
        long maxDurationMs = 5000)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        _maxGops = Math.Max(1, maxGops);
        _maxPackets = Math.Max(8, maxPackets);
        _maxDuration = TimeSpan.FromMilliseconds(Math.Max(500, maxDurationMs));
        _others = new Dictionary<int, TrackBuffer>();
        foreach (var (index, type) in tracks)
        {
            if (type == MediaType.Video && _anchorIndex < 0) { _anchorIndex = index; _hasVideoTrack = true; }
            else { _others[index] = new TrackBuffer(index); }
        }
    }

    public int Count { get { lock (_lock) return TotalCountLocked(); } }
    public bool HasKeyFrame
    {
        get { lock (_lock) return _hasVideoTrack ? _gops.Count > 0 : TotalCountLocked() > 0; }
    }

    public void Add(PooledMediaPacket packet)
    {
        if (packet == null) throw new ArgumentNullException(nameof(packet));
        lock (_lock)
        {
            if (_disposed) return;
            if (!_hasVideoTrack) { AddOtherLocked(packet); EnforceTimeWindowLocked(); EnforceHardCountLocked(); return; }
            if (packet.StreamIndex == _anchorIndex && packet.MediaType == MediaType.Video) AddAnchorLocked(packet);
            else { if (_gops.Count == 0) return; AddOtherLocked(packet); }
            EnforceHardCountLocked();
        }
    }

    private void AddAnchorLocked(PooledMediaPacket packet)
    {
        if (packet.IsKeyPacket)
        {
            packet.AddReference();
            var gop = new Gop(packet.Timestamp);
            gop.Packets.Add(packet); _gops.Add(gop);
            while (_gops.Count > _maxGops) EvictOldestGopLocked();
        }
        else
        {
            if (_gops.Count == 0) return;
            packet.AddReference(); _gops[^1].Packets.Add(packet);
        }
    }

    private void AddOtherLocked(PooledMediaPacket packet)
    {
        if (!_others.TryGetValue(packet.StreamIndex, out var tb))
        { tb = new TrackBuffer(packet.StreamIndex); _others[packet.StreamIndex] = tb; }
        packet.AddReference(); tb.Packets.Add(packet);
    }

    private void EvictOldestGopLocked()
    {
        if (_gops.Count == 0) return;
        var oldest = _gops[0]; _gops.RemoveAt(0);
        foreach (var p in oldest.Packets) try { p.ReleaseReference(); } catch { }
        if (_gops.Count == 0) { ClearOthersLocked(); return; }
        TrimOthersBeforeLocked(_gops[0].StartPts);
    }

    private void TrimOthersBeforeLocked(TimeSpan windowStart)
    {
        foreach (var tb in _others.Values)
        {
            var list = tb.Packets; int drop = 0;
            while (drop < list.Count && list[drop].Timestamp < windowStart) drop++;
            if (drop == 0) continue;
            for (int i = 0; i < drop; i++) try { list[i].ReleaseReference(); } catch { }
            list.RemoveRange(0, drop);
        }
    }

    private void EnforceHardCountLocked()
    {
        if (TotalCountLocked() <= _maxPackets) return;
        if (_hasVideoTrack)
        {
            while (_gops.Count > 1 && TotalCountLocked() > _maxPackets) EvictOldestGopLocked();
            if (TotalCountLocked() > _maxPackets) ClearLocked();
        }
        else
        {
            int over = TotalCountLocked() - _maxPackets;
            foreach (var tb in _others.Values)
            {
                if (over <= 0) break;
                int drop = Math.Min(over, tb.Packets.Count);
                for (int i = 0; i < drop; i++) try { tb.Packets[i].ReleaseReference(); } catch { }
                tb.Packets.RemoveRange(0, drop); over -= drop;
            }
        }
    }

    private void EnforceTimeWindowLocked()
    {
        TimeSpan last = TimeSpan.MinValue;
        foreach (var tb in _others.Values)
            if (tb.Packets.Count > 0 && tb.Packets[^1].Timestamp > last) last = tb.Packets[^1].Timestamp;
        if (last == TimeSpan.MinValue) return;
        var cutoff = last - _maxDuration;
        foreach (var tb in _others.Values)
        {
            var list = tb.Packets; int drop = 0;
            while (drop < list.Count && list[drop].Timestamp < cutoff) drop++;
            if (drop == 0) continue;
            for (int i = 0; i < drop; i++) try { list[i].ReleaseReference(); } catch { }
            list.RemoveRange(0, drop);
        }
    }

    private int TotalCountLocked()
    {
        int n = 0;
        foreach (var g in _gops) n += g.Packets.Count;
        foreach (var tb in _others.Values) n += tb.Packets.Count;
        return n;
    }

    public PooledMediaPacket[] Snapshot()
    {
        lock (_lock)
        {
            if (_disposed) return Array.Empty<PooledMediaPacket>();
            if (_hasVideoTrack)
            {
                if (_gops.Count == 0) return Array.Empty<PooledMediaPacket>();
                var windowStart = _gops[0].StartPts;
                var sources = new List<List<PooledMediaPacket>>(_others.Count + 1);
                var anchorList = new List<PooledMediaPacket>(TotalCountLocked());
                foreach (var g in _gops) anchorList.AddRange(g.Packets);
                sources.Add(anchorList);
                foreach (var tb in _others.Values)
                {
                    if (tb.Packets.Count == 0) continue;
                    int start = 0;
                    while (start < tb.Packets.Count && tb.Packets[start].Timestamp < windowStart) start++;
                    if (start >= tb.Packets.Count) continue;
                    sources.Add(tb.Packets.GetRange(start, tb.Packets.Count - start));
                }
                return MergeByTimestamp(sources);
            }
            else
            {
                if (TotalCountLocked() == 0) return Array.Empty<PooledMediaPacket>();
                var sources = new List<List<PooledMediaPacket>>(_others.Count);
                foreach (var tb in _others.Values) if (tb.Packets.Count > 0) sources.Add(tb.Packets);
                return MergeByTimestamp(sources);
            }
        }
    }

    private static PooledMediaPacket[] MergeByTimestamp(List<List<PooledMediaPacket>> sources)
    {
        int total = 0; foreach (var s in sources) total += s.Count;
        if (total == 0) return Array.Empty<PooledMediaPacket>();
        var result = new PooledMediaPacket[total];
        var cursors = new int[sources.Count];
        int outIdx = 0;
        while (outIdx < total)
        {
            int best = -1; TimeSpan bestTs = TimeSpan.MaxValue;
            for (int i = 0; i < sources.Count; i++)
            {
                if (cursors[i] >= sources[i].Count) continue;
                var ts = sources[i][cursors[i]].Timestamp;
                if (best < 0 || ts < bestTs) { best = i; bestTs = ts; }
            }
            var p = sources[best][cursors[best]++];
            p.AddReference(); result[outIdx++] = p;
        }
        return result;
    }

    public void Clear() { lock (_lock) ClearLocked(); }

    private void ClearLocked()
    {
        foreach (var g in _gops) foreach (var p in g.Packets) try { p.ReleaseReference(); } catch { }
        _gops.Clear(); ClearOthersLocked();
    }

    private void ClearOthersLocked()
    {
        foreach (var tb in _others.Values)
        {
            foreach (var p in tb.Packets) try { p.ReleaseReference(); } catch { }
            tb.Packets.Clear();
        }
    }

    public void Dispose()
    {
        lock (_lock) { if (_disposed) return; _disposed = true; ClearLocked(); }
    }
}
