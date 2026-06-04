using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace NtStreamer.Core.Media;

/// <summary>
/// Базовый класс одного "трека" (потока) внутри <see cref="MediaChannel"/>.
///
/// Иерархия задумана по подобию simple-media-server:
///   <see cref="MediaTrack"/> (abstract)
///     ├── <see cref="VideoTrack"/> (abstract)
///     │      ├── <see cref="H264Track"/>
///     │      └── <see cref="H265Track"/>
///     └── <see cref="AudioTrack"/> (abstract)
///            └── <see cref="AACTrack"/>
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
///     или через интерлокированную замену (см. <see cref="H264Track"/>).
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

/// <summary>
/// H.264 (AVC).
/// Хранит SPS / PPS (raw, без emulation-prevention зачисток), profile-level-id и
/// packetization-mode. Поддерживает inband обновление SPS/PPS.
/// </summary>
public sealed class H264Track : VideoTrack
{
    public override CodecType CodecType => CodecType.H264;
    public override string SdpCodecName => "H264";

    // Хранение SPS/PPS под volatile-ссылками: писатель — продьюсер, читателей много (адаптеры).
    private byte[]? _sps;
    private byte[]? _pps;

    public int PacketizationMode { get; init; } = 1;

    /// <summary> Последний известный SPS. </summary>
    public byte[]? Sps => Volatile.Read(ref _sps);

    /// <summary> Последний известный PPS. </summary>
    public byte[]? Pps => Volatile.Read(ref _pps);

    /// <summary> profile-level-id, для fmtp в SDP. </summary>
    public int? ProfileLevelId { get; protected set; }

    public override bool IsConfigReady => Sps != null && Pps != null;

    /// <summary>
    /// Прямая установка SPS/PPS (если продьюсер уже распарсил avcC контейнера).
    /// </summary>
    public void SetParameterSets(byte[]? sps, byte[]? pps)
    {
        bool changed = false;
        if (sps != null && !ByteArraysEqual(_sps, sps))
        {
            Volatile.Write(ref _sps, (byte[])sps.Clone());
            UpdateResolutionFromSps(sps);
            changed = true;
        }
        if (pps != null && !ByteArraysEqual(_pps, pps))
        {
            Volatile.Write(ref _pps, (byte[])pps.Clone());
            changed = true;
        }
        if (changed) RaiseChanged();
    }

    /// <summary>
    /// Inband обновление: вытащить SPS/PPS NALU из access unit (Annex-B или AVCC).
    /// Распознаём оба формата:
    ///   * Annex-B: NALU начинаются с 00 00 00 01 / 00 00 01;
    ///   * AVCC: длина-префикс 4 байта BE + NALU.
    /// </summary>
    public override bool TryUpdateFromAccessUnit(ReadOnlySpan<byte> accessUnit)
    {
        if (accessUnit.IsEmpty) return false;

        bool changed = false;
        foreach (var nalu in EnumerateH264Nalus(accessUnit))
        {
            if (nalu == null || nalu.Length == 0) continue;
            int naluType = nalu[0] & 0x1F;
            // 7 = SPS, 8 = PPS
            if (naluType == 7)
            {
                if (!ByteArraysEqual(_sps, nalu))
                {
                    Volatile.Write(ref _sps, nalu.ToArray());
                    UpdateResolutionFromSps(nalu);
                    changed = true;
                }
            }
            else if (naluType == 8)
            {
                if (!ByteArraysEqual(_pps, nalu))
                {
                    Volatile.Write(ref _pps, nalu.ToArray());
                    changed = true;
                }
            }
        }

        if (changed) RaiseChanged();
        return changed;
    }

