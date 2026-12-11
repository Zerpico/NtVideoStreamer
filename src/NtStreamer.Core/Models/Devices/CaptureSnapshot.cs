namespace NtStreamer.Core.Models.Devices;

/// <summary> Запрошенный режим камеры; незаданные поля выбор не ограничивают </summary>
/// <param name="Fps">Частота кадров; сравнивается с точностью 0.01 (29.97 = 30000/1001)</param>
public sealed record VideoModeRequest(int? Width = null, int? Height = null, VideoFormat? Format = null, double? Fps = null)
{
    public static readonly VideoModeRequest Auto = new();

    private static readonly CodecType[] PassthroughCodecs = [CodecType.H264, CodecType.HEVC, CodecType.MJPEG];

    public VideoModeRequest? SelectPassthrough(IReadOnlyList<VideoCapability> modes)
    {
        var best = modes.Where(c => Matches(c) && c.FrameRates.Count > 0
                                    && c.Format.Codec is { } codec && PassthroughCodecs.Contains(codec))
            .OrderByDescending(c => (long)c.Width * c.Height)
            .ThenByDescending(c => Fps ?? c.FrameRates[0].Value)
            .ThenBy(c => Array.IndexOf(PassthroughCodecs, c.Format.Codec!.Value))
            .FirstOrDefault();
        return best is null ? null : new(best.Width, best.Height, best.Format, Fps ?? best.FrameRates[0].Value);
    }

    public bool IsAuto => Width is null && Height is null && Format is null && Fps is null;

    /// <summary> Режим устройства подходит: все заданные поля совпадают </summary>
    public bool Matches(VideoCapability mode) =>
        (Width is null || mode.Width == Width)
        && (Height is null || mode.Height == Height)
        && (Format is null || mode.Format == Format)
        && (Fps is not { } fps || mode.FrameRates.Any(r => Math.Abs(r.Value - fps) < 0.01));

    public override string ToString() =>
        $"{Width?.ToString() ?? "*"}x{Height?.ToString() ?? "*"} {Format?.ToString() ?? "*"} {Fps?.ToString("0.##") ?? "*"} fps";
}

/// <summary> Кадр от драйвера как есть </summary>
/// <param name="Stride">Шаг строк в байтах: 0 - без выравнивания, отрицательный - кадр снизу вверх</param>
/// <param name="Timestamp">Метка времени драйвера</param>
/// <param name="IsKey">Ключевой кадр; у сырых кадров и MJPEG - всегда</param>
public sealed record CapturedFrame(
    int Width, int Height, VideoFormat Format, int Stride, byte[] Data,
    TimeSpan Timestamp = default, bool IsKey = true)
{
    // True only when Timestamp is on the Linux CLOCK_MONOTONIC timeline.
    public bool IsMonotonicTimestamp { get; init; }
}

/// <summary> Кусок interleaved PCM от драйвера как есть </summary>
public sealed record CapturedAudio(AudioCapability Format, byte[] Data, TimeSpan Timestamp)
{
    public bool IsMonotonicTimestamp { get; init; }
}

public sealed record DeviceSnapshot(byte[] Jpeg, int Width, int Height, TimeSpan Age);
