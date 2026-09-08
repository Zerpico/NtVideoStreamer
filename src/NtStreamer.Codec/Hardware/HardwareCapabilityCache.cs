using FFmpeg.AutoGen;
using System.Collections.Concurrent;

namespace NtStreamer.Codec.Hardware;

/// <summary>
/// Caches, with a time-to-live, whether a given codec can be decoded or encoded on a given hardware device.
/// <para>
/// Probing FFmpeg for hardware capabilities is comparatively expensive and a transient failure at startup
/// (busy GPU, driver still initializing) should not permanently disable acceleration. The TTL gives a balance:
/// results are reused within the window, then re-probed so a device that becomes available later is picked up.
/// </para>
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

    /// <summary>
    /// Общий на весь процесс кеш: зондирование FFmpeg-возможностей дорогое, а устройства
    /// одни на машину. Используется всеми потребителями (транскодер, генератор), чтобы
    /// проба выполнялась один раз, а не на каждый источник.
    /// </summary>
    public static readonly HardwareCapabilityCache Shared = new();

    private HardwareCapabilityCache(TimeSpan? ttl = null)
    {
        _ttl = ttl ?? TimeSpan.FromMinutes(5);
    }

    /// <summary> True when <paramref name="codec"/> can be decoded on <paramref name="device"/> with hardware acceleration. </summary>
    public bool CanDecode(AVCodecID codec, AVHWDeviceType device) =>
        Query(new CacheKey(codec, device, CapabilityKind.Decoder));

    /// <summary> True when <paramref name="codec"/> can be encoded on <paramref name="device"/> with hardware acceleration. </summary>
    public bool CanEncode(AVCodecID codec, AVHWDeviceType device) =>
        Query(new CacheKey(codec, device, CapabilityKind.Encoder));

    /// <summary> Drops all cached results, forcing a re-probe on next access. </summary>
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