    public override string BuildSdpMediaSection(int rtpPayloadType)
    {
        var sb = new StringBuilder();
        sb.Append("m=video 0 RTP/AVP ").Append(rtpPayloadType).Append("\r\n");
        //sb.Append("c=IN IP4 0.0.0.0\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName)
          .Append('/').Append(TimebaseDen).Append("\r\n");

        sb.Append("a=fmtp:").Append(rtpPayloadType)
          .Append(" packetization-mode=").Append(PacketizationMode);

        var profile = ProfileLevelId;
        if (profile > 0)
            sb.Append(";profile-level-id=").Append(string.Format("{0:X6}", profile));

        var sps = Sps;
        var pps = Pps;
        if (sps != null && pps != null)
        {
            sb.Append(";sprop-parameter-sets=")
              .Append(Convert.ToBase64String(sps)).Append(',')
              .Append(Convert.ToBase64String(pps));
        }
        sb.Append("\r\n");

        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }

    private void UpdateResolutionFromSps(ReadOnlySpan<byte> sps)
    {
        H264NalParser.H264DecodeSps(sps, out int profile, out int width, out int height, out double fps);
        Width = width;
        Height = height;
        FrameRate = fps;
        ProfileLevelId = profile;
    }


    /// <summary>
    /// Универсальный итератор NALU: поддерживает Annex-B и AVCC (4-байтные length-префиксы).
    /// </summary>
    private static IEnumerable<byte[]> EnumerateH264Nalus(ReadOnlySpan<byte> au)
    {
        // Сначала попробуем Annex-B.
        if (LooksLikeAnnexB(au))
        {
            return EnumerateAnnexB(au.ToArray());
        }
        // Иначе AVCC (length-prefix).
        return EnumerateAvcc(au.ToArray());
    }

    private static bool LooksLikeAnnexB(ReadOnlySpan<byte> au)
    {
        if (au.Length < 3) return false;
        if (au[0] == 0 && au[1] == 0 && au[2] == 1) return true;
        if (au.Length >= 4 && au[0] == 0 && au[1] == 0 && au[2] == 0 && au[3] == 1) return true;
        return false;
    }

    private static IEnumerable<byte[]> EnumerateAnnexB(byte[] au)
    {
        int i = 0;
        while (i < au.Length)
        {
            // Найти стартовый код.
            int sc = FindStartCode(au, i, out int scLen);
            if (sc < 0) yield break;
            int naluStart = sc + scLen;
            // Найти следующий стартовый код.
            int next = FindStartCode(au, naluStart, out _);
            int naluEnd = next < 0 ? au.Length : next;
            if (naluEnd > naluStart)
            {
                var nalu = new byte[naluEnd - naluStart];
                Buffer.BlockCopy(au, naluStart, nalu, 0, nalu.Length);
                yield return nalu;
            }
            if (next < 0) yield break;
            i = next;
        }
    }

    private static int FindStartCode(byte[] data, int from, out int scLen)
    {
        for (int i = from; i + 2 < data.Length; i++)
        {
            if (data[i] == 0 && data[i + 1] == 0)
            {
                if (data[i + 2] == 1) { scLen = 3; return i; }
                if (i + 3 < data.Length && data[i + 2] == 0 && data[i + 3] == 1) { scLen = 4; return i; }
            }
        }
        scLen = 0;
        return -1;
    }

    private static IEnumerable<byte[]> EnumerateAvcc(byte[] au)
    {
        int i = 0;
        while (i + 4 <= au.Length)
        {
            int len = (au[i] << 24) | (au[i + 1] << 16) | (au[i + 2] << 8) | au[i + 3];
            i += 4;
            if (len <= 0 || i + len > au.Length) yield break;
            var nalu = new byte[len];
            Buffer.BlockCopy(au, i, nalu, 0, len);
            yield return nalu;
            i += len;
        }
    }

    private static bool ByteArraysEqual(byte[]? a, ReadOnlySpan<byte> b)
    {
        if (a == null) return false;
        return ((ReadOnlySpan<byte>)a).SequenceEqual(b);
    }
}

/// <summary>
/// H.265 (HEVC). Заготовка — структура аналогична H.264, но добавляется VPS.
/// </summary>
public sealed class H265Track : VideoTrack
{
    public override CodecType CodecType => CodecType.H265;
    public override string SdpCodecName => "H265";

