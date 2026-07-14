using System;
using System.Collections.Generic;

namespace NtStreamer.Core.Media;

/// <summary>
/// Кеш последних пакетов канала ("GOP cache" в терминологии SRS/ZLMediaKit) для
/// быстрого старта новых подписчиков.
///
/// Назначение:
///   1. Новый подписчик, подключившийся в середине трансляции, получает «снимок»
///      последних пакетов начиная с последнего keyframe → может сразу декодировать,
///      не дожидаясь следующего I-frame (иначе RTSP-клиент ждал бы до длительности
///      GOP — типично 2–5 секунд).
///   2. Естественный ограниченный буфер «последние N GOP'ов / N секунд».
///
/// Устройство (отличие от первой версии — буфер ПО ТРЕКАМ):
///   * Каждый трек имеет собственный список пакетов.
///   * Один видео-трек назначается «якорем» (anchor) — он держит границы GOP'ов.
///     Именно по нему принимается решение об удалении (видео — единственный трек
///     с ключевыми кадрами, к которым все остальные привязываются по времени).
///   * Когда удаляется самый старый видео-GOP, для ВСЕХ остальных треков удаляются
///     пакеты с <c>PTS &lt; начала удержанного видео-окна</c>. Так аудио/субтитры
///     синхронно «обрезаются» по тому же временному диапазону, что и видео.
///   * <see cref="Snapshot"/> собирает видео от первого удержанного keyframe + пакеты
///     остальных треков из того же PTS-окна и сливает их k-way merge по
///     <see cref="PooledMediaPacket.Timestamp"/> — на выходе корректный A/V interleaving.
///
/// Если видео-трека нет (только аудио) — деградирует до time-window буфера: храним
/// пакеты в пределах <see cref="_maxDuration"/> / <see cref="_maxPackets"/>.
///
/// Потокобезопасность:
///   * Все мутации/чтения под одним <c>_lock</c> (Publish обычно один поток, contention низкий).
///   * Кеш сам управляет refcount: <see cref="PooledMediaPacket.AddReference"/> при добавлении,
///     <see cref="PooledMediaPacket.ReleaseReference"/> при выкидывании.
///   * <see cref="Snapshot"/> возвращает массив, где каждый пакет имеет +1 ссылку —
///     потребитель ОБЯЗАН вызвать ReleaseReference.
/// </summary>
public sealed class GopCache : IDisposable
{
    /// <summary>Один GOP якорного (видео) трека: группа пакетов от keyframe до следующего keyframe.</summary>
    private sealed class Gop
    {
        public readonly TimeSpan StartPts;
        public readonly List<PooledMediaPacket> Packets = new(32);
        public Gop(TimeSpan startPts) => StartPts = startPts;
    }

    /// <summary>Буфер одного НЕ-якорного трека (аудио/субтитры): простой FIFO-список.</summary>
    private sealed class TrackBuffer
    {
        public readonly int Index;
        public readonly List<PooledMediaPacket> Packets = new(64);
        public TrackBuffer(int index) => Index = index;
    }

    private readonly object _lock = new();

    // Якорный трек: список GOP'ов (самый старый — первый). null, если видео нет.
    private readonly int _anchorIndex = -1;
    private readonly List<Gop> _gops = new(4);

    // Остальные треки (аудио/субтитры), кроме якоря.
    private readonly Dictionary<int, TrackBuffer> _others;

    // Если видео нет — все треки лежат здесь (time-window режим). Иначе пусто.
    private readonly bool _hasVideoTrack;

    // Конфигурация.
    private readonly int _maxGops;
    private readonly int _maxPackets;
    private readonly TimeSpan _maxDuration;

    private bool _disposed;

    /// <param name="tracks">Описание треков канала (нужны индексы и типы).</param>
    /// <param name="maxGops">Максимум GOP'ов в кеше. 1 = только последний полный GOP (минимальная latency).</param>
    /// <param name="maxPackets">Жёсткий лимит общего количества пакетов (защита от утечек).</param>
    /// <param name="maxDurationMs">Жёсткий лимит длительности (мс) — в основном для аудио-only.</param>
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

    /// <summary> Текущее общее количество пакетов в кеше. </summary>
    public int Count
    {
        get { lock (_lock) return TotalCountLocked(); }
    }

    /// <summary> Есть ли в кеше хотя бы один полный GOP (для видео) либо данные (для аудио-only). </summary>
    public bool HasKeyFrame
    {
        get
        {
            lock (_lock)
                return _hasVideoTrack ? _gops.Count > 0 : TotalCountLocked() > 0;
        }
    }

