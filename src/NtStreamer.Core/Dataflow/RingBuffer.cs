using System;
using System.Runtime.CompilerServices;
using System.Threading;
using NtStreamer.Core.Media;

namespace NtStreamer.Core.Dataflow
{
    /// <summary>
    /// Высокопроизводительный кольцевой буфер для медиа пакетов.
    /// Потокобезопасная реализация с блокировками на запись/чтение.
    /// Оптимизирован для обработки большого количества подключений (>100,000).
    /// </summary>
    public sealed class RingBuffer : IDisposable
    {
        private PooledMediaPacket[] _buffer;
        private readonly int _capacity;
        private volatile int _head;  // Позиция записи
        private volatile int _tail;  // Позиция чтения
        private volatile int _count;
        private readonly object _writeLock = new();
        private readonly object _readLock = new();
        private volatile bool _isDisposed;
        private volatile bool _isCompleted;

        /// <summary>
        /// Максимальная емкость буфера
        /// </summary>
        public int Capacity => _capacity;

        /// <summary>
        /// Текущее количество элементов в буфере
        /// </summary>
        public int Count => _count;

        /// <summary>
        /// Показывает, пуст ли буфер
        /// </summary>
        public bool IsEmpty => _count == 0;

        /// <summary>
        /// Показывает, заполнен ли буфер
        /// </summary>
        public bool IsFull => _count >= _capacity;

        /// <summary>
        /// Установить флаг завершения работы
        /// </summary>
        public bool IsCompleted
        {
            get => _isCompleted;
            set => _isCompleted = value;
        }

        /// <summary>
        /// Создает новый кольцевой буфер
        /// </summary>
        /// <param name="capacity">Емкость буфера (должна быть степенью 2 для оптимальной производительности)</param>
        public RingBuffer(int capacity)
        {
            // Оптимизация: делаем capacity степенью 2 для быстрого вычисления индекса
            _capacity = NextPowerOf2(capacity);
            _buffer = new PooledMediaPacket[_capacity];
            _head = 0;
            _tail = 0;
            _count = 0;
        }

        /// <summary>
        /// Добавляет пакет в буфер. Если буфер заполнен, перезаписывает oldest данные.
        /// </summary>
        /// <param name="packet">Пакет для добавления</param>
        /// <returns>True если пакет добавлен успешно, false если буфер завершен</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Enqueue(PooledMediaPacket packet)
        {
            if (_isDisposed || _isCompleted)
                return false;

            lock (_writeLock)
            {
                if (_isDisposed || _isCompleted)
                    return false;

                // Освобождаем старый пакет если он существует
                var oldPacket = _buffer[_head & (_capacity - 1)];
                oldPacket?.Dispose();

                _buffer[_head & (_capacity - 1)] = packet;
                _head = (_head + 1) & (2 * _capacity - 1);

                if (_count >= _capacity)
                {
                    // Буфер заполнен, сдвигаем tail
                    _tail = (_tail + 1) & (2 * _capacity - 1);
                }
                else
                {
                    Interlocked.Increment(ref _count);
                }

                return true;
            }
        }

        /// <summary>
        /// Извлекает пакет из буфера
        /// </summary>
        /// <param name="packet">Извлеченный пакет</param>
        /// <returns>True если пакет извлечен, false если буфер пуст</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryDequeue(out PooledMediaPacket packet)
        {
            if (_isDisposed)
            {
                packet = null;
                return false;
            }

            lock (_readLock)
            {
                if (_count == 0)
                {
                    packet = null;
                    return false;
                }

                packet = _buffer[_tail & (_capacity - 1)];
                _buffer[_tail & (_capacity - 1)] = null; // Освобождаем ссылку для GC
                _tail = (_tail + 1) & (2 * _capacity - 1);
                Interlocked.Decrement(ref _count);

                return packet != null;
            }
        }

        /// <summary>
        /// Просматривает пакет без извлечения
        /// </summary>
        /// <param name="index">Индекс пакета относительно tail</param>
        /// <param name="packet">Найденный пакет</param>
        /// <returns>True если пакет найден</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryPeek(int index, out PooledMediaPacket packet)
        {
            if (_isDisposed || index < 0 || index >= _count)
            {
                packet = null;
                return false;
            }

            var actualIndex = (_tail + index) & (2 * _capacity - 1);
            packet = _buffer[actualIndex & (_capacity - 1)];
            return packet != null;
        }

        /// <summary>
        /// Очищает буфер
        /// </summary>
        public void Clear()
        {
            lock (_writeLock)
            {
                lock (_readLock)
                {
                    for (int i = 0; i < _capacity; i++)
                    {
                        _buffer[i]?.Dispose();
                        _buffer[i] = null;
                    }
                    _head = 0;
                    _tail = 0;
                    _count = 0;
                }
            }
        }

        /// <summary>
        /// Проверяет наличие достаточного количества данных
        /// </summary>
        /// <param name="requiredCount">Требуемое количество пакетов</param>
        /// <returns>True если данных достаточно</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool HasEnoughData(int requiredCount)
        {
            return _count >= requiredCount;
        }

        /// <summary>
        /// Находит ближайшую степень 2
        /// </summary>
        private static int NextPowerOf2(int value)
        {
            if (value <= 0) return 1;
            if ((value & (value - 1)) == 0) return value; // Уже степень 2

            int power = 1;
            while (power < value)
                power <<= 1;
            return power;
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            _isCompleted = true;
            Clear();
        }
    }
}