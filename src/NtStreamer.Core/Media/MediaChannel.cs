using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Core.Media;

/// <summary>
/// Центральный объект ядра трансляции. Один <see cref="MediaChannel"/> = один URL
/// (например "/live/ch0") = ровно один продьюсер + N подписчиков.
///
/// Что делает канал:
///   1. Хранит описание треков (<see cref="MediaTrack"/>), опубликованных продьюсером.
///   2. Раздаёт каждый пакет всем релевантным подписчикам через refcount —
///      БЕЗ КОПИРОВАНИЯ БАЙТОВ. Память ≈ O(подписчиков * sizeof(pointer)).
///   3. Поддерживает <see cref="GopCache"/> — кольцевой буфер последних пакетов от
///      последнего keyframe; при подключении нового подписчика отдаёт ему snapshot,
///      чтобы клиент мог декодировать с первого же пакета (это снимает задержку
///      "ожидание следующего I-frame", которая для GOP=2с — те же 2с до видео).
///   4. Не делает декодирования, перекодирования, синхронизации треков —
///      пакеты отдаются подписчикам в порядке прибытия от продьюсера, в этом порядке
///      уже заложен правильный A/V interleaving по DTS.
///
/// Безопасность по потокам:
///   * <see cref="Publish"/> может вызываться из одного или нескольких потоков продьюсера.
///     Обычно из одного. Для нескольких потоков канал безопасен, но порядок
///     A/V interleaving в этом случае — ответственность продьюсера.
///   * Подписка/отписка lock-free через ConcurrentDictionary.
///   * <see cref="GopCache"/> внутренне синхронизирован.
/// </summary>
public sealed class MediaChannel : IDisposable
{
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, IMediaSubscriber> _subscribers = new();
    private readonly CommonConfig _options;

    // _tracks фиксируется один раз продьюсером и больше не меняется.
    // Volatile-чтение достаточно, потому что писатель всегда один (StreamingCore.AttachProducer).
    private MediaTrack[] _tracks = Array.Empty<MediaTrack>();

    // GOP-кеш создаётся в InitializeTracks, когда уже известно — есть ли видео-трек.
    private GopCache? _gopCache;

    // Кешированный snapshot подписчиков, пересчитывается лениво при Subscribe/Unsubscribe.
    // Это позволяет не делать .Values каждый Publish и не аллоцировать IEnumerator.
    // Volatile read — потому что обновляется из разных потоков.
    private IMediaSubscriber[] _subscribersSnapshot = Array.Empty<IMediaSubscriber>();
    private int _snapshotDirty; // 0/1

    // Опции параллельного fan-out, считанные один раз — для горячего пути.
    private readonly ParallelOptions _parallelOptions;
    private readonly int _parallelThreshold;
    private readonly int _slowPublishWarningMs;

    private volatile bool _disposed;
    private long _publishedPackets;
    private long _slowPublishes;

    // Монотонный счётчик пакетов канала. Присваивается каждому пакету в Publish,
    // используется подписчиками для дедупликации на стыке GOP-snapshot ↔ live.
    private long _sequence;

