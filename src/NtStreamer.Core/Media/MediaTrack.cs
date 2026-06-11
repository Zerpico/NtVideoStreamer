using System;
using System.Threading;

namespace NtStreamer.Core.Media;

/// <summary>
/// Базовый класс одного "трека" (потока) внутри <see cref="MediaChannel"/>.
///
/// Иерархия задумана по подобию simple-media-server:
///   <see cref="MediaTrack"/> (abstract)
///     ├── <see cref="VideoTrack"/> (abstract)
///     │      ├── H264Track   (в проекте NtStreamer.Codec)
///     │      └── H265Track   (в проекте NtStreamer.Codec)
///     └── <see cref="AudioTrack"/> (abstract)
///            └── AACTrack    (в проекте NtStreamer.Codec)
///
/// Абстрактные базы живут в Core, потому что <see cref="MediaChannel"/>/<c>GopCache</c>
/// оперируют именно базой <see cref="MediaTrack"/>. Кодек-специфичные подклассы
/// (со всем парсингом SPS/PPS и генерацией SDP) вынесены в проект NtStreamer.Codec.
///
/// Зачем такая иерархия:
///   * Кодек-специфичные данные (SPS/PPS/VPS, AudioSpecificConfig, profile-level-id)
///     лежат в конкретном подклассе и НЕ загрязняют базу.
///   * Каждый трек сам умеет сгенерировать кусок SDP/onMetaData/codecpar для своего
///     кодека — протокол-адаптеры (RTSP / RTMP / WebRTC) просто вызывают
///     <see cref="BuildSdpMediaSection"/> и склеивают результат.
///   * Трек может ОБНОВИТЬСЯ на лету (поменялся SPS — поменялось разрешение).
///     Об этом сигнализирует событие <see cref="Changed"/>, на которое
///     подписываются адаптеры/подписчики (для RTSP это значит «надо отправить
///     RTCP Bye и переоткрыть сессию», для WebRTC — renegotiation).
///   * Продьюсер при доставке access-unit'а может вызвать
///     <see cref="TryUpdateFromAccessUnit"/> — трек сам парсит и обновит конфигурацию.
///     Это позволяет продьюсеру не заморачиваться с парсингом SPS/PPS.
///
/// Потокобезопасность:
///   * Поля кодек-конфига обновляются атомарно через volatile-ссылки
///     или через интерлокированную замену (см. подклассы).
///   * Чтение конфига всегда даёт консистентный снимок (immutable record + Volatile.Read).
/// </summary>
public abstract class MediaTrack
{
    /// <summary>
    /// Индекс трека внутри канала (как правило 0 = видео, 1 = аудио).
    /// Совпадает с <see cref="PooledMediaPacket.StreamIndex"/> публикуемых пакетов.
    /// </summary>
    public required int Index { get; init; }

    /// <summary>
    /// Идентификатор трека, используемый в URL/SDP (например "trackID=0").
    /// </summary>
    public required string TrackId { get; init; }

    /// <summary>
    /// Видео / аудио / субтитры. Возвращается подклассом.
    /// </summary>
    public abstract MediaType MediaType { get; }

    /// <summary>
    /// Кодек. Возвращается подклассом.
    /// </summary>
    public abstract CodecType CodecType { get; }

    /// <summary>
    /// Имя кодека для SDP (например "H264", "MPEG4-GENERIC").
    /// </summary>
    public abstract string SdpCodecName { get; }

    /// <summary>
    /// Timebase числитель (обычно 1).
    /// </summary>
    public int TimebaseNum { get; init; } = 1;

    /// <summary>
    /// Timebase знаменатель.
    /// Для видео в RTP/SDP обычно 90000, для аудио — частота дискретизации.
    /// </summary>
    public int TimebaseDen { get; init; } = 90000;

    /// <summary>
    /// Нужно ли подписчику дождаться ключевого пакета перед началом доставки.
    /// По умолчанию true для видео.
    /// </summary>
    public virtual bool RequiresKeyFrame => MediaType == MediaType.Video;