    private byte[]? _vps;
    private byte[]? _sps;
    private byte[]? _pps;

    public byte[]? Vps => Volatile.Read(ref _vps);
    public byte[]? Sps => Volatile.Read(ref _sps);
    public byte[]? Pps => Volatile.Read(ref _pps);

    public override bool IsConfigReady => Vps != null && Sps != null && Pps != null;

    public void SetParameterSets(byte[]? vps, byte[]? sps, byte[]? pps)
    {
        bool changed = false;
        if (vps != null && !SpanEquals(_vps, vps)) { Volatile.Write(ref _vps, (byte[])vps.Clone()); changed = true; }
        if (sps != null && !SpanEquals(_sps, sps)) { Volatile.Write(ref _sps, (byte[])sps.Clone()); changed = true; }
        if (pps != null && !SpanEquals(_pps, pps)) { Volatile.Write(ref _pps, (byte[])pps.Clone()); changed = true; }
        if (changed) RaiseChanged();
    }

    public override string BuildSdpMediaSection(int rtpPayloadType)
    {
        var sb = new StringBuilder();
        sb.Append("m=video 0 RTP/AVP ").Append(rtpPayloadType).Append("\r\n");
        sb.Append("c=IN IP4 0.0.0.0\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName).Append('/').Append(TimebaseDen).Append("\r\n");

        sb.Append("a=fmtp:").Append(rtpPayloadType);
        bool first = true;
        void AppendSprop(string name, byte[]? data)
        {
            if (data == null) return;
            sb.Append(first ? " " : ";"); first = false;
            sb.Append(name).Append('=').Append(Convert.ToBase64String(data));
        }
        AppendSprop("sprop-vps", Vps);
        AppendSprop("sprop-sps", Sps);
        AppendSprop("sprop-pps", Pps);
        sb.Append("\r\n");

        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }

    private static bool SpanEquals(byte[]? a, byte[] b)
    {
        if (a == null) return false;
        return ((ReadOnlySpan<byte>)a).SequenceEqual(b);
    }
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

/// <summary>
/// AAC (mpeg4-generic). Хранит AudioSpecificConfig (2 байта обычно).
/// </summary>
public sealed class AACTrack : AudioTrack
{
    public override CodecType CodecType => CodecType.AAC;
    public override string SdpCodecName => "MPEG4-GENERIC";

    private byte[]? _audioSpecificConfig;
    public byte[]? AudioSpecificConfig => Volatile.Read(ref _audioSpecificConfig);

    public override bool IsConfigReady => AudioSpecificConfig != null;

    /// <summary>
    /// Установить параметры (обычно вызывается продьюсером один раз после парсинга adts/контейнера).
    /// </summary>
    public void Configure(int sampleRate, int channels, byte[] audioSpecificConfig)
    {
        SampleRate = sampleRate;
        Channels = channels;

        var current = _audioSpecificConfig;
        if (current == null || !((ReadOnlySpan<byte>)current).SequenceEqual(audioSpecificConfig))
        {
            Volatile.Write(ref _audioSpecificConfig, (byte[])audioSpecificConfig.Clone());
            RaiseChanged();
        }
    }

    public override string BuildSdpMediaSection(int rtpPayloadType)
    {
        var sb = new StringBuilder();
        sb.Append("m=audio 0 RTP/AVP ").Append(rtpPayloadType).Append("\r\n");
        sb.Append("c=IN IP4 0.0.0.0\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName)
          .Append('/').Append(SampleRate.ToString(CultureInfo.InvariantCulture))
          .Append('/').Append(Channels.ToString(CultureInfo.InvariantCulture)).Append("\r\n");

        sb.Append("a=fmtp:").Append(rtpPayloadType)
          .Append(" streamtype=5;profile-level-id=1;mode=AAC-hbr;sizelength=13;indexlength=3;indexdeltalength=3");

        var asc = AudioSpecificConfig;
        if (asc != null)
        {
            sb.Append(";config=");
            foreach (var b in asc) sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        sb.Append("\r\n");

        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }
}
