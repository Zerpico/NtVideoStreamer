using System;
using System.Collections.Generic;
using System.Threading;

namespace NtStreamer.Core.Media;

/// <summary>
/// Кольцевой буфер последних пакетов канала ("GOP cache" в терминологии SRS).
///
/// Назначение:
///   1. Новый подписчик, который подключается в середине трансляции, получает
///      "снимок" последних пакетов начиная с последнего keyframe → может сразу
///      начать декодировать, без ожидания следующего I-frame (это критично, иначе
///      RTSP-клиент будет ждать до длительности GOP, что может быть 2–5 секунд).
///   2. Одновременно это — естественный ChunkedStorage: ограниченный по длительности
///      буфер «последние N секунд», который не разрастается.
///
/// Подход (как у SRS):
///   * Храним ссылки на <see cref="PooledMediaPacket"/> (с +1 к refcount), не копируем байты.
///   * Считаем количество видео keyframe'ов в буфере (GOP-границы).
///   * Когда новый keyframe — старые GOP'ы выкидываем, оставляя только последние N (по умолчанию 1).
///   * Аудио и субтитры идут как «приклеенные» к текущему GOP — выкидываются вместе с ним.
///
/// Если в канале нет видео (только аудио) — поведение деградирует до простого
/// time-window буфера: храним пакеты в пределах <see cref="_maxDurationMs"/>.
///
/// Потокобезопасность:
///   * <see cref="TryAdd"/> и <see cref="Snapshot"/> синхронизируются <c>_lock</c>.
///   * Кэш сам управляет refcount: при добавлении делает AddReference, при выкидывании ReleaseReference.
///   * Snapshot возвращает массив, в котором каждый пакет имеет +1 ссылку — потребитель обязан Release.
/// </summary>
public sealed class GopCache : IDisposable
{
    private readonly object _lock = new();
    // Кольцевой буфер реализуем через List<>: пакетов в обычном GOP десятки, ResizeMode редкий.
    // Можно переехать на двусвязный список, но List<> в нашем размере ~30-150 элементов быстрее.
    private readonly List<PooledMediaPacket> _packets;

    // Сколько keyframe'ов сейчас лежит в буфере. >= 1 означает что есть полный GOP.
    private int _keyframeCount;

    // Конфигурация.
    private readonly int _maxGops;
    private readonly int _maxPackets;
    private readonly TimeSpan _maxDurationMs;

    // Для time-window режима (аудио без видео).
    private TimeSpan _firstTimestamp = TimeSpan.Zero;
    private TimeSpan _lastTimestamp = TimeSpan.Zero;
    private bool _hasVideoTrack;

    private bool _disposed;

    /// <param name="maxGops">
    /// Максимум GOP'ов в кеше. 1 = только последний полный GOP (минимальная latency).
    /// 2–3 = больше буфер для подписчиков с медленным стартом, но больше памяти.
    /// </param>
    /// <param name="maxPackets">Жёсткий лимит количества пакетов (защита от утечек).</param>
    /// <param name="maxDurationMs">Жёсткий лимит длительности (мс).</param>
    /// <param name="hasVideoTrack">
    /// true, если канал содержит видео-трек. В этом случае мы режем буфер по keyframe-границам.
    /// false (только аудио) → режем по time-window.
    /// </param>
    public GopCache(
        bool hasVideoTrack,
        int maxGops = 1,
        int maxPackets = 1024,
        long maxDurationMs = 5000)
    {
        _hasVideoTrack = hasVideoTrack;
        _maxGops = Math.Max(1, maxGops);
        _maxPackets = Math.Max(8, maxPackets);
        _maxDurationMs = TimeSpan.FromMilliseconds(Math.Max(500, maxDurationMs));
        _packets = new List<PooledMediaPacket>(128);
    }

    /// <summary> Текущее количество пакетов в кеше. </summary>
    public int Count
    {
        get { lock (_lock) return _packets.Count; }
    }

