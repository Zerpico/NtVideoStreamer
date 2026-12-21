using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Services;

/// <summary>
/// Ограниченный журнал медиапакетов канала: общая история для начального replay
/// и последующего непрерывного чтения live-потока несколькими читателями.
/// </summary>
/// <remarks>
/// <para>
/// Пакеты всех треков лежат в одном кольцевом массиве в порядке публикации.
/// Каждой публикации соответствует возрастающая позиция, а у каждого читателя
/// есть свой курсор. Поэтому переход от сохранённой истории к live не требует
/// переключения очередей: читатель просто продолжает двигаться по журналу.
/// Журнал не сортирует пакеты по времени, не меняет PTS/DTS, не выполняет muxing
/// и не отправляет данные в сеть — доставка и обработка находятся вне него.
/// </para>
/// <para>
/// История для подключения хранится по-разному в зависимости от состава канала.
/// При наличии видео сохраняются начала последних maxGops GOP каждого видеотрека
/// и всё необходимое между ними и концом журнала. Начало GOP — ключевой пакет.
/// Видеотрек, у которого ещё нет сохранённого ключевого пакета, не удерживает
/// чужую историю. В канале без видео используется окно maxDurationMs по DTS
/// (или PTS, если DTS отсутствует). Это политика хранения, а не исправление
/// временной шкалы: скачки исходных меток журнал не нормализует.
/// </para>
/// <para>
/// Новый читатель выбирает треки. Для каждого видеотрека точка входа — последний
/// ещё доступный ключевой пакет, а не самый старый из сохранённых GOP.
/// При выборе нескольких видеотреков чтение начинается с самой ранней из этих
/// точек входа; каждый трек пропускается до своей точки. Аудио и другие выбранные
/// треки читаются с общей границы публикаций, без независимого обнуления времени.
/// Если у выбранного видеотрека ключевого пакета нет, его зависимые пакеты
/// пропускаются до следующего ключевого. Если точек входа нет у всех выбранных
/// видеотреков, читатель начинает с live, а не с накопленного старого аудио.
/// </para>
/// <para>
/// Старые пакеты удаляются по двум причинам. Штатная очистка освобождает префикс,
/// который уже не нужен ни для истории подключения, ни действующим читателям.
/// Непрочитанные позиции читателей могут временно удерживать более старую историю.
/// Но жёсткие ограничения числа записей и байтов важнее любого курсора:
/// при Append самые старые записи вытесняются, пока новый пакет не поместится.
/// Байты учитываются по AllocatedSize, то есть по размеру выделенного буфера,
/// а не только полезной нагрузки. Пакет больше всего байтового бюджета вообще
/// не сохраняется: предыдущая история освобождается, но позиция публикации
/// всё равно расходуется, чтобы существующие читатели увидели разрыв.
/// </para>
/// <para>
/// Отставший за начало журнала курсор получает Overrun. Журнал не перескакивает
/// молча к оставшимся пакетам: продолжать декодирование после потери зависимых
/// кадров небезопасно. Решение о завершении или переподключении читателя принимает
/// слой доставки. Это отличается от штатного пропуска невыбранных треков,
/// пакетов до точки входа и видеопакетов в ожидании ключевого кадра.
/// Empty означает, что читатель догнал live; после него можно асинхронно ждать
/// публикацию через WaitForDataAsync. Closed означает закрытие курсора или журнала.
/// </para>
/// <para>
/// Содержимое пакетов не копируется. Append заимствует аргумент и берёт отдельную
/// ссылку только для сохранённой записи; исходной ссылкой по-прежнему владеет
/// вызывающий код. Успешный TryRead отдаёт читателю ещё одну ссылку, которую тот
/// обязан освободить. Вытеснение и Dispose освобождают только ссылки журнала:
/// уже выданный пакет остаётся действительным до освобождения его читателем.
/// Поэтому лимит журнала не является лимитом всей памяти канала — очереди доставки
/// и пакеты в обработке учитываются отдельно.
/// </para>
/// <para>
/// Изменение журнала и курсоров защищено общей блокировкой; один курсор предназначен
/// для одного потребителя. Ожидание новых данных не удерживает поток и использует
/// общий сигнал публикации. Отмена ожидания одного читателя не отменяет этот сигнал
/// для остальных. Отключение курсора позволяет сразу освободить удерживаемую им
/// историю, если она больше никому не нужна.
/// </para>
/// </remarks>
internal sealed class MediaPacketJournal : IDisposable
{
    // DASH/HLS snapshot стартует с двух полных GOP позади текущего частичного GOP:
    // этого достаточно, чтобы сразу собрать два keyframe-aligned сегмента.
    internal const int MinimumSnapshotKeyFrameStarts = 3;

    private readonly object _sync = new();
    private readonly PooledMediaPacket?[] _entries;
    private readonly HashSet<Cursor> _readers = new();
    private readonly Dictionary<int, TrackIndex> _tracks = new();
    private readonly long _maxBytes;
    private readonly int _maxGops;
    private readonly TimeSpan _maxDuration;
    private readonly bool _hasVideo;
    private TimeSpan _latestDecodeTime;
    private long _audioStart;
    private long _latestVideoStart = -1;
    private long _head;
    private long _tail;
    private long _bytes;
    private bool _disposed;
    private TaskCompletionSource? _changed;

