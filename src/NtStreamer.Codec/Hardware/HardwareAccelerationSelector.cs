using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;

namespace NtStreamer.Codec.Hardware;

/// <summary>
/// Автовыбор hw-устройства для цепочки decode -> filter -> encode. Ручных переключателей
/// "NVIDIA/Intel" нет - лучшее доступное устройство выбирается само. Главная цель - держать
/// всю цепочку на одном устройстве, чтобы декодированный (и отфильтрованный) кадр не ездил
/// GPU -> system memory -> GPU. Если одно устройство не умеет и decode, и encode, деградируем
/// до hybrid (hw decode + software encode), а не до полного software.
/// </summary>
internal sealed class HardwareAccelerationSelector
{
    // Highest priority first. NONE (software) is handled explicitly as the final fallback.
    private static readonly AVHWDeviceType[] Priority =
    [
        AVHWDeviceType.AV_HWDEVICE_TYPE_CUDA, // NVIDIA
        AVHWDeviceType.AV_HWDEVICE_TYPE_QSV,  // Intel Quick Sync
    ];

    private readonly HardwareCapabilityCache _cache;
    private readonly ILogger<HardwareAccelerationSelector> _logger;

    public HardwareAccelerationSelector(HardwareCapabilityCache cache, ILoggerFactory loggerFactory)
    {
        _cache = cache;
        _logger = loggerFactory.CreateLogger<HardwareAccelerationSelector>();
    }

    /// <summary>Выбирает устройство для транскодинга sourceCodec -> targetCodec</summary>
    public DeviceSelection Select(AVCodecID sourceCodec, AVCodecID targetCodec)
    {
        foreach (var device in Priority)
        {
            var canDecode = _cache.CanDecode(sourceCodec, device);
            var canEncode = CanEncode(targetCodec, device);

            if (canDecode && canEncode)
            {
                _logger.LogInformation(
                    "Hardware selection: full {Device} for {Source} -> {Target} (single device, no copies)",
                    device, sourceCodec, targetCodec);
                return new DeviceSelection(device, device, device, IsHybrid: false);
            }

            if (canDecode)
            {
                _logger.LogInformation(
                    "Hardware selection: hybrid {Device} decode/filter + software encode for {Source} -> {Target}",
                    device, sourceCodec, targetCodec);
                return new DeviceSelection(device, AVHWDeviceType.AV_HWDEVICE_TYPE_NONE, device, IsHybrid: true);
            }

            if (canEncode)
            {
                _logger.LogInformation(
                    "Hardware selection: software decode + hybrid {Device} encode for {Source} -> {Target}",
                    device, sourceCodec, targetCodec);
                return new DeviceSelection(AVHWDeviceType.AV_HWDEVICE_TYPE_NONE, device, AVHWDeviceType.AV_HWDEVICE_TYPE_NONE, IsHybrid: true);
            }
        }

        _logger.LogInformation(
            "Hardware selection: software for {Source} -> {Target} (no compatible hardware device)",
            sourceCodec, targetCodec);
        return DeviceSelection.Software;
    }

    /// <summary>
    /// Выбирает устройство для сценария "только кодирование" (кадры уже в системной памяти,
    /// декодировать нечего - например, генератор тест-паттерна). Возвращает первое устройство
    /// из приоритетного списка, умеющее кодировать targetCodec, иначе NONE
    /// </summary>
    public AVHWDeviceType SelectForEncode(AVCodecID targetCodec)
    {
        foreach (var device in Priority)
        {
            if (CanEncode(targetCodec, device))
            {
                _logger.LogInformation(
                    "Hardware selection: {Device} encode for {Target} (encode-only)", device, targetCodec);
                return device;
            }
        }

        _logger.LogInformation(
            "Hardware selection: software encode for {Target} (no compatible hardware encoder)", targetCodec);
        return AVHWDeviceType.AV_HWDEVICE_TYPE_NONE;
    }

    /// <summary>MJPEG кодируем только программно: mjpeg_qsv пишет три таблицы квантования, а RTP/JPEG ждёт две.</summary>
    private bool CanEncode(AVCodecID targetCodec, AVHWDeviceType device) =>
        targetCodec != AVCodecID.AV_CODEC_ID_MJPEG && _cache.CanEncode(targetCodec, device);
}