    /// <summary>
    /// Положить пакет в кеш. Делает <see cref="PooledMediaPacket.AddReference"/>
    /// (и соответствующий Release при последующем выкидывании).
    /// </summary>
    public void Add(PooledMediaPacket packet)
    {
        if (packet == null) throw new ArgumentNullException(nameof(packet));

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
                // Если ещё не было ни одного keyframe — складывать некуда (нет окна),
                // эти пакеты бесполезны новому подписчику → пропускаем.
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
            // Новый keyframe — начало нового GOP.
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
            // P/B-кадр до первого keyframe — бесполезен (нельзя декодировать).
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
            // Неизвестный трек (не объявлен продьюсером) — на всякий случай заведём буфер.
            tb = new TrackBuffer(packet.StreamIndex);
            _others[packet.StreamIndex] = tb;
        }
        packet.AddReference();
        tb.Packets.Add(packet);
    }

    /// <summary>
    /// Удалить самый старый видео-GOP и синхронно обрезать остальные треки
    /// по новому началу удержанного видео-окна (тот же временной диапазон).
    /// </summary>
    private void EvictOldestGopLocked()
    {
        if (_gops.Count == 0)
            return;

        var oldest = _gops[0];
        _gops.RemoveAt(0);
        foreach (var p in oldest.Packets)
        {
            try { p.ReleaseReference(); } catch { /* ignore */ }
        }

        // Начало удержанного окна = старт нового самого старого GOP'а.
        // Если GOP'ов не осталось (теоретически не должно при maxGops>=1) — чистим всё.
        if (_gops.Count == 0)
        {
            ClearOthersLocked();
            return;
        }

        TrimOthersBeforeLocked(_gops[0].StartPts);
    }

    /// <summary> Обрезать у всех НЕ-якорных треков пакеты с PTS &lt; windowStart. </summary>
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
                try { list[i].ReleaseReference(); } catch { /* ignore */ }
            }
            list.RemoveRange(0, drop);
        }
    }

    /// <summary>
    /// Жёсткий лимит по общему числу пакетов (backstop от аномалий — например очень
    /// длинный GOP без новых keyframe или бешеный аудио-поток).
    /// Сначала выкидываем целые старые GOP'ы, в крайнем случае чистим всё (ждём IDR).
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

            // Всё ещё переполнено (один гигантский GOP) → сброс. Новый подписчик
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
                if (over <= 0) break;
                int drop = Math.Min(over, tb.Packets.Count);
                for (int i = 0; i < drop; i++)
                {
                    try { tb.Packets[i].ReleaseReference(); } catch { /* ignore */ }
                }
                tb.Packets.RemoveRange(0, drop);
                over -= drop;
            }
        }
    }

    /// <summary> Лимит по длительности (аудио-only режим). </summary>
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
            if (drop == 0) continue;
            for (int i = 0; i < drop; i++)
            {
                try { list[i].ReleaseReference(); } catch { /* ignore */ }
            }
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

    /// <summary>
    /// Снимок кеша для нового подписчика. Каждый пакет имеет +1 к refcount —
    /// потребитель ОБЯЗАН вызвать <see cref="PooledMediaPacket.ReleaseReference"/>.
    ///
    /// Поведение:
    ///   * Есть видео-якорь с keyframe → видео от первого удержанного keyframe +
    ///     пакеты остальных треков из того же PTS-окна, слитые по Timestamp.
    ///   * Видео-якорь есть, но keyframe ещё не было → пустой массив
    ///     (P-кадры новому клиенту бесполезны, ждёт live-keyframe).
    ///   * Видео нет (аудио-only) → весь буфер, слитый по Timestamp.
    ///   * Пусто → пустой массив.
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

                // Остальные треки — только из удержанного окна.
                foreach (var tb in _others.Values)
                {
                    if (tb.Packets.Count == 0) continue;
                    int start = 0;
                    while (start < tb.Packets.Count && tb.Packets[start].Timestamp < windowStart)
                        start++;
                    if (start >= tb.Packets.Count) continue;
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
    /// k-way merge нескольких уже-упорядоченных списков по <see cref="PooledMediaPacket.Timestamp"/>.
    /// Порядок ВНУТРИ каждого списка сохраняется (важно для B-кадров видео).
    /// Каждому пакету результата делается AddReference.
    /// </summary>
    private static PooledMediaPacket[] MergeByTimestamp(List<List<PooledMediaPacket>> sources)
    {
        int total = 0;
        foreach (var s in sources) total += s.Count;
        if (total == 0) return Array.Empty<PooledMediaPacket>();

        var result = new PooledMediaPacket[total];
        var cursors = new int[sources.Count];
        int outIdx = 0;

        while (outIdx < total)
        {
            int best = -1;
            TimeSpan bestTs = TimeSpan.MaxValue;
            for (int i = 0; i < sources.Count; i++)
            {
                if (cursors[i] >= sources[i].Count) continue;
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

    /// <summary> Очистить кеш и освободить все ссылки. </summary>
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
                try { p.ReleaseReference(); } catch { /* ignore */ }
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
                try { p.ReleaseReference(); } catch { /* ignore */ }
            }
            tb.Packets.Clear();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            ClearLocked();
        }
    }
}
