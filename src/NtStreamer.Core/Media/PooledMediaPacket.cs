using System;
using System.Buffers;
using System.Threading;

namespace NtStreamer.Core.Media
{
    /// <summary>
    /// Высокопроизводительный медиа пакет с использованием MemoryPool.
    /// Использует подсчет ссылок для безопасного мультикастинга.
    /// </summary>
    public sealed class PooledMediaPacket : IDisposable
    {
        private IMemoryOwner<byte> _memoryOwner;
        private int _actualDataLength;
        private int _referenceCount;
        private readonly object _lock = new();
        private bool _isDisposed;

        // ── Диагностика утечек ───────────────────────────────────────────────
        // Число «живых» пакетов: +1 в конструкторе, -1 когда память реально
        // вернулась в пул (DisposeInternal). Если значение растёт без предела —
        // где-то теряется ReleaseReference (настоящая утечка). Если выходит на
        // плато — это нормальное удержание буферов пулом, не утечка.
        private static long _aliveCount;

        /// <summary>Текущее число не освобождённых <see cref="PooledMediaPacket"/> (для диагностики утечек).</summary>
        public static long AliveCount => Interlocked.Read(ref _aliveCount);

        /// <summary>
        /// Тип кодека
        /// </summary>
        public CodecType CodecType { get; set; }

        /// <summary>
        /// Является ли ключевым кадром (для видео)
        /// </summary>
        public bool IsKeyPacket { get; set; }

        /// <summary>
        /// Индекс потока
        /// </summary>
        public int StreamIndex { get; set; }

        /// <summary>
        /// Монотонный порядковый номер пакета в рамках канала. Присваивается
        /// <see cref="MediaChannel.Publish"/> один раз, ДО раздачи в кеш/подписчикам.
        ///
        /// Используется для дедупликации на стыке "GOP-snapshot ↔ live":
        /// новый подписчик получает snapshot из кеша, и параллельно ему уже могут
        /// прийти live-пакеты. Пакеты с номером ≤ максимального номера в snapshot —
        /// дубликаты (они уже есть в snapshot) и отбрасываются на стороне подписчика.
        /// 0 — пакет ещё не публиковался (например лежит только у продьюсера).
        /// </summary>
        public long SequenceNumber { get; set; }

        /// <summary>
        /// Презентационная метка пакета (PTS), приведённая к универсальной единице — <see cref="TimeSpan"/>.
        /// Это абсолютное время от старта потока продьюсера (а не от старта подписчика),
        /// нормализацию делает RTP-State / WebRTC-State при упаковке.
        /// </summary>
        public TimeSpan Timestamp { get; set; }

        /// <summary>
        /// Тип медиа (видео/аудио). Определяется по диапазону CodecType:
        /// 0 — None, 1..999 — Video, 1000..1999 — Audio, 2000+ — Subtitle.
        /// </summary>
        public MediaType MediaType => CodecType switch
        {
            CodecType.NONE => MediaType.None,
            >= (CodecType)2000 => MediaType.Subtitle,
            >= (CodecType)1000 => MediaType.Audio,
            _ => MediaType.Video
        };

        /// <summary>
        /// Получает Memory<byte> для данных
        /// </summary>
        public Memory<byte> Memory => _memoryOwner.Memory;

        /// <summary>
        /// Получает Span<byte> для данных (только для чтения)
        /// </summary>
        public ReadOnlySpan<byte> Data => _memoryOwner.Memory.Span.Slice(0, _actualDataLength);

        /// <summary>
        /// Фактическая длина полезных данных
        /// </summary>
        public int DataLength => _actualDataLength;

        /// <summary>
        /// Выделенный размер памяти (может быть больше DataLength)
        /// </summary>
        public int AllocatedSize => _memoryOwner.Memory.Length;

        /// <summary>
        /// Показывает, был ли пакетDisposed
        /// </summary>
        public bool IsDisposed => _isDisposed;

        /// <summary>
        /// Приватный конструктор
        /// </summary>
        private PooledMediaPacket(IMemoryOwner<byte> memoryOwner, int dataLength)
        {
            _memoryOwner = memoryOwner;
            _actualDataLength = dataLength;
            _referenceCount = 1;
            Interlocked.Increment(ref _aliveCount);
        }