    /// <summary> Есть ли в кеше хотя бы один keyframe (т.е. имеет смысл отдавать новому подписчику). </summary>
    public bool HasKeyFrame
    {
        get { lock (_lock) return _keyframeCount > 0; }
    }

    /// <summary>
    /// Положить пакет в кеш. Делает <see cref="PooledMediaPacket.AddReference"/>.
    /// </summary>
    public void Add(PooledMediaPacket packet)
    {
        if (packet == null) throw new ArgumentNullException(nameof(packet));

        lock (_lock)
        {
            if (_disposed)
                return;

            // Кладём пакет в буфер ПЕРЕД проверкой лимитов — иначе ShrinkOneGopLocked
            // не увидит "второй" keyframe и может зациклиться.
            packet.AddReference();
            _packets.Add(packet);

            // Запоминаем временную метку (для time-window режима).
            if (_packets.Count == 1)
                _firstTimestamp = TimeSpan.FromTicks(packet.Timestamp);
            _lastTimestamp = TimeSpan.FromTicks(packet.Timestamp);

            // Новый видео-keyframe — это начало нового GOP.
            bool isNewGop = _hasVideoTrack &&
                            packet.MediaType == MediaType.Video &&
                            packet.IsKeyPacket;

            if (isNewGop)
            {
                _keyframeCount++;
                // Если перевалили лимит GOP'ов — отрезаем самые старые.
                // ShrinkOneGopLocked умеет «не нашёл» → выходим, иначе будет вечный цикл.
                while (_keyframeCount > _maxGops)
                {
                    if (!ShrinkOneGopLocked())
                        break;
                }
            }

            // Защита от переполнения: жёсткие лимиты по количеству и длительности.
            EnforceHardLimitsLocked();
        }
    }

    /// <summary>
    /// Срезать один (самый старый) GOP: всё с начала буфера, не включая второй keyframe.
    /// Возвращает true, если что-то было удалено.
    /// </summary>
    private bool ShrinkOneGopLocked()
    {
        // Найти индекс ВТОРОГО keyframe (это начало следующего GOP).
        int cutTo = -1;
        int kfSeen = 0;
        for (int i = 0; i < _packets.Count; i++)
        {
            if (_packets[i].MediaType == MediaType.Video && _packets[i].IsKeyPacket)
            {
                kfSeen++;
                if (kfSeen == 2)
                {
                    cutTo = i;
                    break;
                }
            }
        }

        if (cutTo <= 0)
        {
            // Странная ситуация: счётчик keyframe'ов рассинхронился с содержимым буфера.
            // Скорректируем счётчик и выйдем, чтобы не зациклиться.
            _keyframeCount = Math.Max(0, kfSeen);
            return false;
        }

        // Освобождаем пакеты [0..cutTo).
        for (int i = 0; i < cutTo; i++)
        {
            try { _packets[i].ReleaseReference(); } catch { /* ignore */ }
        }
        _packets.RemoveRange(0, cutTo);
        _keyframeCount--;

        if (_packets.Count > 0)
            _firstTimestamp = TimeSpan.FromTicks(_packets[0].Timestamp);
        return true;
    }

