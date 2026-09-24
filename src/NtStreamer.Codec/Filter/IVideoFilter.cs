using FFmpeg.AutoGen;
using NtStreamer.Codec.Types;

namespace NtStreamer.Codec.Filter;

/// <summary>
/// Стадия между декодером и энкодером: точка расширения под эффекты (hw-скейлер, оверлей).
/// Получает декодированный кадр (возможно, в GPU-памяти) и отдаёт 0+ кадров. Фильтр можно
/// посадить на то же устройство, что декодер/энкодер, чтобы избежать cross-device копий.
/// </summary>
internal interface IVideoFilter : IDisposable
{
    // Hardware-устройство фильтра, либо NONE для software.
    AVHWDeviceType DeviceType { get; }

    /// <summary>
    /// Инициализирует (или переинициализирует) фильтр под форму входного кадра. Зовётся при
    /// смене геометрии/формата/устройства.
    /// </summary>
    void Configure(int width, int height, AVPixelFormat format, BufferRefWrapper? hwFramesCtx);

    /// <summary>
    /// Обрабатывает декодированный кадр. Владение frame остаётся у вызывающего; возвращённые кадры
    /// тоже его и должны быть освобождены. Может вернуть пустой список (например, буферизующий фильтр).
    /// </summary>
    IReadOnlyList<MediaFrame> Process(MediaFrame frame, out bool failed);
}
