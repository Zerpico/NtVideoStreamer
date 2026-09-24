namespace NtStreamer.Telemetry.Gpu;

/// <summary>
/// Логический движок GPU. Вендор-нейтральный набор, к которому нормализуются
/// платформенные типы движков (PDH engtype_* на Windows, drm-engine-* на Linux).
/// </summary>
public enum GpuEngine
{
    // 3D / графика общего назначения.
    General,

    // Аппаратный энкодер (NVENC / VCE / QSV).
    Encode,

    // Аппаратный декодер (NVDEC / UVD / QSV).
    Decode,

    // Копирование/перенос (DMA).
    Copy,

    // Вычисления общего назначения (DirectCompute).
    Compute,

    // Видео-обработка (scaling, deinterlacing).
    VideoProcessing,
}
