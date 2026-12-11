namespace NtStreamer.Core.Models.Devices;

/// <summary>
/// Частота кадров дробью, как её отдаёт драйвер (30000/1001 и т.п.).
/// </summary>
public readonly record struct FrameRate(int Numerator, int Denominator)
{
    public double Value => Denominator == 0 ? 0 : (double)Numerator / Denominator;
}

/// <summary>
/// Сырые кадры нельзя стримить без перекодирования; сжатые можно отдать как есть.
/// </summary>
public enum VideoFormatKind
{
    Raw,
    Compressed,
}

/// <summary>
/// Формат кадра устройства: сырые кадры (<see cref="PixelFormat"/>) или сжатый поток (<see cref="Codec"/>).
/// </summary>
public readonly record struct VideoFormat
{
    private VideoFormat(FramePixelFormat? pixelFormat, CodecType? codec)
    {
        PixelFormat = pixelFormat;
        Codec = codec;
    }

    public FramePixelFormat? PixelFormat { get; }

    public CodecType? Codec { get; }

    public VideoFormatKind Kind => Codec is null ? VideoFormatKind.Raw : VideoFormatKind.Compressed;

    public static VideoFormat Raw(FramePixelFormat pixelFormat) => new(pixelFormat, null);

    public static VideoFormat Compressed(CodecType codec) => new(null, codec);

    public override string ToString() => Codec?.ToString() ?? PixelFormat?.ToString() ?? "?";
}

/// <summary>
/// Видеорежим устройства: размер и формат кадра и все частоты, доступные в этом режиме.
/// </summary>
/// <param name="FrameRates">Частоты по убыванию</param>
public sealed record VideoCapability(
    int Width,
    int Height,
    VideoFormat Format,
    IReadOnlyList<FrameRate> FrameRates);

/// <summary>
/// Аудиорежим устройства.
/// </summary>
/// <param name="Codec">Формат сэмплов как PCM-кодек: <c>PCM_F32LE</c>, <c>PCM_S16LE</c>, ...</param>
public sealed record AudioCapability(SampleRate SampleRate, int Channels, CodecType Codec);
