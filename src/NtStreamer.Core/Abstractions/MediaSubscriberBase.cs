using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

/// <summary>
/// Удобная база для протокол-специфичных подписчиков (RTSP / RTMP / WebRTC и т.п.).
///
/// Что делает за вас:
///   * Хранит фильтр по индексам треков.
///   * Гарантирует доставку пакетов в ОДНОМ фоновом таске,
///     чтобы реализация <see cref="SendPacketAsync"/> могла писать в сокет без локов.
///   * Per-track «keyframe gate»: для видеотреков дропает все non-key пакеты, пока
///     не пришёл первый ключевой. Это safety-механизм НА СЛУЧАЙ если GOP-кеш канала
///     был пуст (продьюсер ещё не успел сгенерировать первый I-frame). В нормальной
///     ситуации GOP-кеш отдаст snapshot, начинающийся с keyframe, и эта проверка
///     просто пропустит первый же пакет.
///   * Реализует ограниченную очередь с политикой DropOldest, чтобы медленный клиент
///     не тормозил продьюсера. Если клиент медленный — он теряет САМЫЕ СТАРЫЕ пакеты,
///     то есть всегда показывает «свежее видео», просто моргнёт.
///   * Корректно делает <see cref="PooledMediaPacket.ReleaseReference"/> в любой ситуации
///     (drop, ошибка, отписка).
///
/// Реализующему классу остаётся переопределить лишь <see cref="SendPacketAsync"/>:
/// "взять байты пакета, упаковать по правилам своего протокола, отправить клиенту".
///
/// Память:
///   * Никаких копий байт. В очереди лежат указатели на <see cref="PooledMediaPacket"/>,
///     каждый с +1 к refcount.
///   * Очередь bounded — расход памяти ограничен сверху queueCapacity * sizeof(ref).
/// </summary>
public abstract class MediaSubscriberBase : IMediaSubscriber
{
    private readonly Channel<PooledMediaPacket> _queue;
    private readonly HashSet<int> _trackFilter;

    // Per-track флаг "видели ли мы уже keyframe и можно ли пускать non-key пакеты".
    // Индексов мало (обычно 2), поэтому Dictionary — самый практичный вариант.
    private readonly Dictionary<int, bool> _keyFrameSeen;

    private readonly CancellationTokenSource _cts = new();
    private readonly Task _workerTask;

    private long _droppedPackets;
    private long _sentPackets;
    private volatile bool _disposed;

    // ── Priming (устранение гонки snapshot↔live) ────────────────────────────
    // Пока подписчик не получил GOP-snapshot, live-пакеты не идут в очередь, а
    // копятся в _primeHold. Как только DeliverSnapshot отдал snapshot — холд
    // сливается (с дедупликацией по SequenceNumber) и подписчик переходит в live.
    // _priming: 1 = копим, 0 = обычный режим. Проверяется первым в Deliver,
    // поэтому для уже-live подписчиков накладные расходы — один volatile-read.
    private volatile int _priming = 1;
    private readonly object _primeLock = new();
    private List<PooledMediaPacket>? _primeHold = new();

    protected ILogger Logger { get; }
    protected IMediaChannel Channel { get; }

    public string SubscriberId { get; }
    public string ConnectionId { get; }

    public IReadOnlyCollection<int> SubscribedTrackIndices => _trackFilter;

    /// <summary> Сколько пакетов было дропнуто из-за переполнения / закрытия / keyframe-ожидания. </summary>
    public long DroppedPackets => Interlocked.Read(ref _droppedPackets);

    /// <summary> Сколько пакетов реально отправлено клиенту. </summary>
    public long SentPackets => Interlocked.Read(ref _sentPackets);

