using FFmpeg.AutoGen;
using NtStreamer.Codec.Demuxer.FFmpegUtils;

namespace NtStreamer.Codec.Types;

/// <summary>
/// Managed-обёртка над AVFrame: общие поля для любого медиа. VideoFrame и AudioFrame
/// добавляют медиаспецифичные типобезопасные аксессоры. Оставлен конкретным, чтобы будущие
/// виды кадров (субтитры, data) не требовали отдельного подкласса
/// </summary>
internal unsafe class MediaFrame : UnsafeWrapper<AVFrame>
{
    public MediaFrame(AVFrame* pointer)
        : base(pointer)
    {
    }

    /// <summary> True, если кадр без данных (используется как сигнальный / drain) </summary>
    public bool IsFlush => IsDisposed
        || Pointer->data.Length == 0
        || (Pointer->data[0] == null && Pointer->data[1] == null && Pointer->data[2] == null && Pointer->data[3] == null);

    /// <summary> Presentation timestamp в собственных единицах кадра </summary>
    public long Pts
    {
        get => IsDisposed ? ffmpeg.AV_NOPTS_VALUE : Pointer->pts;
        set
        {
            if (!IsDisposed)
                Pointer->pts = value;
        }
    }

    /// <summary> Best-effort PTS, посчитанный декодером </summary>
    public long BestEffortTimestamp => IsDisposed ? ffmpeg.AV_NOPTS_VALUE : Pointer->best_effort_timestamp;

    /// <summary> Длительность кадра в его собственных единицах (0 = неизвестно) </summary>
    public long Duration
    {
        get => IsDisposed ? 0 : Pointer->duration;
        set
        {
            if (!IsDisposed)
                Pointer->duration = value;
        }
    }

    public static implicit operator AVFrame*(MediaFrame frame) => frame.Pointer;

    /// <summary>Пустой кадр для приёма вывода декодера/фильтра</summary>
    public static MediaFrame CreateFlushFrame() => new(ffmpeg.av_frame_alloc());

    /// <summary>Копирует метаданные кадра (timestamps, colorimetry и т.п.) из source</summary>
    public void CopyPropsFrom(MediaFrame source) => ffmpeg.av_frame_copy_props(Pointer, source.Pointer);

    /// <summary>Снимает ссылки на буферы, не освобождая структуру кадра</summary>
    public void Wipe() => ffmpeg.av_frame_unref(Pointer);

    protected override void OnDisposing()
    {
        var ptr = Pointer;
        if (ptr == null)
            return;

        ffmpeg.av_frame_free(&ptr);
        UpdatePointer(ptr);
    }
}
