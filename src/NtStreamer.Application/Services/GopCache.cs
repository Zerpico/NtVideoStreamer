using NtStreamer.Core.Models;

namespace NtStreamer.Application.Services;

/// <summary>
/// Кеш последних пакетов канала (GOP-cache, как в SRS/ZLMediaKit): подписчик, пришедший
/// в середине трансляции, сразу получает картинку с последнего keyframe, а не ждёт следующий.
///
/// Один видео-трек - "якорь", он держит границы GOP и по нему решается вытеснение; остальные
/// треки подрезаются по тому же PTS. Без видео - обычный time-window буфер. Refcount кеш ведёт
/// сам (AddReference на входе, ReleaseReference при вытеснении), Snapshot отдаёт +1 ссылку.
/// </summary>
internal sealed class GopCache : IDisposable
{
    /// <summary>Один GOP якорного трека: от keyframe до следующего keyframe.</summary>
    private sealed class Gop
    {
        public readonly TimeSpan StartPts;
        public readonly List<PooledMediaPacket> Packets = new(32);
        public Gop(TimeSpan startPts) => StartPts = startPts;
    }

    /// <summary>Буфер не-якорного трека (аудио/субтитры) - простой FIFO.</summary>
    private sealed class TrackBuffer
    {
        public readonly int Index;
        public readonly List<PooledMediaPacket> Packets = new(64);
        public TrackBuffer(int index) => Index = index;
    }

    private readonly object _lock = new();

    // Якорный трек: список GOP'ов (самый старый - первый). null, если видео нет.
    private readonly int _anchorIndex = -1;
    private readonly List<Gop> _gops = new(4);

    // Остальные треки (аудио/субтитры), кроме якоря.
    private readonly Dictionary<int, TrackBuffer> _others;

    // Если видео нет - все треки лежат здесь (time-window режим). Иначе пусто.
    private readonly bool _hasVideoTrack;

    // Конфигурация.
    private readonly int _maxGops;
    private readonly int _maxPackets;
    private readonly TimeSpan _maxDuration;

    private bool _disposed;

    /// <summary>Создаёт кеш по описанию треков канала.</summary>
    /// <param name="tracks">Индексы и типы треков канала.</param>
    /// <param name="maxGops">Сколько GOP держим; 1 = только последний (минимальная latency).</param>
    /// <param name="maxPackets">Жёсткий лимит пакетов, защита от утечек.</param>
    /// <param name="maxDurationMs">Лимит по длительности, в основном для audio-only.</param>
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

