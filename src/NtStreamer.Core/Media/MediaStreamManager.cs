using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NtStreamer.Core.Dataflow;

namespace NtStreamer.Core.Media
{
    /// <summary>
    /// Информация о треке (потоке) медиа
    /// </summary>
    public sealed class TrackInfo
    {
        /// <summary>
        /// Уникальный идентификатор трека
        /// </summary>
        public string TrackId { get; set; } = string.Empty;

        /// <summary>
        /// Индекс потока в источнике
        /// </summary>
        public int StreamIndex { get; set; }

        /// <summary>
        /// Тип кодека
        /// </summary>
        public CodecType CodecType { get; set; }

        /// <summary>
        /// Тип медиа (видео/аудио)
        /// </summary>
        public MediaType MediaType { get; set; }

        /// <summary>
        /// Название кодека (для SDP)
        /// </summary>
        public string? CodecName { get; set; }

        /// <summary>
        /// Timebase числитель
        /// </summary>
        public int TimebaseNum { get; set; }

        /// <summary>
        /// Timebase знаменатель
        /// </summary>
        public int TimebaseDen { get; set; }

        /// <summary>
        /// Для видео: ширина
        /// </summary>
        public int Width { get; set; }

        /// <summary>
        /// Для видео: высота
        /// </summary>
        public int Height { get; set; }

        /// <summary>
        /// Для видео: FPS
        /// </summary>
        public double FrameRate { get; set; }

        /// <summary>
        /// Для аудио: частота дискретизации
        /// </summary>
        public int SampleRate { get; set; }

        /// <summary>
        /// Для аудио: количество каналов
        /// </summary>
        public int Channels { get; set; }

        /// <summary>
        /// Экстра данные кодека (SPS/PPS для H.264)
        /// </summary>
        public byte[]? ExtraData { get; set; }
    }

    /// <summary>
    /// Менеджер медиа потоков для одного источника.
    /// Управляет треками (видео, аудио, субтитры) и их буферами.
    /// Обеспечивает мультикастинг данных для нескольких клиентов.
    /// </summary>
    public sealed class MediaStreamManager : IDisposable
    {
        private readonly string _sourceId;
        private readonly ConcurrentDictionary<int, TrackInfo> _tracks = new();
        private readonly ConcurrentDictionary<int, RingBuffer> _trackBuffers = new();
        private readonly ConcurrentDictionary<string, ClientSubscription> _subscriptions = new();
        private readonly object _lock = new();
        private volatile bool _isDisposed;
        private volatile bool _isRunning;

        /// <summary>
        /// Идентификатор источника
        /// </summary>
        public string SourceId => _sourceId;

        /// <summary>
        /// Все доступные треки
        /// </summary>
        public IReadOnlyDictionary<int, TrackInfo> Tracks => _tracks;

        /// <summary>
        /// Показывает, работает ли источник
        /// </summary>
        public bool IsRunning => _isRunning;

        /// <summary>
        /// Событие получения нового пакета
        /// </summary>
        public event Action<int, PooledMediaPacket> OnPacketReceived;

        /// <summary>
        /// Создает новый менеджер потоков
        /// </summary>
        /// <param name="sourceId">Идентификатор источника</param>
        /// <param name="bufferCapacity">Емкость буфера для каждого трека</param>
        public MediaStreamManager(string sourceId, int bufferCapacity = 1024)
        {
            _sourceId = sourceId;
            BufferCapacity = bufferCapacity;
        }

        /// <summary>
        /// Емкость буфера для каждого трека
        /// </summary>
        public int BufferCapacity { get; }

        /// <summary>
        /// Добавляет информацию о треке
        /// </summary>
        /// <param name="trackInfo">Информация о треке</param>
        public void AddTrack(TrackInfo trackInfo)
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(MediaStreamManager));

            _tracks[trackInfo.StreamIndex] = trackInfo;