    /// <param name="channel">Канал, к которому привязывается подписчик.</param>
    /// <param name="subscriberId">Уникальный id (например remote-endpoint).</param>
    /// <param name="trackIndices">Какие треки канала забирать.</param>
    /// <param name="queueCapacity">Максимум пакетов в очереди подписчика.</param>
    /// <param name="logger">Логгер.</param>
    /// <param name="connectionId">Id подключения для метрик.</param>
    protected MediaSubscriberBase(
        IMediaChannel channel,
        string subscriberId,
        IEnumerable<int> trackIndices,
        int queueCapacity = 512,
        ILogger? logger = null,
        string? connectionId = null)
    {
        Channel = channel ?? throw new ArgumentNullException(nameof(channel));
        SubscriberId = subscriberId ?? throw new ArgumentNullException(nameof(subscriberId));
        ConnectionId = connectionId ?? string.Empty;
        Logger = logger ?? NullLogger.Instance;

        _trackFilter = new HashSet<int>(trackIndices);
        if (_trackFilter.Count == 0)
            throw new ArgumentException("At least one track must be subscribed.", nameof(trackIndices));

        _keyFrameSeen = new Dictionary<int, bool>(_trackFilter.Count);
        foreach (var idx in _trackFilter)
        {
            var track = channel.GetTrackByIndex(idx);
            // Если трек ещё не зарегистрирован (DESCRIBE опередил продьюсера) —
            // считаем по умолчанию что keyframe нужен только для видео.
            // Аудио по конвенции всегда помечается IsKeyPacket=true в продьюсере,
            // поэтому даже если default неверен — первый аудио-пакет всё равно пройдёт.
            _keyFrameSeen[idx] = !(track?.RequiresKeyFrame ?? false);
        }

        _queue = System.Threading.Channels.Channel.CreateBounded<PooledMediaPacket>(
            new BoundedChannelOptions(queueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest, // не блокируем продьюсера
                AllowSynchronousContinuations = false,
            },
            itemDropped: DroppedByQueue);

        _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));
    }

    private void DroppedByQueue(PooledMediaPacket dropped)
    {
        Interlocked.Increment(ref _droppedPackets);
        // Очередь дропнула из-за переполнения — освобождаем refcount.
        try { dropped.ReleaseReference(); }
        catch { /* ignore */ }
    }

    /// <summary>
    /// Вызывается из <see cref="MediaChannel.Publish"/>. Канал уже сделал AddReference.
    /// Здесь мы либо берём пакет в очередь, либо дропаем (тогда сразу Release).
    /// </summary>
    public void Deliver(PooledMediaPacket packet)
    {
        if (_disposed)
        {
            packet.ReleaseReference();
            return;
        }

        // Priming: пока не получили snapshot — копим live-пакеты, а не отдаём в очередь.
        // Это исключает гонку "snapshot пришёл позже первых live-пакетов".
        if (_priming == 1)
        {
            lock (_primeLock)
            {
                if (_priming == 1)
                {
                    // _primeHold != null, пока _priming == 1.
                    _primeHold!.Add(packet);
                    return;
                }
            }
            // _priming успел стать 0, пока мы брали лок — падаем в обычный путь ниже.
        }

        EnqueueLive(packet);
    }

    /// <summary>
    /// Обычная доставка одного live-пакета: keyframe-gate + запись в очередь.
    /// Канал/холд уже сделали AddReference; здесь мы либо передаём владение очереди,
    /// либо освобождаем ссылку при дропе.
    /// </summary>
    private void EnqueueLive(PooledMediaPacket packet)
    {
        // Per-track keyframe gate (safety net; GOP-кеш обычно уже отдал snapshot с keyframe).
        if (!_keyFrameSeen.TryGetValue(packet.StreamIndex, out var seen))
        {
            // Этого трека нет в фильтре — теоретически сюда не должны попасть,
            // но на всякий случай освободим.
            packet.ReleaseReference();
            return;
        }

        if (!seen)
        {
            if (!packet.IsKeyPacket)
            {
                // Ждём первый key frame для этого трека.
                Interlocked.Increment(ref _droppedPackets);
                packet.ReleaseReference();
                return;
            }
            _keyFrameSeen[packet.StreamIndex] = true;
        }

        if (!_queue.Writer.TryWrite(packet))
        {
            // Writer закрыт.
            Interlocked.Increment(ref _droppedPackets);
            packet.ReleaseReference();
        }
    }

    /// <summary>
    /// Принять snapshot из GOP-кеша.
    /// Snapshot уже гарантированно начинается с keyframe для каждого видео-трека,
    /// поэтому keyframe-gate взводится сразу.
    /// </summary>
    public void DeliverSnapshot(PooledMediaPacket[] snapshot)
    {
        snapshot ??= Array.Empty<PooledMediaPacket>();

        if (_disposed)
        {
            foreach (var p in snapshot)
            {
                try { p.ReleaseReference(); } catch { /* ignore */ }
            }
            // Холд тоже надо освободить — на случай если Deliver успел в него положить.
            FlushHoldOnDispose();
            return;
        }

        // 1) Отдаём snapshot в очередь и запоминаем максимальный SequenceNumber —
        //    это «граница»: всё, что в накопленном live-холде имеет номер ≤ cut,
        //    уже присутствует в snapshot и является дубликатом.
        long cut = -1;
        for (int i = 0; i < snapshot.Length; i++)
        {
            var packet = snapshot[i];

            // Фильтр по трекам — в кеше пакеты разных треков перемешаны.
            if (!_trackFilter.Contains(packet.StreamIndex))
            {
                packet.ReleaseReference();
                continue;
            }

            if (packet.SequenceNumber > cut)
                cut = packet.SequenceNumber;

            // Для всех треков, у которых пришёл хотя бы один пакет из snapshot,
            // считаем gate открытым: для видео — потому что snapshot начинается с keyframe;
            // для аудио — потому что аудио всегда «играет».
            _keyFrameSeen[packet.StreamIndex] = true;

            if (!_queue.Writer.TryWrite(packet))
            {
                Interlocked.Increment(ref _droppedPackets);
                packet.ReleaseReference();
            }
        }

        // 2) Сливаем накопленный live-холд и переключаемся в обычный режим.
        List<PooledMediaPacket>? hold;
        lock (_primeLock)
        {
            hold = _primeHold;
            _primeHold = null;
            _priming = 0;
        }

        if (hold == null || hold.Count == 0)
            return;

        // Порядок холда — порядок прихода (= порядок SequenceNumber), но на всякий
        // случай сортируем, т.к. Deliver мог вызываться из нескольких потоков продьюсера.
        hold.Sort(static (a, b) => a.SequenceNumber.CompareTo(b.SequenceNumber));

        foreach (var packet in hold)
        {
            // Дубликат snapshot'а — отбрасываем.
            if (packet.SequenceNumber <= cut)
            {
                Interlocked.Increment(ref _droppedPackets);
                packet.ReleaseReference();
                continue;
            }

            // Новый пакет — через обычный путь (с keyframe-gate, если snapshot был пуст).
            EnqueueLive(packet);
        }
    }

    /// <summary>Освободить накопленный priming-холд (при dispose до перехода в live).</summary>
    private void FlushHoldOnDispose()
    {
        List<PooledMediaPacket>? hold;
        lock (_primeLock)
        {
            hold = _primeHold;
            _primeHold = null;
            _priming = 0;
        }
        if (hold == null) return;
        foreach (var p in hold)
        {
            try { p.ReleaseReference(); } catch { /* ignore */ }
        }
    }

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var packet in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await SendPacketAsync(packet, ct).ConfigureAwait(false);
                    Interlocked.Increment(ref _sentPackets);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex,
                        "Subscriber '{Id}' failed to send packet on channel '{Path}'. Closing.",
                        SubscriberId, Channel.Path);
                    // Любая ошибка отправки клиенту = клиент мёртв. Снимаем подписку.
                    break;
                }
                finally
                {
                    packet.ReleaseReference();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // ok
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Subscriber '{Id}' worker crashed", SubscriberId);
        }
        finally
        {
            DrainQueue();
            try { OnClosed(); } catch { /* ignore */ }
            Channel.Unsubscribe(this);
        }
    }

    private void DrainQueue()
    {
        while (_queue.Reader.TryRead(out var pkt))
        {
            try { pkt.ReleaseReference(); }
            catch { /* ignore */ }
        }
    }

    /// <summary>
    /// Сериализовать пакет в формат протокола и отправить клиенту.
    /// Throw = клиент будет отключён.
    /// </summary>
    protected abstract ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken);

    /// <summary>
    /// Хук, вызываемый ровно один раз после остановки воркера.
    /// </summary>
    protected virtual void OnClosed() { }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Освобождаем priming-холд, если подписчик умер до получения snapshot.
        FlushHoldOnDispose();

        _queue.Writer.TryComplete();
        try { _cts.Cancel(); }
        catch (ObjectDisposedException) { }

        // Не ждём воркер синхронно — Dispose может вызываться из самого воркера.
        // Но даём ему шанс корректно завершиться.
        try
        {
            if (!_workerTask.IsCompleted)
                _workerTask.Wait(TimeSpan.FromSeconds(1));
        }
        catch { /* ignore */ }

        try { _cts.Dispose(); } catch { /* ignore */ }
    }
}