    internal MediaChannel(string path, CommonConfig options, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(options);
        Path = path;
        _options = options;
        _logger = logger ?? NullLogger.Instance;

        _parallelThreshold = _options.ParallelFanoutThreshold <= 0 ? int.MaxValue : _options.ParallelFanoutThreshold;
        _parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2),
        };
        _slowPublishWarningMs = Math.Max(0, 500);
    }

    /// <summary> Путь канала, например "/live/ch0". </summary>
    public string Path { get; }

    /// <summary> Текущий список треков. Пуст, пока продьюсер не привязан. </summary>
    public IReadOnlyList<MediaTrack> Tracks => _tracks;

    /// <summary> Привязан ли продьюсер. </summary>
    public bool HasProducer => _tracks.Length > 0;

    /// <summary> Текущее количество подписчиков. </summary>
    public int SubscriberCount => _subscribers.Count;

    /// <summary> Сколько всего пакетов прошло через канал (диагностика). </summary>
    public long PublishedPacketsCount => Interlocked.Read(ref _publishedPackets);

    /// <summary> Сколько Publish'ей было дольше <see cref="MediaChannelOptions.SlowPublishWarningMs"/>. </summary>
    public long SlowPublishCount => Interlocked.Read(ref _slowPublishes);

    /// <summary>
    /// Событие готовности канала: треки опубликованы.
    /// Полезно для DESCRIBE-запросов, которые пришли раньше продьюсера.
    /// </summary>
    public event Action<MediaChannel>? Ready;

    /// <summary>
    /// Канал освобождён (продьюсер ушёл / dispose). Подписчики обязаны отвалиться.
    /// </summary>
    public event Action<MediaChannel>? Closed;

    // ------------------------------------------------------------------
    // Producer side
    // ------------------------------------------------------------------

    /// <summary>
    /// Вызывается из <see cref="StreamingCore"/> при привязке продьюсера.
    /// Можно вызвать только один раз за время жизни канала.
    /// </summary>
    internal void InitializeTracks(IReadOnlyList<MediaTrack> tracks)
    {
        if (_tracks.Length > 0)
            throw new InvalidOperationException(
                $"Channel '{Path}' already has tracks initialized.");

        if (tracks == null || tracks.Count == 0)
            throw new ArgumentException("Producer must declare at least one track.", nameof(tracks));

        _tracks = tracks.ToArray();

        _gopCache = new GopCache(
            tracks: _tracks.Select(t => (t.Index, t.MediaType)),
            maxGops: _options.CacheGops,
            maxPackets: _options.CacheMaxPackets,
            maxDurationMs: _options.CacheMaxDurationMs);

        _logger.LogInformation(
            "Channel '{Path}' initialized with {Count} tracks: {Tracks}",
            Path, _tracks.Length,
            string.Join(", ", _tracks.Select(t => $"{t.Index}:{t.MediaType}/{t.CodecType}")));

        Ready?.Invoke(this);
    }

    /// <summary>
    /// Опубликовать пакет от продьюсера всем релевантным подписчикам.
    /// </summary>
    /// <remarks>
    /// Метод сам управляет refcount: каждому подписчику и кешу делает <see cref="PooledMediaPacket.AddReference"/>,
    /// в конце освобождает «свою» исходную ссылку.
    /// Поэтому продьюсер передаёт пакет и БОЛЬШЕ его не трогает.
    ///
    /// Важно: байты НЕ копируются. Один пакет лежит в памяти один раз, а в очередях
    /// подписчиков и в GOP-кеше лежат только +1 к рефкаунту.
    /// </remarks>
    public void Publish(PooledMediaPacket packet)
    {
        if (packet == null) throw new ArgumentNullException(nameof(packet));

        if (_disposed)
        {
            packet.ReleaseReference();
            return;
        }

        Interlocked.Increment(ref _publishedPackets);

        // Присваиваем монотонный номер ДО раздачи: и кеш, и подписчики увидят один и тот же
        // SequenceNumber, что позволяет подписчику отбросить дубликаты на стыке snapshot/live.
        packet.SequenceNumber = Interlocked.Increment(ref _sequence);

        // 0) Дать треку шанс обновить свою конфигурацию по содержимому пакета
        //    (например inband SPS/PPS у H.264 при смене резолюции). Каждый трек
        //    знает свой кодек и сам решит, что парсить.
        var tracksSnapshot = _tracks;
        for (int i = 0; i < tracksSnapshot.Length; i++)
        {
            if (tracksSnapshot[i].Index == packet.StreamIndex)
            {
                try { tracksSnapshot[i].TryUpdateFromAccessUnit(packet.Data); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Track {Idx} on '{Path}' failed to parse access unit",
                        packet.StreamIndex, Path);
                }
                break;
            }
        }

        // 1) Положить в GOP-кеш (для будущих подписчиков). Кеш сам делает AddReference.
        _gopCache?.Add(packet);

        // 2) Раздать всем существующим подписчикам.
        //    Используем массив-snapshot: чтение lock-free, обновляется только при
        //    Subscribe/Unsubscribe. Это критично при сотнях/тысячах подписчиков —
        //    ConcurrentDictionary.Values на каждом пакете создаёт мусор.
        var subs = GetSubscribersSnapshot();

        long startTs = (_slowPublishWarningMs > 0) ? Stopwatch.GetTimestamp() : 0;

        if (subs.Length >= _parallelThreshold)
        {
            // Параллельный fan-out.
            // КОНТРАКТ: IMediaSubscriber.Deliver обязан быть non-blocking (TryWrite в Channel<T>).
            //          Это гарантировано MediaSubscriberBase. Если кто-то напишет блокирующий
            //          Deliver — он замедлит только свой партиш Parallel.For, а не весь продьюсер.
            // ВАЖНО: внутри одного подписчика порядок пакетов сохраняется — Publish следующего
            //        пакета ждёт завершения текущего Parallel.For, и за один Publish для одного
            //        подписчика вызывается ровно один Deliver.
            Parallel.For(0, subs.Length, _parallelOptions, i => DeliverOne(subs[i], packet));
        }
        else
        {
            for (int i = 0; i < subs.Length; i++)
                DeliverOne(subs[i], packet);
        }

        if (startTs != 0)
        {
            var elapsedMs = (Stopwatch.GetTimestamp() - startTs) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs >= _slowPublishWarningMs)
            {
                Interlocked.Increment(ref _slowPublishes);
                _logger.LogWarning(
                    "Slow Publish on '{Path}': {Elapsed:F1} ms for {SubCount} subscribers (packet stream={Stream}, key={Key})",
                    Path, elapsedMs, subs.Length, packet.StreamIndex, packet.IsKeyPacket);
            }
        }

        // 3) Освобождаем «исходную» ссылку продьюсера.
        packet.ReleaseReference();
    }

    private void DeliverOne(IMediaSubscriber sub, PooledMediaPacket packet)
    {
        if (!sub.SubscribedTrackIndices.Contains(packet.StreamIndex))
            return;

        packet.AddReference();
        try
        {
            // Контракт Deliver — non-blocking (внутри TryWrite в bounded Channel<T>).
            sub.Deliver(packet);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Subscriber '{SubscriberId}' threw while delivering packet on channel '{Path}'",
                sub.SubscriberId, Path);
            packet.ReleaseReference();
        }
    }

    private IMediaSubscriber[] GetSubscribersSnapshot()
    {
        // Пересоздаём массив только когда подписчик добавился/удалился.
        if (Interlocked.Exchange(ref _snapshotDirty, 0) == 1)
        {
            var values = _subscribers.Values;
            var arr = new IMediaSubscriber[values.Count];
            int i = 0;
            foreach (var v in values) arr[i++] = v;
            Volatile.Write(ref _subscribersSnapshot, arr);
            return arr;
        }
        return Volatile.Read(ref _subscribersSnapshot);
    }

    private void InvalidateSubscribersSnapshot() => Interlocked.Exchange(ref _snapshotDirty, 1);

    // ------------------------------------------------------------------
    // Subscriber side
    // ------------------------------------------------------------------

    /// <summary>
    /// Подписаться на канал.
    /// При наличии в GOP-кеше последнего ключевого кадра — подписчик ПОЛУЧИТ snapshot
    /// (последний GOP) ДО первого нового live-пакета. Это гарантирует, что клиент
    /// сможет начать декодирование немедленно, без ожидания следующего I-frame.
    ///
    /// Можно подписываться до прихода продьюсера — тогда snapshot будет пуст,
    /// но как только продьюсер появится и пришлёт первый keyframe, поток пойдёт.
    /// </summary>
    public void Subscribe(IMediaSubscriber subscriber)
    {
        if (subscriber == null) throw new ArgumentNullException(nameof(subscriber));
        if (_disposed) throw new ObjectDisposedException(nameof(MediaChannel));

        if (!_subscribers.TryAdd(subscriber.SubscriberId, subscriber))
            throw new InvalidOperationException(
                $"Subscriber '{subscriber.SubscriberId}' already subscribed to channel '{Path}'.");

        InvalidateSubscribersSnapshot();

        _logger.LogDebug("Subscriber '{Id}' joined channel '{Path}' (total={Count})",
            subscriber.SubscriberId, Path, _subscribers.Count);

        // Отдать snapshot из GOP-кеша.
        //
        // Гонка snapshot↔live устранена так:
        //   * Подписчик уже добавлен в _subscribers (выше), поэтому с этого момента он
        //     получает live-пакеты — но в режиме "priming" он их НЕ отдаёт клиенту,
        //     а копит во внутреннем буфере.
        //   * DeliverSnapshot вызывается ВСЕГДА (даже с пустым массивом). Он отдаёт
        //     snapshot, затем сливает накопленный live-буфер, отбрасывая дубликаты по
        //     SequenceNumber (всё, что ≤ максимального номера в snapshot — уже есть в нём),
        //     и переключает подписчика в обычный режим.
        // Итог: ни дублей, ни пропусков, и БЕЗ локов на горячем пути Publish.
        var cache = _gopCache;
        var snapshot = cache?.Snapshot() ?? Array.Empty<PooledMediaPacket>();
        try
        {
            subscriber.DeliverSnapshot(snapshot);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Subscriber '{Id}' threw while accepting GOP snapshot on channel '{Path}'",
                subscriber.SubscriberId, Path);
            // Если подписчик не взял — освобождаем все ссылки.
            foreach (var p in snapshot)
            {
                try { p.ReleaseReference(); } catch { /* ignore */ }
            }
        }
    }

    /// <summary>
    /// Отписаться. Безопасно вызывать повторно.
    /// </summary>
    public void Unsubscribe(IMediaSubscriber subscriber)
    {
        if (subscriber == null) return;
        Unsubscribe(subscriber.SubscriberId);
    }

    /// <summary>
    /// Отписаться по идентификатору.
    /// </summary>
    public void Unsubscribe(string subscriberId)
    {
        if (_subscribers.TryRemove(subscriberId, out var sub))
        {
            InvalidateSubscribersSnapshot();
            _logger.LogDebug("Subscriber '{Id}' left channel '{Path}' (total={Count})",
                subscriberId, Path, _subscribers.Count);
        }
    }

    /// <summary>
    /// Найти трек по индексу.
    /// </summary>
    public MediaTrack? GetTrackByIndex(int index)
    {
        var snapshot = _tracks;
        for (int i = 0; i < snapshot.Length; i++)
            if (snapshot[i].Index == index)
                return snapshot[i];
        return null;
    }

    /// <summary>
    /// Найти трек по строковому идентификатору (используется в URL — например "trackID=0").
    /// </summary>
    public MediaTrack? GetTrackById(string trackId)
    {
        var snapshot = _tracks;
        for (int i = 0; i < snapshot.Length; i++)
            if (string.Equals(snapshot[i].TrackId, trackId, StringComparison.OrdinalIgnoreCase))
                return snapshot[i];
        return null;
    }

    // ------------------------------------------------------------------
    // Lifecycle
    // ------------------------------------------------------------------

    /// <summary>
    /// Вызывается StreamingCore при удалении канала.
    /// Все подписчики дёргаются за Dispose, чтобы корректно завершили свои сокеты.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var snapshot = _subscribers.ToArray();
        _subscribers.Clear();

        foreach (var kv in snapshot)
        {
            try
            {
                kv.Value.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Subscriber '{Id}' threw on Dispose for channel '{Path}'",
                    kv.Key, Path);
            }
        }

        _gopCache?.Dispose();
        _gopCache = null;

        Closed?.Invoke(this);
        _tracks = Array.Empty<MediaTrack>();
    }
}
