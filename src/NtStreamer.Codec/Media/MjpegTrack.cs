using System.Text;
using NtStreamer.Codec.Bitstream;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Media;

/// <summary>
/// MJPEG video track.
/// Парсит JPEG access unit и хранит текущий кадр для RTP-пакетизатора.
/// </summary>
public sealed class MjpegTrack : VideoTrack
{
    private MjpegFrameInfo? _currentFrame;

    // Счётчик кадров для периодической проверки
    private int _frameCounter;

    // Количество кадров подряд с одинаковой конфигурацией
    private int _stableConfigCount;

    // Порог стабилизации: после стольких одинаковых кадров переходим в режим пропуска
    private const int StableThreshold = 3;

    // Интервал периодической проверки (кадров)
    private const int RecheckInterval = 300;

    public MjpegTrack()
    {
        TimebaseNum = 1;
        TimebaseDen = 90000;
    }

    public override CodecType CodecType => CodecType.MJPEG;
    public override string SdpCodecName => "JPEG";
    public override int? StaticPayloadType => 26;
    public override bool IsConfigReady => true;

    public MjpegFrameInfo? CurrentFrame => Volatile.Read(ref _currentFrame);

    /// <summary>
    /// Оптимизированное обновление: парсит только пока конфигурация не стабилизируется,
    /// затем пропускает парсинг и проверяет периодически.
    /// </summary>
    public override bool TryUpdateFromAccessUnit(ReadOnlyMemory<byte> accessUnit, bool isKeyFrame = false)
    {
        if (accessUnit.IsEmpty)
            return false;

        var current = Volatile.Read(ref _currentFrame);
        int counter = Interlocked.Increment(ref _frameCounter);

        // Решаем, нужен ли парсинг
        bool needParse = current is null                              // Первый кадр
                      || _stableConfigCount < StableThreshold         // Ещё не стабилизировалось
                      || (counter % RecheckInterval == 0)             // Периодическая проверка
                      || isKeyFrame;

        if (!needParse)
            return false;

        // Парсим
        if (!MjpegFrameParser.TryParse(accessUnit.Span, out var parsed) || parsed is null)
            return false;

        return UpdateCurrent(parsed);
    }

    /// <summary>
    /// Для пакетизатора: всегда возвращает актуальный кадр.
    /// Если кэш пуст (первый кадр ещё не распарсен), форсирует парсинг.
    /// </summary>
    public bool TryGetFrameInfo(ReadOnlyMemory<byte> accessUnit, out MjpegFrameInfo? frameInfo)
    {
        frameInfo = Volatile.Read(ref _currentFrame);

        // Если кэш есть и мы не в режиме обязательной проверки — возвращаем сразу
        if (frameInfo != null && _stableConfigCount >= StableThreshold)
            return true;

        // Иначе парсим (первый кадр или периодическая проверка)
        if (!MjpegFrameParser.TryParse(accessUnit.Span, out var parsed) || parsed is null)
        {
            // Если парсинг не удался, но кэш есть — используем кэш
            // (может быть битый кадр, но лучше отправить что-то чем ничего)
            return frameInfo != null;
        }

        UpdateCurrent(parsed);
        frameInfo = parsed;
        return true;
    }

    private bool UpdateCurrent(MjpegFrameInfo info)
    {
        var previous = Volatile.Read(ref _currentFrame);
        bool configChanged = previous is null || !info.HasSameCodecConfig(previous);

        Volatile.Write(ref _currentFrame, info);

        if (configChanged)
        {
            // Конфигурация изменилась — сбрасываем счётчик стабильности
            _stableConfigCount = 0;
            Width = info.PixelWidth;
            Height = info.PixelHeight;
            RaiseChanged();
        }
        else
        {
            // Конфигурация та же — увеличиваем счётчик стабильности
            _stableConfigCount++;
        }

        return configChanged;
    }

    public override string BuildSdpMediaSection(int rtpPayloadType)
    {
        var sb = new StringBuilder();
        sb.Append("m=video 0 RTP/AVP ").Append(rtpPayloadType).Append("\r\n");
        sb.Append("a=rtpmap:").Append(rtpPayloadType).Append(' ').Append(SdpCodecName)
          .Append('/').Append(TimebaseDen).Append("\r\n");
        sb.Append("a=control:").Append(TrackId).Append("\r\n");
        return sb.ToString();
    }
}