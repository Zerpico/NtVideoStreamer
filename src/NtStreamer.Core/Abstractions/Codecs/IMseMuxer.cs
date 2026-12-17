using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Buffers;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

/// <summary>
/// Муксер для MSE (WebSocket): fMP4 или WebM. Init-сегмент один раз, дальше поток
/// фрагментов/кластеров через callback.
/// </summary>
public interface IMseMuxer : IDisposable
{
    void InitializeTrack(MediaTrack track);
    void ProcessPacket(PooledMediaPacket packet);
    void Flush();

    /// <summary>
    /// RFC 6381 codec-строка для MSE (напр. "avc1.42c01e,mp4a.40.2" или "vp9,opus").
    /// null - пока не разобран первый keyframe/конфиг; сервер отдаёт её в ready-сообщении.
    /// </summary>
    string? TryGetCodecString();
}

/// <summary>
/// Фабрика MSE-муксера. Одновременно провайдер доставки (объявляет контейнер и решает,
/// какие кодеки муксит).
/// </summary>
public interface IMseMuxerFactory : IStreamDeliveryProvider
{
    IMseMuxer Create(Action<MediaBufferLease> onSegmentReady);
}
