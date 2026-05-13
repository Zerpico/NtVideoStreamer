using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Media;

namespace NtStreamer.Core
{
    /// <summary>
    /// Основной класс ядра трансляций.
    /// Управляет всеми источниками, потоками и клиентами.
    /// Реализует IHostedService для интеграции с ASP.NET Core DI.
    /// </summary>
    public sealed class StreamingCore : IHostedService, IDisposable
    {
        private readonly ILogger<StreamingCore> _logger;
        private readonly ConcurrentDictionary<string, MediaStreamManager> _streamManagers = new();
        private readonly ConcurrentDictionary<string, IStreamSource> _sources = new();
        private readonly object _lock = new();
        private volatile bool _isRunning;
        private CancellationTokenSource _cancellationTokenSource;

        /// <summary>
        /// Все активные менеджеры потоков
        /// </summary>
        public IReadOnlyDictionary<string, MediaStreamManager> StreamManagers => _streamManagers;

        /// <summary>
        /// Все зарегистрированные источники
        /// </summary>
        public IReadOnlyDictionary<string, IStreamSource> Sources => _sources;

        /// <summary>
        /// Количество активных трансляций
        /// </summary>
        public int ActiveStreamsCount => _streamManagers.Count(sm => sm.Value.IsRunning);

        /// <summary>
        /// Количество подключенных клиентов
        /// </summary>
        public int ConnectedClientsCount => _streamManagers.Sum(sm => 0); // TODO: реализовать подсчет

        /// <summary>
        /// Событие регистрации нового источника
        /// </summary>
        public event Action<string, IStreamSource> OnSourceRegistered;

        /// <summary>
        /// Событие удаления источника
        /// </summary>
        public event Action<string> OnSourceRemoved;

        /// <summary>
        /// Событие запуска трансляции
        /// </summary>
        public event Action<string, MediaStreamManager> OnStreamStarted;

        /// <summary>
        /// Событие остановки трансляции
        /// </summary>
        public event Action<string> OnStreamStopped;

        /// <summary>
        /// Создает экземпляр ядра трансляций
        /// </summary>
        public StreamingCore(ILogger<StreamingCore> logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// Запуск сервиса
        /// </summary>
        public Task StartAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("Starting StreamingCore service...");
            _isRunning = true;
            _cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            _logger.LogInformation("StreamingCore service started");
            return Task.CompletedTask;
        }

        /// <summary>
        /// Остановка сервиса
        /// </summary>
        public Task StopAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("Stopping StreamingCore service...");
            _isRunning = false;
            _cancellationTokenSource?.Cancel();

            // Останавливаем все источники
            foreach (var source in _sources.Values)
            {
                try
                {
                    source.Stop();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error stopping source {SourceId}", source.SourceId);
                }
            }

            // Очищаем все менеджеры
            foreach (var manager in _streamManagers.Values)
            {
                try
                {
                    manager.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error disposing stream manager for {SourceId}", manager.SourceId);
                }
            }

            _streamManagers.Clear();
            _sources.Clear();

            _logger.LogInformation("StreamingCore service stopped");
            return Task.CompletedTask;
        }

        /// <summary>
        /// Регистрирует новый источник
        /// </summary>
        /// <param name="source">Источник потока</param>
        /// <returns>Менеджер потоков для данного источника</returns>
        public MediaStreamManager RegisterSource(IStreamSource source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            if (_sources.ContainsKey(source.SourceId))
                throw new InvalidOperationException($"Source with ID '{source.SourceId}' is already registered");

            // Создаем менеджер потоков
            var streamManager = new MediaStreamManager(source.SourceId);

            if (!_streamManagers.TryAdd(source.SourceId, streamManager))
            {
                streamManager.Dispose();
                throw new InvalidOperationException($"Failed to register source '{source.SourceId}'");
            }

            if (!_sources.TryAdd(source.SourceId, source))
            {
                _streamManagers.TryRemove(source.SourceId, out _);
                streamManager.Dispose();
                throw new InvalidOperationException($"Failed to register source '{source.SourceId}'");
            }

            // Подписываемся на пакеты от источника
            source.OnPacketAvailable += (streamIndex, packet) =>
            {
                streamManager.EnqueuePacket(streamIndex, packet);
            };

            _logger.LogInformation("Source '{SourceId}' registered", source.SourceId);
            OnSourceRegistered?.Invoke(source.SourceId, source);

            return streamManager;
        }