        // Первый видео-трек становится якорем. Остальные треки (включая лишние видео,
        // если вдруг их несколько) идут в _others и обрезаются по окну якоря.
        foreach (var (index, type) in tracks)
        {
            if (type == MediaType.Video && _anchorIndex < 0)
            {
                _anchorIndex = index;
                _hasVideoTrack = true;
            }
            else
            {
                _others[index] = new TrackBuffer(index);
            }
        }
    }

    // Текущее число пакетов.
    public int Count
    {
        get { lock (_lock) return TotalCountLocked(); }
    }

    // Есть ли уже хотя бы один полный GOP (видео) либо данные (audio-only).
    public bool HasKeyFrame
    {
        get
        {
            lock (_lock)
                return _hasVideoTrack ? _gops.Count > 0 : TotalCountLocked() > 0;
        }
    }

    /// <summary>Кладёт пакет в кеш и берёт на него +1 ссылку (Release - при вытеснении).</summary>
    public void Add(PooledMediaPacket packet)
    {
        if (packet == null)
            throw new ArgumentNullException(nameof(packet));

        lock (_lock)
        {
            if (_disposed)
                return;

            if (!_hasVideoTrack)
            {
                AddOtherLocked(packet);
                EnforceTimeWindowLocked();
                EnforceHardCountLocked();
                return;
            }

            if (packet.StreamIndex == _anchorIndex && packet.MediaType == MediaType.Video)
            {
                AddAnchorLocked(packet);
            }
            else
            {
                // Аудио/субтитры/прочее приклеиваются к текущему окну.
                // Если ещё не было ни одного keyframe - складывать некуда (нет окна),
                // эти пакеты бесполезны новому подписчику -> пропускаем.
                if (_gops.Count == 0)
                    return;
                AddOtherLocked(packet);
            }

            EnforceHardCountLocked();
        }
    }

    private void AddAnchorLocked(PooledMediaPacket packet)
    {
        if (packet.IsKeyPacket)
        {
            // Новый keyframe - начало нового GOP.
            packet.AddReference();
            var gop = new Gop(packet.Timestamp);
            gop.Packets.Add(packet);
            _gops.Add(gop);

            // Лимит по числу GOP'ов: выкидываем самые старые целиком.
            while (_gops.Count > _maxGops)
                EvictOldestGopLocked();
        }
        else
        {
            // P/B-кадр до первого keyframe - бесполезен (нельзя декодировать).
            if (_gops.Count == 0)
                return;
            packet.AddReference();
            _gops[^1].Packets.Add(packet);
        }
    }

    private void AddOtherLocked(PooledMediaPacket packet)
    {
        if (!_others.TryGetValue(packet.StreamIndex, out var tb))
        {
            // Неизвестный трек (не объявлен продьюсером) - на всякий случай заведём буфер.
            tb = new TrackBuffer(packet.StreamIndex);
            _others[packet.StreamIndex] = tb;
        }
        packet.AddReference();
        tb.Packets.Add(packet);
    }

    /// <summary>Убирает самый старый видео-GOP и подрезает остальные треки по новому началу окна.</summary>
    private void EvictOldestGopLocked()
    {
        if (_gops.Count == 0)
            return;

        var oldest = _gops[0];
        _gops.RemoveAt(0);
        foreach (var p in oldest.Packets)
        {
            try
            { p.ReleaseReference(); }
            catch { /* ignore */ }
        }

        // Начало удержанного окна = старт нового самого старого GOP'а.
        // Если GOP'ов не осталось (теоретически не должно при maxGops>=1) - чистим всё.
        if (_gops.Count == 0)
        {
            ClearOthersLocked();
            return;
        }

        TrimOthersBeforeLocked(_gops[0].StartPts);
    }

    /// <summary>У не-якорных треков выкидываем пакеты с PTS раньше windowStart.</summary>
    private void TrimOthersBeforeLocked(TimeSpan windowStart)
    {
        foreach (var tb in _others.Values)
        {
            var list = tb.Packets;
            int drop = 0;
            while (drop < list.Count && list[drop].Timestamp < windowStart)
                drop++;

            if (drop == 0)
                continue;

            for (int i = 0; i < drop; i++)
            {
                try
                { list[i].ReleaseReference(); }
                catch { /* ignore */ }
            }
            list.RemoveRange(0, drop);
        }
    }

    /// <summary>
    /// Backstop от аномалий: длинный GOP без новых keyframe или бешеный аудио-поток.
    /// Сначала режем целые старые GOP, в крайнем случае чистим всё и ждём IDR.
    /// </summary>
    private void EnforceHardCountLocked()
    {
        if (TotalCountLocked() <= _maxPackets)
            return;

        if (_hasVideoTrack)
        {
            // Срезаем старые GOP'ы, пока не уложимся (но всегда оставляем хотя бы один).
            while (_gops.Count > 1 && TotalCountLocked() > _maxPackets)
                EvictOldestGopLocked();

            // Всё ещё переполнено (один гигантский GOP) -> сброс. Новый подписчик
            // дождётся следующего keyframe из live, целостность не нарушаем.
            if (TotalCountLocked() > _maxPackets)
                ClearLocked();
        }
        else
        {
            // Аудио-only: FIFO по каждому треку.
            int over = TotalCountLocked() - _maxPackets;
            foreach (var tb in _others.Values)
            {
                if (over <= 0)
                    break;
                int drop = Math.Min(over, tb.Packets.Count);
                for (int i = 0; i < drop; i++)
                {
                    try
                    { tb.Packets[i].ReleaseReference(); }
                    catch { /* ignore */ }
                }
                tb.Packets.RemoveRange(0, drop);
                over -= drop;
            }
        }
    }

    /// <summary>Лимит по длительности (режим audio-only).</summary>
    private void EnforceTimeWindowLocked()
    {
        // Находим самый поздний timestamp среди всех треков.
        TimeSpan last = TimeSpan.MinValue;
        foreach (var tb in _others.Values)
            if (tb.Packets.Count > 0 && tb.Packets[^1].Timestamp > last)
                last = tb.Packets[^1].Timestamp;

        if (last == TimeSpan.MinValue)
            return;

        var cutoff = last - _maxDuration;
        foreach (var tb in _others.Values)
        {
            var list = tb.Packets;
            int drop = 0;
            while (drop < list.Count && list[drop].Timestamp < cutoff)
                drop++;
            if (drop == 0)
                continue;
            for (int i = 0; i < drop; i++)
            {
                try
                { list[i].ReleaseReference(); }
                catch { /* ignore */ }
            }
            list.RemoveRange(0, drop);
        }
    }

    private int TotalCountLocked()
    {
        int n = 0;
        foreach (var g in _gops)
            n += g.Packets.Count;
        foreach (var tb in _others.Values)
            n += tb.Packets.Count;
        return n;
    }

    /// <summary>
    /// Снимок для нового подписчика: видео от первого удержанного keyframe плюс остальные треки
    /// из того же PTS-окна, слитые по Timestamp. Пакетам даётся +1 ссылка - освобождает потребитель.
    /// Нет keyframe (или вообще видео) - пустой массив: P-кадры клиенту бесполезны.
    /// </summary>
    public PooledMediaPacket[] Snapshot()
    {
        lock (_lock)
        {
            if (_disposed)
                return Array.Empty<PooledMediaPacket>();

            if (_hasVideoTrack)
            {
                if (_gops.Count == 0)
                    return Array.Empty<PooledMediaPacket>();

                var windowStart = _gops[0].StartPts;

                // Списки-источники для k-way merge (каждый уже в порядке прибытия).
                var sources = new List<List<PooledMediaPacket>>(_others.Count + 1);

                // Якорь: конкатенация всех GOP'ов (порядок видео сохраняется как есть).
                var anchorList = new List<PooledMediaPacket>(TotalCountLocked());
                foreach (var g in _gops)
                    anchorList.AddRange(g.Packets);
                sources.Add(anchorList);

                // Остальные треки - только из удержанного окна.
                foreach (var tb in _others.Values)
                {
                    if (tb.Packets.Count == 0)
                        continue;
                    int start = 0;
                    while (start < tb.Packets.Count && tb.Packets[start].Timestamp < windowStart)
                        start++;
                    if (start >= tb.Packets.Count)
                        continue;
                    sources.Add(tb.Packets.GetRange(start, tb.Packets.Count - start));
                }

                return MergeByTimestamp(sources);
            }
            else
            {
                if (TotalCountLocked() == 0)
                    return Array.Empty<PooledMediaPacket>();

                var sources = new List<List<PooledMediaPacket>>(_others.Count);
                foreach (var tb in _others.Values)
                    if (tb.Packets.Count > 0)
                        sources.Add(tb.Packets);
                return MergeByTimestamp(sources);
            }
        }
    }

    /// <summary>
    /// k-way merge уже упорядоченных списков по Timestamp. Порядок внутри каждого
    /// списка сохраняем (важно для B-кадров). Каждому пакету результата - +1 ссылка.
    /// </summary>
    private static PooledMediaPacket[] MergeByTimestamp(List<List<PooledMediaPacket>> sources)
    {
        int total = 0;
        foreach (var s in sources)
            total += s.Count;
        if (total == 0)
            return Array.Empty<PooledMediaPacket>();

        var result = new PooledMediaPacket[total];
        var cursors = new int[sources.Count];
        int outIdx = 0;

        while (outIdx < total)
        {
            int best = -1;
            TimeSpan bestTs = TimeSpan.MaxValue;
            for (int i = 0; i < sources.Count; i++)
            {
                if (cursors[i] >= sources[i].Count)
                    continue;
                var ts = sources[i][cursors[i]].Timestamp;
                if (best < 0 || ts < bestTs)
                {
                    best = i;
                    bestTs = ts;
                }
            }

            // best всегда найдётся, пока outIdx < total.
            var p = sources[best][cursors[best]++];
            p.AddReference();
            result[outIdx++] = p;
        }

        return result;
    }

    /// <summary>Очистить кеш и освободить все ссылки.</summary>
    public void Clear()
    {
        lock (_lock)
            ClearLocked();
    }

    private void ClearLocked()
    {
        foreach (var g in _gops)
            foreach (var p in g.Packets)
            {
                try
                { p.ReleaseReference(); }
                catch { /* ignore */ }
            }
        _gops.Clear();
        ClearOthersLocked();
    }

    private void ClearOthersLocked()
    {
        foreach (var tb in _others.Values)
        {
            foreach (var p in tb.Packets)
            {
                try
                { p.ReleaseReference(); }
                catch { /* ignore */ }
            }
            tb.Packets.Clear();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;
            _disposed = true;
            ClearLocked();
        }
    }
}
