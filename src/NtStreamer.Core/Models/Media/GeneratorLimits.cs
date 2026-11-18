namespace NtStreamer.Core.Models;

/// <summary>
/// Границы параметров тестового генератора. Общие для валидации API и продьюсера:
/// размеры уходят в буфер YUV-кадра, FPS - в расчёт PTS.
/// </summary>
public static class GeneratorLimits
{
    public const int MinSide = 16;
    public const int MaxSide = 7680;
    public const int MinFps = 1;
    public const int MaxFps = 120;
}
