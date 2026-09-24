namespace NtStreamer.Telemetry.Gpu;

/// <summary>
/// Логический движок GPU. Вендор-нейтральный набор, к которому нормализуются
/// платформенные типы движков (PDH engtype_* на Windows, drm-engine-* на Linux).
/// </summary>
public enum GpuEngine
{
    /// <summary>3D / графика общего назначения.</summary>
    General,

    /// <summary>Аппаратный энкодер (NVENC / VCE / QSV).</summary>
    Encode,

    /// <summary>Аппаратный декодер (NVDEC / UVD / QSV).</summary>
    Decode,

    /// <summary>Копирование/перенос (DMA).</summary>
    Copy,

    /// <summary>Вычисления общего назначения (DirectCompute).</summary>
    Compute,

    /// <summary>Видео-обработка (scaling, deinterlacing).</summary>
    VideoProcessing,
}
