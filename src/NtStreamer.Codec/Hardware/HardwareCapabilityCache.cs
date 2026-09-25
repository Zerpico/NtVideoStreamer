using FFmpeg.AutoGen;
using System.Collections.Concurrent;

namespace NtStreamer.Codec.Hardware;

/// <summary>
/// Кеш (с TTL) доступности hw decode/encode кодека на устройстве. Зондирование FFmpeg
/// дорогое, а временный сбой на старте (GPU занят, драйвер ещё грузится) не должен навсегда
/// отключать hwaccel. TTL даёт баланс: результаты переиспользуются в пределах окна, затем
/// пробуются заново - устройство, ставшее доступным позже, будет подхвачено.
/// </summary>
internal sealed unsafe class HardwareCapabilityCache
{
    private enum CapabilityKind
    {
        Decoder,
        Encoder,
    }

    private readonly record struct CacheKey(AVCodecID Codec, AVHWDeviceType Device, CapabilityKind Kind);

    private readonly record struct CacheEntry(bool IsAvailable, DateTime ExpiresAtUtc)
    {
        public bool IsExpired => DateTime.UtcNow >= ExpiresAtUtc;
    }

    private readonly ConcurrentDictionary<CacheKey, CacheEntry> _cache = new();
    private readonly TimeSpan _ttl;

    // Общий на процесс кеш: проба дорогая, а устройства одни на машину. Используется всеми
    // потребителями (транскодер, генератор), чтобы проба выполнялась один раз.
    public static readonly HardwareCapabilityCache Shared = new();

    private HardwareCapabilityCache(TimeSpan? ttl = null)
    {
        _ttl = ttl ?? TimeSpan.FromMinutes(5);
    }

    /// <summary>true, если codec декодируется на device с hardware-ускорением.</summary>
    public bool CanDecode(AVCodecID codec, AVHWDeviceType device) =>
        Query(new CacheKey(codec, device, CapabilityKind.Decoder));

    /// <summary>true, если codec кодируется на device с hardware-ускорением.</summary>
    public bool CanEncode(AVCodecID codec, AVHWDeviceType device) =>
        Query(new CacheKey(codec, device, CapabilityKind.Encoder));

    /// <summary>Сбрасывает все кешированные результаты - следующее обращение пробует заново.</summary>
    public void Invalidate() => _cache.Clear();

    private bool Query(CacheKey key)
    {
        if (_cache.TryGetValue(key, out var entry) && !entry.IsExpired)
            return entry.IsAvailable;

        var available = key.Kind == CapabilityKind.Decoder
            ? HasHardwareDecoder(key.Codec, key.Device) && HardwareDeviceManager.IsDeviceAvailable(key.Device)
            : HasHardwareEncoder(key.Codec, key.Device) && HardwareDeviceManager.IsDeviceAvailable(key.Device);

        _cache[key] = new CacheEntry(available, DateTime.UtcNow + _ttl);
        return available;
    }

    private static bool HasHardwareDecoder(AVCodecID codecId, AVHWDeviceType deviceType)
    {
        void* opaque = null;
        for (var codec = ffmpeg.av_codec_iterate(&opaque); codec != null; codec = ffmpeg.av_codec_iterate(&opaque))
        {
            if (ffmpeg.av_codec_is_decoder(codec) == 0 || codec->id != codecId)
                continue;

            if (SupportsDevice(codec, deviceType))
                return true;
        }

        return false;
    }

    private static bool HasHardwareEncoder(AVCodecID codecId, AVHWDeviceType deviceType)
    {
        void* opaque = null;
        for (var codec = ffmpeg.av_codec_iterate(&opaque); codec != null; codec = ffmpeg.av_codec_iterate(&opaque))
        {
            if (ffmpeg.av_codec_is_encoder(codec) == 0 || codec->id != codecId)
                continue;

            if (SupportsDevice(codec, deviceType))
                return true;
        }

        return false;
    }

    private static bool SupportsDevice(AVCodec* codec, AVHWDeviceType deviceType)
    {
        for (var i = 0; ; i++)
        {
            var config = ffmpeg.avcodec_get_hw_config(codec, i);
            if (config == null)
                break;

            // 0x01 == AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX
            if (config->device_type == deviceType && (config->methods & 0x01) != 0)
                return true;
        }

        return false;
    }
}