            // Создаем буфер для трека
            _trackBuffers.GetOrAdd(trackInfo.StreamIndex, _ => new RingBuffer(BufferCapacity));
        }

        /// <summary>
        /// Удаляет трек
        /// </summary>
        /// <param name="streamIndex">Индекс потока</param>
        public void RemoveTrack(int streamIndex)
        {
            if (_isDisposed)
                return;

            _tracks.TryRemove(streamIndex, out _);

            if (_trackBuffers.TryRemove(streamIndex, out var buffer))
            {
                buffer.Dispose();
            }
        }

        /// <summary>
        /// Получает информацию о всех треках
        /// </summary>
        public IEnumerable<TrackInfo> GetTrackInfos()
        {
            return _tracks.Values.OrderBy(t => t.StreamIndex);
        }

        /// <summary>
        /// Генерирует SDP описание для указанных треков
        /// </summary>
        /// <param name="trackIds">Список идентификаторов треков (если null - все треки)</param>
        /// <returns>SDP описание</returns>
        public string GenerateSdp(IEnumerable<string>? trackIds = null)
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(MediaStreamManager));

            var selectedTracks = trackIds != null
                ? _tracks.Values.Where(t => trackIds.Contains(t.TrackId)).ToList()
                : _tracks.Values.ToList();

            if (selectedTracks.Count == 0)
                return string.Empty;

            var sdp = new System.Text.StringBuilder();
            sdp.AppendLine("v=0");
            sdp.AppendLine("o=- 0 0 IN IP4 127.0.0.1");
            sdp.AppendLine("s=NtStreamer");
            sdp.AppendLine("c=IN IP4 0.0.0.0");
            sdp.AppendLine("t=0 0");
            sdp.AppendLine("a=control:*");

            int mediaIndex = 0;
            foreach (var track in selectedTracks)
            {
                switch (track.MediaType)
                {
                    case MediaType.Video:
                        sdp.AppendLine($"m=video 0 RTP/AVP 96");
                        sdp.AppendLine($"a=rtpmap:96 H264/90000");
                        sdp.AppendLine($"a=fmtp:96 packetization-mode=1");

                        if (track.ExtraData != null && track.ExtraData.Length > 0)
                        {
                            // Кодируем SPS/PPS в base16 для fmtp
                            string hexData = BitConverter.ToString(track.ExtraData).Replace("-", "").ToLower();
                            sdp.AppendLine($"a=fmtp:96 sprop-parameter-sets={hexData}");
                        }

                        sdp.AppendLine($"a=control:trackID={track.StreamIndex}");
                        break;

                    case MediaType.Audio:
                        int payloadType = 97;
                        string codecName = track.CodecType switch
                        {
                            CodecType.AAC => "mpeg4-generic",
                            CodecType.PCM_MULAW => "PCMU",
                            CodecType.PCM_ALAW => "PCMA",
                            _ => "mpeg4-generic"
                        };

                        int clockRate = track.SampleRate > 0 ? track.SampleRate : 8000;

                        if (track.CodecType == CodecType.AAC)
                        {
                            sdp.AppendLine($"m=audio 0 RTP/AVP {payloadType}");
                            sdp.AppendLine($"a=rtpmap:{payloadType} {codecName}/{clockRate}/{track.Channels}");

                            // Для AAC нужен config
                            if (track.ExtraData != null && track.ExtraData.Length > 0)
                            {
                                string config = BitConverter.ToString(track.ExtraData).Replace("-", "").ToLower();
                                sdp.AppendLine($"a=fmtp:{payloadType} streamtype=5; profile-level-id=1; mode=AAC-hbr; config={config}; sizeLength=13; indexLength=3; indexDeltaLength=3");
                            }
                        }
                        else
                        {
                            sdp.AppendLine($"m=audio 0 RTP/AVP {payloadType}");
                            sdp.AppendLine($"a=rtpmap:{payloadType} {codecName}/{clockRate}");
                        }

                        sdp.AppendLine($"a=control:trackID={track.StreamIndex}");
                        break;
                }

                mediaIndex++;
            }

            return sdp.ToString();
        }

        /// <summary>
        /// Поставляет пакет в буфер трека
        /// </summary>
        /// <param name="streamIndex">Индекс потока</param>
        /// <param name="packet">Медиа пакет</param>
        public void EnqueuePacket(int streamIndex, PooledMediaPacket packet)
        {
            if (_isDisposed)
                return;

            // Увеличиваем счетчик ссылок для мультикастинга
            packet.AddReference();

            // Добавляем в буфер трека
            if (_trackBuffers.TryGetValue(streamIndex, out var buffer))
            {
                buffer.Enqueue(packet);
            }

            // Уведомляем подписчиков
            OnPacketReceived?.Invoke(streamIndex, packet);

            // Освобождаем нашу ссылку
            packet.ReleaseReference();
        }

        /// <summary>
        /// Подписывает клиента на указанные треки
        /// </summary>
        /// <param name="clientId">Идентификатор клиента</param>
        /// <param name="requestedTrackIds">Запрошенные треки</param>
        /// <returns>Подписка клиента</returns>
        public ClientSubscription Subscribe(string clientId, IEnumerable<string> requestedTrackIds)
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(MediaStreamManager));

            var subscription = new ClientSubscription(clientId, this);

            foreach (var trackId in requestedTrackIds)
            {
                var track = _tracks.Values.FirstOrDefault(t => t.TrackId == trackId);
                if (track != null)
                {
                    subscription.AddTrack(track.StreamIndex);
                }
            }

            _subscriptions[clientId] = subscription;
            return subscription;
        }

        /// <summary>
        /// Отписывает клиента
        /// </summary>
        /// <param name="clientId">Идентификатор клиента</param>
        public void Unsubscribe(string clientId)
        {
            _subscriptions.TryRemove(clientId, out var subscription);
            subscription?.Dispose();
        }

        /// <summary>
        /// Получает буфер для трека
        /// </summary>
        /// <param name="streamIndex">Индекс потока</param>
        internal RingBuffer GetBuffer(int streamIndex)
        {
            _trackBuffers.TryGetValue(streamIndex, out var buffer);
            return buffer;
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            _isRunning = false;

            foreach (var buffer in _trackBuffers.Values)
            {
                buffer.Dispose();
            }

            foreach (var subscription in _subscriptions.Values)
            {
                subscription.Dispose();
            }

            _trackBuffers.Clear();
            _subscriptions.Clear();
            _tracks.Clear();
        }
    }

    /// <summary>
    /// Подписка клиента на треки
    /// </summary>
    public sealed class ClientSubscription : IDisposable
    {
        private readonly string _clientId;
        private readonly MediaStreamManager _manager;
        private readonly HashSet<int> _subscribedTracks = new();
        private volatile bool _isDisposed;

        public string ClientId => _clientId;

        public IReadOnlySet<int> SubscribedTracks => _subscribedTracks;

        internal ClientSubscription(string clientId, MediaStreamManager manager)
        {
            _clientId = clientId;
            _manager = manager;
        }

        internal void AddTrack(int streamIndex)
        {
            lock (_subscribedTracks)
            {
                _subscribedTracks.Add(streamIndex);
            }
        }

        /// <summary>
        /// Получает следующий пакет из указанного трека
        /// </summary>
        public bool TryGetPacket(int streamIndex, out PooledMediaPacket packet)
        {
            if (_isDisposed)
            {
                packet = null;
                return false;
            }

            var buffer = _manager.GetBuffer(streamIndex);
            if (buffer == null)
            {
                packet = null;
                return false;
            }

            return buffer.TryDequeue(out packet);
        }

        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            _subscribedTracks.Clear();
        }
    }
}