        /// <summary>
        /// Удаляет источник
        /// </summary>
        /// <param name="sourceId">Идентификатор источника</param>
        public void UnregisterSource(string sourceId)
        {
            if (string.IsNullOrEmpty(sourceId))
                throw new ArgumentException("Source ID cannot be null or empty", nameof(sourceId));

            if (!_sources.TryRemove(sourceId, out var source))
                return;

            try
            {
                source.Stop();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error stopping source {SourceId}", sourceId);
            }

            if (_streamManagers.TryRemove(sourceId, out var manager))
            {
                try
                {
                    manager.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error disposing stream manager for {SourceId}", sourceId);
                }
            }

            _logger.LogInformation("Source '{SourceId}' unregistered", sourceId);
            OnSourceRemoved?.Invoke(sourceId);
        }

        /// <summary>
        /// Запускает трансляцию от источника
        /// </summary>
        /// <param name="sourceId">Идентификатор источника</param>
        public async Task StartStream(string sourceId)
        {
            if (!_sources.TryGetValue(sourceId, out var source))
                throw new InvalidOperationException($"Source '{sourceId}' not found");

            if (source.IsRunning)
                return;

            _logger.LogInformation("Starting stream for source '{SourceId}'", sourceId);

            await source.Start();

            if (_streamManagers.TryGetValue(sourceId, out var manager))
            {
                OnStreamStarted?.Invoke(sourceId, manager);
            }

            _logger.LogInformation("Stream started for source '{SourceId}'", sourceId);
        }

        /// <summary>
        /// Останавливает трансляцию
        /// </summary>
        /// <param name="sourceId">Идентификатор источника</param>
        public void StopStream(string sourceId)
        {
            if (!_sources.TryGetValue(sourceId, out var source))
                return;

            if (!source.IsRunning)
                return;

            _logger.LogInformation("Stopping stream for source '{SourceId}'", sourceId);

            source.Stop();

            OnStreamStopped?.Invoke(sourceId);

            _logger.LogInformation("Stream stopped for source '{SourceId}'", sourceId);
        }

        /// <summary>
        /// Получает менеджер потоков для источника
        /// </summary>
        /// <param name="sourceId">Идентификатор источника</param>
        /// <returns>Менеджер потоков или null</returns>
        public MediaStreamManager GetStreamManager(string sourceId)
        {
            _streamManagers.TryGetValue(sourceId, out var manager);
            return manager;
        }

        /// <summary>
        /// Получает источник по идентификатору
        /// </summary>
        /// <param name="sourceId">Идентификатор источника</param>
        /// <returns>Источник или null</returns>
        public IStreamSource GetSource(string sourceId)
        {
            _sources.TryGetValue(sourceId, out var source);
            return source;
        }

        /// <summary>
        /// Получает список всех активных трансляций
        /// </summary>
        public IEnumerable<StreamInfo> GetActiveStreams()
        {
            foreach (var kvp in _streamManagers)
            {
                var source = _sources.GetValueOrDefault(kvp.Key);
                yield return new StreamInfo
                {
                    SourceId = kvp.Key,
                    IsRunning = source?.IsRunning ?? false,
                    TrackCount = kvp.Value.Tracks.Count,
                    Tracks = kvp.Value.GetTrackInfos().ToList()
                };
            }
        }

        public void Dispose()
        {
            _cancellationTokenSource?.Dispose();

            foreach (var source in _sources.Values)
            {
                source?.Dispose();
            }

            foreach (var manager in _streamManagers.Values)
            {
                manager?.Dispose();
            }
        }
    }

    /// <summary>
    /// Информация о трансляции
    /// </summary>
    public sealed class StreamInfo
    {
        public string SourceId { get; set; }
        public bool IsRunning { get; set; }
        public int TrackCount { get; set; }
        public List<TrackInfo> Tracks { get; set; } = new();
    }

    /// <summary>
    /// Интерфейс источника потока
    /// </summary>
    public interface IStreamSource : IDisposable
    {
        /// <summary>
        /// Уникальный идентификатор источника
        /// </summary>
        string SourceId { get; }

        /// <summary>
        /// Показывает, работает ли источник
        /// </summary>
        bool IsRunning { get; }

        /// <summary>
        /// Событие доступности нового пакета
        /// </summary>
        event Action<int, PooledMediaPacket> OnPacketAvailable;

        /// <summary>
        /// Запуск источника
        /// </summary>
        Task Start();

        /// <summary>
        /// Остановка источника
        /// </summary>
        void Stop();
    }
}