    /// <summary>
    /// Жёсткие лимиты на случай аномалий (нет keyframe вообще / поток только аудио).
    /// </summary>
    private void EnforceHardLimitsLocked()
    {
        // Лимит по количеству — отрежем половину FIFO (амортизированный O(1)).
        if (_packets.Count > _maxPackets)
        {
            int toDrop = _packets.Count - _maxPackets;
            for (int i = 0; i < toDrop; i++)
            {
                if (_packets[i].MediaType == MediaType.Video && _packets[i].IsKeyPacket)
                    _keyframeCount = Math.Max(0, _keyframeCount - 1);
                try { _packets[i].ReleaseReference(); } catch { /* ignore */ }
            }
            _packets.RemoveRange(0, toDrop);

            if (_packets.Count > 0)
                _firstTimestamp = TimeSpan.FromTicks(_packets[0].Timestamp);
        }

        // Лимит по длительности (для time-window режима, или если поток только аудио).
        // Сравниваем по Timestamp (продьюсер должен класть нормализованный ms или ticks).
        // Если продьюсер использует разные timebase для разных треков — буфер всё равно
        // не выйдет за _maxPackets, поэтому это запасной механизм.
        var durationMs = _lastTimestamp - _firstTimestamp;
        if (durationMs > _maxDurationMs * 2) // *2 чтобы не дёргаться на каждом пакете
        {
            int dropTo = 0;
            for (int i = 0; i < _packets.Count; i++)
            {
                if (_lastTimestamp - TimeSpan.FromTicks(_packets[i].Timestamp) <= _maxDurationMs)
                {
                    dropTo = i;
                    break;
                }
            }

            if (dropTo > 0)
            {
                for (int i = 0; i < dropTo; i++)
                {
                    if (_packets[i].MediaType == MediaType.Video && _packets[i].IsKeyPacket)
                        _keyframeCount = Math.Max(0, _keyframeCount - 1);
                    try { _packets[i].ReleaseReference(); } catch { /* ignore */ }
                }
                _packets.RemoveRange(0, dropTo);
                if (_packets.Count > 0)
                    _firstTimestamp = TimeSpan.FromTicks(_packets[0].Timestamp);
            }
        }
    }

    /// <summary>
    /// Сделать снимок кеша для нового подписчика.
    /// Возвращает массив пакетов в порядке прибытия (т.е. с сохранённым A/V interleaving).
    /// Каждый пакет имеет +1 к refcount — потребитель ОБЯЗАН вызвать <see cref="PooledMediaPacket.ReleaseReference"/>.
    ///
    /// Поведение:
    ///   * Если есть keyframe — возвращаются пакеты начиная с НЕГО (всё до — мусор для нового клиента).
    ///   * Если keyframe нет (например только аудио или ещё не пришёл) — возвращается весь буфер.
    ///   * Если буфер пуст — пустой массив.
    /// </summary>
    public PooledMediaPacket[] Snapshot()
    {
        lock (_lock)
        {
            if (_disposed || _packets.Count == 0)
                return Array.Empty<PooledMediaPacket>();

            // Найдём индекс ПЕРВОГО keyframe в буфере (он же начало самого старого хранимого GOP).
            int start = 0;
            if (_hasVideoTrack && _keyframeCount > 0)
            {
                for (int i = 0; i < _packets.Count; i++)
                {
                    if (_packets[i].MediaType == MediaType.Video && _packets[i].IsKeyPacket)
                    {
                        start = i;
                        break;
                    }
                }
            }
            else if (_hasVideoTrack && _keyframeCount == 0)
            {
                // Видеотрек есть, но keyframe ещё не было. Нет смысла отдавать P-frames —
                // подписчик не сможет декодировать. Лучше отдадим пустой массив,
                // и подписчик дождётся первого keyframe из live-стрима.
                return Array.Empty<PooledMediaPacket>();
            }

            int count = _packets.Count - start;
            var result = new PooledMediaPacket[count];
            for (int i = 0; i < count; i++)
            {
                var p = _packets[start + i];
                p.AddReference();
                result[i] = p;
            }
            return result;
        }
    }

    /// <summary>
    /// Очистить кеш и освободить все ссылки.
    /// </summary>
    public void Clear()
    {
        lock (_lock)
        {
            foreach (var p in _packets)
            {
                try { p.ReleaseReference(); } catch { /* ignore */ }
            }
            _packets.Clear();
            _keyframeCount = 0;
            _firstTimestamp = TimeSpan.Zero;
            _lastTimestamp = TimeSpan.Zero;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        Clear();
    }
}
