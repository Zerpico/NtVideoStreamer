using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

/// <summary>
/// Муксер для доставки через MSE (WebSocket): fMP4 или WebM. Формирует init-сегмент один
/// раз и поток фрагментов/кластеров, отдаваемых через callback. Единый интерфейс вместо
/// раздельных IFmp4MuxerEngine / IWebMMuxerEngine.
/// </summary>
public interface IMseMuxer : IDisposable
{
    void InitializeTrack(MediaTrack track);
    void ProcessPacket(PooledMediaPacket packet);
    void Flush();

    /// <summary>
    /// RFC 6381 codec-строка для MSE (например "avc1.42c01e,mp4a.40.2" или "vp9,opus").
    /// Может быть null, пока не разобран первый keyframe/конфиг. Сервер отдаёт её клиенту
    /// в ready-сообщении, чтобы клиент не парсил init-сегмент сам.
    /// </summary>
    string? TryGetCodecString();
}

/// <summary>
/// Фабрика MSE-муксера. Одновременно является провайдером доставки (объявляет контейнер
/// и умеет решать, какие кодеки муксит).
/// </summary>
public interface IMseMuxerFactory : IStreamDeliveryProvider
{
    IMseMuxer Create(Action<byte[]> onSegmentReady);
}