    private sealed class TrackIndex
    {
        public readonly bool RequiresKeyFrame;
        public long LatestStart = -1;
        public readonly Queue<long> RetainedStarts = new();
        public TrackIndex(bool requiresKeyFrame) => RequiresKeyFrame = requiresKeyFrame;
    }

    internal sealed class Cursor : IMediaPacketReader
    {
        internal readonly MediaPacketJournal Owner;
        internal readonly Dictionary<int, long> Starts;
        internal readonly HashSet<int> WaitingForKeyFrame = new();
        internal long Position;
        internal bool Disposed;
        internal Cursor(MediaPacketJournal owner, Dictionary<int, long> starts, long position)
            => (Owner, Starts, Position) = (owner, starts, position);

        public MediaPacketReadResult TryRead(out PooledMediaPacket? packet)
            => Owner.TryRead(this, out packet);

        // Курсор журнала ничего не выбрасывает сам: Overrun означает, что история уже ушла вперёд.
        public long DroppedPackets => 0;

        public ValueTask WaitForDataAsync(CancellationToken cancellationToken = default)
            => Owner.WaitForDataAsync(this, cancellationToken);

        public void Dispose() => Owner.Detach(this);
    }

    public MediaPacketJournal(IEnumerable<(int Index, bool RequiresKeyFrame)> tracks,
        int capacity, long maxBytes, int maxGops = 1, long maxDurationMs = 3000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxGops);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDurationMs);

        _entries = new PooledMediaPacket[capacity];
        _maxBytes = maxBytes;
        _maxGops = maxGops;
        _maxDuration = TimeSpan.FromMilliseconds(maxDurationMs);
        foreach (var (index, requiresKeyFrame) in tracks)
        {
            _tracks.Add(index, new TrackIndex(requiresKeyFrame));
            _hasVideo |= requiresKeyFrame;
        }
    }

    public void Append(PooledMediaPacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_tracks.TryGetValue(packet.StreamIndex, out var track))
                throw new ArgumentException("Packet belongs to an undeclared track.", nameof(packet));

            // Reserve a publication position even for an oversized packet: existing
            // readers must observe the gap rather than silently continue decoding.
            while (_head < _tail && (_tail - _head == _entries.Length ||
                   packet.AllocatedSize > _maxBytes - _bytes))
            {
                EvictOne();
            }

            var position = _tail++;
            if (packet.AllocatedSize > _maxBytes)
            {
                _head = _tail;
                NotifyReaders();
                return;
            }

            packet.AddReference();
            _entries[position % _entries.Length] = packet;
            _bytes += packet.AllocatedSize;
            if (!track.RequiresKeyFrame || packet.IsKeyPacket)
                track.LatestStart = position;

            if (track.RequiresKeyFrame && packet.IsKeyPacket)
            {
                track.RetainedStarts.Enqueue(position);
                _latestVideoStart = position;
                while (track.RetainedStarts.Count > _maxGops)
                {
                    track.RetainedStarts.Dequeue();
                }

                TrimHistory();
            }

            if (!_hasVideo)
            {
                var decodeTime = packet.DecodeTimestamp ?? packet.Timestamp;
                // A backwards jump starts a new retention epoch. Publication order
                // and timestamps remain untouched; no seamless timeline repair occurs.
                _latestDecodeTime = decodeTime;

                var cutoff = _latestDecodeTime - _maxDuration;
                _audioStart = Math.Max(_audioStart, _head);
                while (_audioStart < _tail)
                {
                    var oldest = _entries[_audioStart % _entries.Length]!;
                    if ((oldest.DecodeTimestamp ?? oldest.Timestamp) >= cutoff)
                        break;

                    _audioStart++;
                }

                TrimHistory();
            }

            NotifyReaders();
        }
    }

    /// <summary>
    /// Wait after an Empty read. Position checking and waiter registration are atomic
    /// with publication. A cursor must have only one consumer.
    /// </summary>
    public ValueTask WaitForDataAsync(Cursor cursor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        if (cursor.Owner != this)
            throw new ArgumentException("Cursor belongs to another journal.", nameof(cursor));

        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (_disposed || cursor.Disposed || cursor.Position < _tail)
                return ValueTask.CompletedTask;

            // One shared notification per idle publication epoch, not per reader or
            // packet. Cancellation affects only the caller, never the shared signal.
            _changed ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var task = _changed.Task;
            return new ValueTask(cancellationToken.CanBeCanceled
                ? task.WaitAsync(cancellationToken)
                : task);
        }
    }

    private void NotifyReaders()
    {
        var changed = _changed;
        _changed = null;
        changed?.TrySetResult();
    }

    private void TrimHistory()
    {
        var boundary = _hasVideo ? _tail : Math.Max(_head, _audioStart);
        foreach (var track in _tracks.Values)
        {
            if (!track.RequiresKeyFrame)
                continue;

            // A video track without an entry point must not pin unrelated history.
            if (track.RetainedStarts.TryPeek(out var start))
                boundary = Math.Min(boundary, start);
        }

        foreach (var reader in _readers)
        {
            if (reader.Position >= _head)
                boundary = Math.Min(boundary, reader.Position);
        }

        while (_head < boundary)
        {
            EvictOne();
        }
    }

    public Cursor Attach(IEnumerable<int> trackIndices,
        MediaSubscriberStartupMode startupMode = MediaSubscriberStartupMode.LatestKeyFrame)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var starts = new Dictionary<int, long>();
            var nonKeyTracks = new List<int>();
            var videoStart = _tail;
            var hasVideo = false;
            foreach (var index in trackIndices)
            {
                if (!_tracks.TryGetValue(index, out var track))
                    throw new ArgumentException("Unknown track.", nameof(trackIndices));

                if (track.RequiresKeyFrame)
                {
                    var start = startupMode == MediaSubscriberStartupMode.Snapshot
                        ? GetSnapshotStart(track)
                        : (track.LatestStart >= _head ? track.LatestStart : _tail);
                    starts[index] = start;
                    hasVideo = true;
                    videoStart = Math.Min(videoStart, start);
                }
                else
                {
                    nonKeyTracks.Add(index);
                }
            }

            if (starts.Count == 0 && nonKeyTracks.Count == 0)
                throw new ArgumentException("Select at least one track.", nameof(trackIndices));

            var position = hasVideo ? videoStart : _tail;
            if (nonKeyTracks.Count != 0)
            {
                long start;
                if (hasVideo)
                {
                    start = videoStart;
                }
                else if (_hasVideo)
                {
                    start = startupMode == MediaSubscriberStartupMode.Snapshot
                        ? GetSnapshotBoundary()
                        : (_latestVideoStart >= _head ? _latestVideoStart : _tail);
                }
                else
                {
                    start = Math.Max(_head, _audioStart);
                }

                foreach (var index in nonKeyTracks)
                    starts[index] = start;
                if (!hasVideo)
                    position = start;
            }

            // Use a common publication boundary, not independent timestamp rebasing.
            // If no selected video has an entry point, start at live and gate video
            // until its next keyframe; old audio alone is not a useful A/V replay.
            var cursor = new Cursor(this, starts, position);
            foreach (var index in starts.Keys)
            {
                if (_tracks[index].RequiresKeyFrame && starts[index] == _tail)
                    cursor.WaitingForKeyFrame.Add(index);
            }

            _readers.Add(cursor);
            return cursor;
        }
    }

    private long GetSnapshotBoundary()
    {
        var boundary = _tail;
        foreach (var track in _tracks.Values)
        {
            if (track.RequiresKeyFrame && track.RetainedStarts.Count > 0)
                boundary = Math.Min(boundary, GetSnapshotStart(track));
        }

        return boundary;
    }

    private long GetSnapshotStart(TrackIndex track)
    {
        if (track.RetainedStarts.Count == 0)
            return track.LatestStart >= _head ? track.LatestStart : _tail;

        var starts = track.RetainedStarts.ToArray();
        var index = Math.Max(0, starts.Length - MinimumSnapshotKeyFrameStarts);
        return Math.Max(starts[index], _head);
    }

    private void Detach(Cursor cursor)
    {
        lock (_sync)
        {
            if (cursor.Disposed)
                return;

            cursor.Disposed = true;
            _readers.Remove(cursor);
            if (!_disposed)
                TrimHistory();

            NotifyReaders();
        }
    }

    public MediaPacketReadResult TryRead(Cursor cursor, out PooledMediaPacket? packet)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        if (cursor.Owner != this)
            throw new ArgumentException("Cursor belongs to another journal.", nameof(cursor));
        lock (_sync)
        {
            packet = null;
            if (_disposed || cursor.Disposed)
                return MediaPacketReadResult.Closed;

            if (cursor.Position < _head)
                return MediaPacketReadResult.Overrun;

            while (cursor.Position < _tail)
            {
                var position = cursor.Position++;
                var candidate = _entries[position % _entries.Length]!;
                if (!cursor.Starts.TryGetValue(candidate.StreamIndex, out var start) || position < start)
                    continue;

                if (cursor.WaitingForKeyFrame.Contains(candidate.StreamIndex))
                {
                    if (!candidate.IsKeyPacket)
                        continue;

                    cursor.WaitingForKeyFrame.Remove(candidate.StreamIndex);
                }

                candidate.AddReference();
                packet = candidate;
                TrimHistory();

                return MediaPacketReadResult.Packet;
            }

            TrimHistory();

            return MediaPacketReadResult.Empty;
        }
    }

    private void EvictOne()
    {
        var slot = _head++ % _entries.Length;
        var packet = _entries[slot]!;
        _entries[slot] = null;
        _bytes -= packet.AllocatedSize;
        var track = _tracks[packet.StreamIndex];
        while (track.RetainedStarts.TryPeek(out var start) && start < _head)
        {
            track.RetainedStarts.Dequeue();
        }

        packet.ReleaseReference();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            NotifyReaders();
            _readers.Clear();
            while (_head < _tail)
            {
                EvictOne();
            }
        }
    }
}
