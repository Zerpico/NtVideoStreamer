using System.Buffers;

namespace NtStreamer.Core.Media;

/// <summary>
/// Тип медиа контента
/// </summary>
public enum MediaType : byte
{
    None = 0,
    Video = 1,
    Audio = 2,
    Subtitle = 3
}

    /// <summary>
    /// Кодек медиа (используются значения из FFmpeg codec_ids)
    /// </summary>
    public enum CodecType : ushort
    {
        NONE = 0,
        
        // Video codecs (base values from FFmpeg)
        H264 = 27,      // AV_CODEC_ID_H264
        HEVC = 139,     // AV_CODEC_ID_HEVC
        FFV1 = 33,      // AV_CODEC_ID_FFV1
        MJPEG = 7,      // AV_CODEC_ID_MJPEG
        VP8 = 139,      // AV_CODEC_ID_VP8 (will use same as HEVC in NtStreamer)
        VP9 = 167,      // AV_CODEC_ID_VP9
        AV1 = 226,      // AV_CODEC_ID_AV1
        
        // For VVC/AVS3 use higher values that won't conflict with FFmpeg base IDs
        // These are NtStreamer-specific extensions
        H265 = 39,      // Placeholder for HEVC (H.265)
        VVC = 174,      // AV_CODEC_ID_VVC placeholder
        
        // Audio codecs (start from 1000 to avoid conflict with video codec IDs)
        AAC = 1000,
        MP3 = 1001,
        PCM_MULAW = 1002,
        PCM_ALAW = 1003,
    }

/// <summary>
/// Медиа пакет для потоковой передачи
/// </summary>
public ref struct MediaPacket : IPooledObject
{
    private readonly Span<byte> mSpan;
    private readonly IMemoryOwner<byte>? mPooledMemory;
    
    /// <summary>
    /// PTS (Presentation Time Stamp) - время показа
    /// </summary>
    public long Pts { get; set; }
    
    /// <summary>
    /// DTS (Decoding Time Stamp) - время декодирования
    /// </summary>
    public long Dts { get; set; }
    
    /// <summary>
    /// Дельта PTS для вычисления длительности кадра
    /// </summary>
    public long PtsDelta { get; set; }
    
    /// <summary>
    /// Уникальный идентификатор пакета для отслеживания
    /// </summary>
    public long PacketId { get; set; }
    
    /// <summary>
    /// Кодек медиа
    /// </summary>
    public CodecType CodecType { get; set; }
    
    /// <summary>
    /// Является ключевым кадром (I-frame)
    /// </summary>
    public bool IsKeyPacket { get; set; }
    
    /// <summary>
    /// Индекс потока в источнике
    /// </summary>
    public int StreamIndex { get; set; }
    
    /// <summary>
    /// Временная метка пакета
    /// </summary>
    public TimeSpan TimeSpan { get; set; }
    
    /// <summary>
    /// Тип медиа (видео/аудио)
    /// </summary>
    public MediaType MediaType => CodecType == CodecType.NONE ? MediaType.None : (int)CodecType > ushort.MaxValue ? MediaType.Audio : MediaType.Video;
    
    /// <summary>
    /// Данные пакета
    /// </summary>
    public Span<byte> Data => IsPooled ? mPooledMemory!.Memory.Span : mSpan;
    
    /// <summary>
    /// Является ли пакет выделенным из пула
    /// </summary>
    public bool IsPooled => mPooledMemory != null;
    
    /// <summary>
    /// Счетчик ссылок для мультикастинга
    /// </summary>
    private int mReferenceCount;
    
    /// <summary>
    /// Создает пакет с выделением из пула
    /// </summary>
    private MediaPacket(IMemoryOwner<byte> memory, CodecType codecType)
    {
        mSpan = null;
        mPooledMemory = memory;
        CodecType = codecType;
        mReferenceCount = 1;
        PacketId = 0;
        Pts = 0;
        Dts = 0;
        PtsDelta = 0;
    }
    
    /// <summary>
    /// Создает пакет из существующих данных (без копирования)
    /// </summary>
    public static MediaPacket CreateFromSpan(ReadOnlySpan<byte> data, CodecType codecType)
    {
        var pool = MemoryPool<byte>.Shared;
        var memory = pool.Rent(data.Length);
        data.CopyTo(memory.Memory.Span);
        
        return new MediaPacket(memory, codecType);
    }
    
    /// <summary>
    /// Создает пакет с указанным размером
    /// </summary>
    public static MediaPacket CreatePooled(int size, CodecType codecType)
    {
        var pool = MemoryPool<byte>.Shared;
        var memory = pool.Rent(size);
        return new MediaPacket(memory, codecType);
    }
    
    /// <summary>
    /// Копирует данные в пакет
    /// </summary>
    public void CopyData(ReadOnlySpan<byte> data)
    {
        data.CopyTo(Data);
    }
    
    /// <summary>
    /// Добавляет ссылку для мультикастинга
    /// </summary>
    public void AddReference()
    {
        Interlocked.Increment(ref mReferenceCount);
    }
    
    /// <summary>
    /// Уменьшает счетчик ссылок и освобождает память если нужно
    /// </summary>
    public void ReleaseReference()
    {
        if (Interlocked.Decrement(ref mReferenceCount) <= 0)
        {
            mPooledMemory?.Dispose();
        }
    }
    
    /// <summary>
    /// Очищает ресурсы
    /// </summary>
    public void Dispose()
    {
        ReleaseReference();
    }
}

/// <summary>
/// Интерфейс для объектов которые можно вернуть в пул
/// </summary>
public interface IPooledObject
{
    void AddReference();
    void ReleaseReference();
}