        /// <summary>
        /// Создает новый пакет из ReadOnlySpan с использованием MemoryPool
        /// </summary>
        /// <param name="data">Данные для копирования</param>
        /// <param name="codecType">Тип кодека</param>
        /// <param name="streamIndex">Индекс потока</param>
        /// <param name="timestamp">Временная метка</param>
        /// <param name="isKeyPacket">Является ли ключевым кадром</param>
        public static PooledMediaPacket Create(
            ReadOnlySpan<byte> data,
            CodecType codecType,
            int streamIndex,
            TimeSpan timestamp,
            bool isKeyPacket = false)
        {
            // Rent память из пула (может выделить больше чем запрошено)
            var memoryOwner = MemoryPool<byte>.Shared.Rent(data.Length);

            // Копируем данные
            data.CopyTo(memoryOwner.Memory.Span);

            return new PooledMediaPacket(memoryOwner, data.Length)
            {
                CodecType = codecType,
                StreamIndex = streamIndex,
                Timestamp = timestamp,
                IsKeyPacket = isKeyPacket
            };
        }

        /// <summary>
        /// Legacy-перегрузка: PTS в «тиках» <see cref="TimeSpan"/> (100 нс).
        /// Используется только источниками, которые ещё не перешли на TimeSpan-API.
        /// </summary>
        public static PooledMediaPacket Create(
            ReadOnlySpan<byte> data,
            CodecType codecType,
            int streamIndex,
            long timestampTicks,
            bool isKeyPacket = false)
            => Create(data, codecType, streamIndex, TimeSpan.FromTicks(timestampTicks), isKeyPacket);

        /// <summary>
        /// Создает пустой пакет с заданной емкостью
        /// </summary>
        /// <param name="capacity">Минимальная емкость</param>
        /// <param name="codecType">Тип кодека</param>
        /// <param name="streamIndex">Индекс потока</param>
        public static PooledMediaPacket CreateEmpty(int capacity, CodecType codecType, int streamIndex)
        {
            var memoryOwner = MemoryPool<byte>.Shared.Rent(capacity);
            return new PooledMediaPacket(memoryOwner, 0)
            {
                CodecType = codecType,
                StreamIndex = streamIndex
            };
        }

        /// <summary>
        /// Увеличивает счетчик ссылок для мультикастинга
        /// </summary>
        public void AddReference()
        {
            lock (_lock)
            {
                if (_isDisposed)
                    throw new ObjectDisposedException(nameof(PooledMediaPacket));

                Interlocked.Increment(ref _referenceCount);
            }
        }

        /// <summary>
        /// Уменьшает счетчик ссылок. Когда достигнет 0, память вернется в пул.
        /// </summary>
        public void ReleaseReference()
        {
            int newCount = Interlocked.Decrement(ref _referenceCount);
            if (newCount <= 0)
            {
                DisposeInternal();
            }
        }

        /// <summary>
        /// Копирует данные из Span в этот пакет
        /// </summary>
        /// <param name="data">Данные для копирования</param>
        /// <returns>Фактическая скопированная длина</returns>
        public int CopyFrom(ReadOnlySpan<byte> data)
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(PooledMediaPacket));

            int bytesToCopy = Math.Min(data.Length, _memoryOwner.Memory.Length);
            data.Slice(0, bytesToCopy).CopyTo(_memoryOwner.Memory.Span);
            _actualDataLength = bytesToCopy;
            return bytesToCopy;
        }

        /// <summary>
        /// Получает WritableSpan для записи данных
        /// </summary>
        public Span<byte> GetWritableSpan()
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(PooledMediaPacket));

            return _memoryOwner.Memory.Span;
        }

        /// <summary>
        /// Устанавливает фактическую длину данных после записи
        /// </summary>
        public void SetDataLength(int length)
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(PooledMediaPacket));

            _actualDataLength = Math.Min(length, _memoryOwner.Memory.Length);
        }

        private void DisposeInternal()
        {
            if (_isDisposed)
                return;

            _memoryOwner?.Dispose();
            _memoryOwner = null;
            _actualDataLength = 0;
            _isDisposed = true;
            Interlocked.Decrement(ref _aliveCount);
        }

        /// <summary>
        /// IDisposable.Dispose - вызывает ReleaseReference
        /// </summary>
        public void Dispose()
        {
            ReleaseReference();
        }

        /// <summary>
        /// Принудительно освобождает ресурсы (игнорируя счетчик ссылок)
        /// </summary>
        public void ForceDispose()
        {
            DisposeInternal();
        }
    }
}