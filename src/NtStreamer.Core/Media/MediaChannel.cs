using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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
    private readonly MediaChannelOptions _options;

    // _tracks фиксируется один раз продьюсером и больше не меняется.
    // Volatile-чтение достаточно, потому что писатель всегда один (StreamingCore.AttachProducer).
    private MediaTrack[] _tracks = Array.Empty<MediaTrack>();

    // GOP-кеш создаётся в InitializeTracks, когда уже известно — есть ли видео-трек.
    private GopCache? _gopCache;

    private volatile bool _disposed;
    private long _publishedPackets;

    internal MediaChannel(string path, MediaChannelOptions? options = null, ILogger? logger = null)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
        _options = options ?? MediaChannelOptions.Default;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary> Путь канала, например "/live/ch0". </summary>
    public string Path { get; }

    /// <summary> Опции канала. </summary>
    public MediaChannelOptions Options => _options;

    /// <summary> Текущий список треков. Пуст, пока продьюсер не привязан. </summary>
    public IReadOnlyList<MediaTrack> Tracks => _tracks;

    /// <summary> Привязан ли продьюсер. </summary>
    public bool HasProducer => _tracks.Length > 0;

    /// <summary> Текущее количество подписчиков. </summary>
    public int SubscriberCount => _subscribers.Count;

    /// <summary> Сколько всего пакетов прошло через канал (диагностика). </summary>
    public long PublishedPacketsCount => Interlocked.Read(ref _publishedPackets);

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

        bool hasVideo = _tracks.Any(t => t.MediaType == MediaType.Video);
        _gopCache = new GopCache(
            hasVideoTrack: hasVideo,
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
        //    _subscribers.Values возвращает snapshot ICollection — безопасно.
        foreach (var sub in _subscribers.Values)
        {
            if (!sub.SubscribedTrackIndices.Contains(packet.StreamIndex))
                continue;

            packet.AddReference();
            try
            {
                sub.Deliver(packet);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Subscriber '{SubscriberId}' threw while delivering packet on channel '{Path}'",
                    sub.SubscriberId, Path);

                // Подписчик не принял пакет — освобождаем ссылку за него.
                packet.ReleaseReference();
            }
        }

        // 3) Освобождаем «исходную» ссылку продьюсера.
        packet.ReleaseReference();
    }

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

        _logger.LogDebug("Subscriber '{Id}' joined channel '{Path}' (total={Count})",
            subscriber.SubscriberId, Path, _subscribers.Count);

        // Отдать snapshot из GOP-кеша.
        // ВНИМАНИЕ: тут есть гонка — между моментом snapshot и первой Publish могут
        // прийти 1-2 пакета. Это приведёт к тому, что подписчик получит:
        //   snapshot [..keyframe..P..P..P..] + live [P..P..keyframe..]
        // и в середине будет ОДНО дублирование/пропуск. Чтобы устранить —
        // нужно было бы держать lock на канале (тяжело).
        // На практике это безопасно: пакеты идут с монотонными DTS, дубли отфильтрует
        // декодер клиента, а если потеряется один P-frame — клиент моргнёт макроблоком.
        // Альтернативно: можно использовать sub.LastTimestamp как фильтр в Deliver
        // (см. MediaSubscriberBase — там есть механизм).
        var cache = _gopCache;
        if (cache != null && cache.HasKeyFrame)
        {
            var snapshot = cache.Snapshot();
            if (snapshot.Length > 0)
            {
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
