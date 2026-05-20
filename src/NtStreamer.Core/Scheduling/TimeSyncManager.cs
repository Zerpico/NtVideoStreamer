using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace NtStreamer.Core.Scheduling
{
    /// <summary>
    /// Менеджер времени для синхронизации аудио и видео потоков.
    /// Основан на PTS (Presentation Time Stamp) из пакетов.
    /// </summary>
    public sealed class TimeSyncManager : IDisposable
    {
        private readonly object _lock = new();
        private long _baseTimestamp;
        private bool _isBaseSet;
        private long _lastVideoPts;
        private long _lastAudioPts;

        /// <summary>
        /// Создает менеджер синхронизации времени
        /// </summary>
        public TimeSyncManager()
        {
            _baseTimestamp = 0;
            _isBaseSet = false;
            _lastVideoPts = 0;
            _lastAudioPts = 0;
        }

        /// <summary>
        /// Устанавливает базовое время на основе первого пакета
        /// </summary>
        /// <param name="pts">PTS первого пакета</param>
        public void SetBaseTimestamp(long pts)
        {
            lock (_lock)
            {
                if (!_isBaseSet)
                {
                    _baseTimestamp = pts;
                    _isBaseSet = true;
                }
            }
        }

        /// <summary>
        /// Обновляет PTS для видео потока
        /// </summary>
        /// <param name="pts">PTS видео кадра</param>
        public void UpdateVideoPts(long pts)
        {
            lock (_lock)
            {
                if (!_isBaseSet)
                {
                    _baseTimestamp = pts;
                    _isBaseSet = true;
                }
                
                _lastVideoPts = pts;
            }
        }

        /// <summary>
        /// Обновляет PTS для аудио потока
        /// </summary>
        /// <param name="pts">PTS аудио фрагмента</param>
        public void UpdateAudioPts(long pts)
        {
            lock (_lock)
            {
                if (!_isBaseSet)
                {
                    _baseTimestamp = pts;
                    _isBaseSet = true;
                }
                
                _lastAudioPts = pts;
            }
        }

        /// <summary>
        /// Получает текущее время на основе последнего PTS
        /// </summary>
        public long GetCurrentTime()
        {
            lock (_lock)
            {
                // Возвращаем максимальный PTS из всех потоков
                return Math.Max(_lastVideoPts, _lastAudioPts);
            }
        }

        /// <summary>
        /// Получает синхронизированное время (относительно базы)
        /// </summary>
        public long GetSyncTime()
        {
            lock (_lock)
            {
                var maxPts = Math.Max(_lastVideoPts, _lastAudioPts);
                return maxPts - _baseTimestamp;
            }
        }

        /// <summary>
        /// Сбрасывает синхронизацию
        /// </summary>
        public void Reset()
        {
            lock (_lock)
            {
                _isBaseSet = false;
                _baseTimestamp = 0;
                _lastVideoPts = 0;
                _lastAudioPts = 0;
            }
        }

        public void Dispose()
        {
            Reset();
        }
    }
}