namespace NtStreamer.Core.Models.Devices;

/// <summary> Запрошенный режим камеры; незаданные поля выбор не ограничивают </summary>
/// <param name="Fps">Частота кадров; сравнивается с точностью 0.01 (29.97 = 30000/1001)</param>
public sealed record VideoModeRequest(int? Width = null, int? Height = null, VideoFormat? Format = null, double? Fps = null)
{
    public static readonly VideoModeRequest Auto = new();

    public bool IsAuto => Width is null && Height is null && Format is null && Fps is null;

    public override string ToString() =>
        $"{Width?.ToString() ?? "*"}x{Height?.ToString() ?? "*"} {Format?.ToString() ?? "*"} {Fps?.ToString("0.##") ?? "*"} fps";
}

/// <summary> Кадр от драйвера как есть </summary>
/// <param name="Stride">Шаг строк в байтах: 0 - без выравнивания, отрицательный - кадр снизу вверх</param>
/// <param name="Timestamp">Метка времени драйвера</param>
/// <param name="IsKey">Ключевой кадр; у сырых кадров и MJPEG - всегда</param>
public sealed record CapturedFrame(
    int Width, int Height, VideoFormat Format, int Stride, byte[] Data,
    TimeSpan Timestamp = default, bool IsKey = true);

/// <summary> Кусок interleaved PCM от драйвера как есть </summary>
public sealed record CapturedAudio(AudioCapability Format, byte[] Data, TimeSpan Timestamp);

public sealed record DeviceSnapshot(byte[] Jpeg, int Width, int Height, TimeSpan Age);
