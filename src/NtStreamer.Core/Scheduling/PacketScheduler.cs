using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NtStreamer.Core.Media;
using NtStreamer.Core.Dataflow;

namespace NtStreamer.Core.Scheduling
{
    /// <summary>
    /// Планировщик пакетов для управления отправкой данных клиентам.
    /// Обеспечивает синхронизацию по времени и контроль скорости передачи.
    /// </summary>
    public sealed class PacketScheduler : IDisposable
    {
        private readonly ConcurrentDictionary<string, ClientStreamState> _clientStates = new();
        private readonly object _lock = new();
        private volatile bool _isRunning;
        private readonly CancellationTokenSource _cts;
        private readonly Task _schedulerTask;
        private long _baseTimestamp;

        /// <summary>
        /// Базовое время для синхронизации
        /// </summary>
        public long BaseTimestamp => _baseTimestamp;

        /// <summary>
        /// Создает планировщик пакетов
        /// </summary>
        /// <param name="bufferSize">Размер буфера для предсказания (по умолчанию 100ms)</param>
        public PacketScheduler(int bufferSize = 100)
        {
            _cts = new CancellationTokenSource();
            BufferMs = bufferSize;
            _schedulerTask = Task.Run(() => SchedulerLoop(_cts.Token), _cts.Token);
        }

        /// <summary>
        /// Размер буфера в миллисекундах
        /// </summary>
        public int BufferMs { get; set; }

        /// <summary>
        /// Текущее время планировщика (в миллисекундах)
        /// </summary>
        public long CurrentTimeMs => _baseTimestamp + (long)(DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds;

        /// <summary>
        /// Добавляет клиента для планирования
        /// </summary>
        /// <param name="clientId">Идентификатор клиента</param>
        /// <param name="trackIds">Запрошенные треки</param>
        public void AddClient(string clientId, IEnumerable<int> trackIds)
        {
            var state = new ClientStreamState(clientId, trackIds, BufferMs);
            _clientStates.TryAdd(clientId, state);
        }

        /// <summary>
        /// Удаляет клиента
        /// </summary>
        /// <param name="clientId">Идентификатор клиента</param>
        public void RemoveClient(string clientId)
        {
            if (_clientStates.TryRemove(clientId, out var state))
            {
                state.Dispose();
            }
        }

        /// <summary>
        /// Подает пакет для планирования
        /// </summary>
        /// <param name="packet">Пакет</param>
        public void EnqueuePacket(PooledMediaPacket packet)
        {
            if (_clientStates.IsEmpty)
                return;

            // Обновляем глобальное время на основе PTS
            UpdateBaseTimestamp(packet.Timestamp);

            // Добавляем пакет в буферы всех клиентов
            foreach (var kvp in _clientStates)
            {
                var state = kvp.Value;
                if (state.SubscribedTracks.Contains(packet.StreamIndex))
                {
                    state.Buffer.Enqueue(packet);
                }
            }
        }

        /// <summary>
        /// Получает пакет для клиента с учетом времени
        /// </summary>
        /// <param name="clientId">Идентификатор клиента</param>
        /// <param name="streamIndex">Индекс потока</param>
        /// <param name="packet">Полученный пакет</param>
        /// <returns>True если пакет получен</returns>
        public bool TryGetPacket(string clientId, int streamIndex, out PooledMediaPacket packet)
        {
            if (_clientStates.TryGetValue(clientId, out var state))
            {
                return state.Buffer.TryDequeue(out packet);
            }

            packet = null;
            return false;
        }

        /// <summary>
        /// Получает следующий пакет для клиента с учетом времени
        /// </summary>
        /// <param name="clientId">Идентификатор клиента</param>
        /// <param name="currentTimeMs">Текущее время клиента</param>
        /// <param name="streamIndex">Индекс потока</param>
        /// <param name="packet">Полученный пакет</param>
        /// <returns>True если пакет получен</returns>
        public bool TryGetPacketWithTiming(string clientId, long currentTimeMs, int streamIndex, out PooledMediaPacket packet)
        {
            if (_clientStates.TryGetValue(clientId, out var state))
            {
                // Пытаемся получить следующий пакет
                while (state.Buffer.TryPeek(0, out var nextPacket))
                {
                    // Проверяем PTS пакета относительно времени клиента
                    if (nextPacket.Timestamp <= currentTimeMs + BufferMs)
                    {
                        if (state.Buffer.TryDequeue(out packet))
                        {
                            return true;
                        }
                    }
                    
                    // Если пакет еще не время, выходим
                    break;
                }
            }

            packet = null;
            return false;
        }

        /// <summary>
        /// Обновляет базовое время на основе PTS
        /// </summary>
        /// <param name="pts">PTS нового пакета</param>
        private void UpdateBaseTimestamp(long pts)
        {
            if (Interlocked.CompareExchange(ref _baseTimestamp, pts, 0) == 0)
            {
                // Первый пакет - устанавливаем базовое время
                _baseTimestamp = pts;
            }
        }

        /// <summary>
        /// Главной цикл планировщика
        /// </summary>
        private async Task SchedulerLoop(CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    // Обновляем состояние всех клиентов
                    foreach (var kvp in _clientStates)
                    {
                        var state = kvp.Value;
                        state.Update();
                    }

                    // Спим короткое время для проверки новых пакетов
                    await Task.Delay(1, ct);
                }
            }
            catch (OperationCanceledException)
            {
                // Ожидаемая ошибка отмены
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _schedulerTask.Wait();

            foreach (var kvp in _clientStates)
            {
                kvp.Value.Dispose();
            }

            _clientStates.Clear();
        }
    }

