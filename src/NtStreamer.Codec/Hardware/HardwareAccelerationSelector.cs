using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;

namespace NtStreamer.Codec.Hardware;

/// <summary>
/// Automatically chooses a hardware device for a decode -> filter -> encode chain.
/// <para>
/// There are no manual "use NVIDIA / use Intel" switches: the best available device is picked automatically.
/// The overriding goal is to keep the whole chain on a single device so a decoded (and filtered) frame never has
/// to travel GPU -> system memory -> another GPU. When no single device can do both decode and encode, the
/// selection degrades gracefully to a hybrid (hardware decode + software encode) rather than dropping straight to
/// a full software pipeline.
/// </para>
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

    /// <summary> Selects a device for transcoding <paramref name="sourceCodec"/> into <paramref name="targetCodec"/>. </summary>
    public DeviceSelection Select(AVCodecID sourceCodec, AVCodecID targetCodec)
    {
        foreach (var device in Priority)
        {
            var canDecode = _cache.CanDecode(sourceCodec, device);
            var canEncode = _cache.CanEncode(targetCodec, device);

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
    /// Выбирает устройство для сценария «только кодирование» (кадры уже в системной памяти,
    /// декодировать нечего — например, генератор тест-паттерна). Возвращает первое устройство
    /// из приоритетного списка, умеющее кодировать <paramref name="targetCodec"/>, иначе NONE.
    /// </summary>
    public AVHWDeviceType SelectForEncode(AVCodecID targetCodec)
    {
        foreach (var device in Priority)
        {
            if (_cache.CanEncode(targetCodec, device))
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
}