    /// <summary>
    /// Готов ли трек к выдаче клиентам.
    /// Для H264/H265 — есть SPS+PPS. Для AAC — есть AudioSpecificConfig.
    /// Если не готов — RTSP DESCRIBE должен подождать (или вернуть 503),
    /// потому что без этой инфы клиент не сможет декодировать.
    /// </summary>
    public abstract bool IsConfigReady { get; }

    /// <summary>
    /// Версия конфигурации трека. Увеличивается на 1 при каждом изменении
    /// (новый SPS/PPS, новое разрешение, новый ASC). Подписчики могут сравнивать
    /// эту версию со своей последней увиденной, чтобы понять — нужна ли пере-конфигурация.
    /// </summary>
    public int ConfigVersion => Volatile.Read(ref _configVersion);
    private int _configVersion;

    /// <summary>
    /// Событие изменения конфигурации трека (например смена SPS).
    /// Вызывается в потоке продьюсера, обработчики ДОЛЖНЫ быть быстрыми.
    /// </summary>
    public event Action<MediaTrack>? Changed;

    /// <summary>
    /// Поднять событие <see cref="Changed"/>. Вызывается подклассами после
    /// атомарной замены своих конфиг-полей.
    /// </summary>
    protected void RaiseChanged()
    {
        Interlocked.Increment(ref _configVersion);
        Changed?.Invoke(this);
    }

    /// <summary>
    /// Попробовать обновить кодек-конфиг из приходящего пакета.
    /// Реализация подкласса:
    ///   * для H.264 — ищет SPS/PPS NALU в пакете (inband config);
    ///   * для AAC  — обычно ничего (ASC задаётся через ExtraData).
    /// Возвращает true, если конфиг реально поменялся.
    /// </summary>
    public virtual bool TryUpdateFromAccessUnit(ReadOnlySpan<byte> accessUnit) => false;

    /// <summary>
    /// Сгенерировать секцию SDP для этого трека (всё начиная с m=...).
    /// Пример для H.264:
    /// <code>
    /// m=video 0 RTP/AVP 96
    /// a=rtpmap:96 H264/90000
    /// a=fmtp:96 packetization-mode=1;profile-level-id=42C01E;sprop-parameter-sets=...
    /// a=control:trackID=0
    /// </code>
    /// </summary>
    /// <param name="rtpPayloadType">Динамический RTP payload type (обычно 96..127).</param>
    public abstract string BuildSdpMediaSection(int rtpPayloadType);
}

// ─────────────────────────────────────────────────────────────────────────────
// VIDEO
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// База для всех видеотреков.
/// Хранит общие параметры (ширина/высота/fps) + ExtraData.
/// </summary>
public abstract class VideoTrack : MediaTrack
{
    public sealed override MediaType MediaType => MediaType.Video;

    /// <summary>
    /// Ширина (текущая). Обновляется при смене SPS.
    /// </summary>
    public int Width { get; protected set; }

    /// <summary>
    /// Высота (текущая).
    /// </summary>
    public int Height { get; protected set; }

    /// <summary>
    /// FPS (информативно, реальный темп задаётся PTS пакетов).
    /// </summary>
    public double FrameRate { get; protected set; }
}

// ─────────────────────────────────────────────────────────────────────────────
// AUDIO
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// База для всех аудиотреков.
/// </summary>
public abstract class AudioTrack : MediaTrack
{
    public sealed override MediaType MediaType => MediaType.Audio;

    /// <summary> Частота дискретизации. </summary>
    public int SampleRate { get; protected set; }

    /// <summary> Количество каналов. </summary>
    public int Channels { get; protected set; }

    /// <summary> Размер семпла в битах (обычно 16). </summary>
    public int BitsPerSample { get; protected set; } = 16;

    /// <summary> Аудио обычно НЕ требует ожидания "ключевого" пакета. </summary>
    public override bool RequiresKeyFrame => false;
}