    /// <summary>
    /// Состояние потока клиента
    /// </summary>
    public sealed class ClientStreamState : IDisposable
    {
        private readonly string _clientId;
        private RingBuffer _buffer;

        /// <summary>
        /// Буфер пакетов для клиента
        /// </summary>
        public RingBuffer Buffer => _buffer;

        /// <summary>
        /// Запрошенные треки
        /// </summary>
        public HashSet<int> SubscribedTracks { get; }

        /// <summary>
        /// Текущее время клиента
        /// </summary>
        public long CurrentTimeMs { get; private set; }

        /// <summary>
        /// Создает состояние потока клиента
        /// </summary>
        /// <param name="clientId">Идентификатор клиента</param>
        /// <param name="trackIds">Запрошенные треки</param>
        /// <param name="bufferSize">Размер буфера в миллисекундах</param>
        public ClientStreamState(string clientId, IEnumerable<int> trackIds, int bufferSize)
        {
            _clientId = clientId;
            SubscribedTracks = new HashSet<int>(trackIds);
            // Буфер на 2x больше указанного для компенсации задержек
            _buffer = new RingBuffer(bufferSize * 2);
            CurrentTimeMs = 0;
        }

        /// <summary>
        /// Обновляет состояние клиента (вызывается планировщиком)
        /// </summary>
        public void Update()
        {
            // Продвигаем время клиента на основе последнего пакета
            if (_buffer.TryPeek(0, out var packet))
            {
                CurrentTimeMs = packet.Timestamp;
            }
        }

        /// <summary>
        /// Добавляет трек в подписку
        /// </summary>
        public void AddTrack(int trackIndex)
        {
            lock (SubscribedTracks)
            {
                SubscribedTracks.Add(trackIndex);
            }
        }

        /// <summary>
        /// Получает следующий пакет без удаления из буфера
        /// </summary>
        public bool TryPeek(out PooledMediaPacket packet)
        {
            return _buffer.TryPeek(0, out packet);
        }

        public void Dispose()
        {
            _buffer?.Dispose();
            SubscribedTracks.Clear();
        }
    }
}