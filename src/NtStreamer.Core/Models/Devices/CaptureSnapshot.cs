namespace NtStreamer.Core.Models.Devices;

/// <summary> Режим для снимка; все поля null - текущий режим устройства </summary>
public sealed record VideoModeRequest(int? Width = null, int? Height = null, VideoFormat? Format = null)
{
    public static readonly VideoModeRequest Auto = new();

    public bool IsAuto => Width is null && Height is null && Format is null;
}

/// <summary> Кадр от драйвера как есть </summary>
/// <param name="Stride">Шаг строк в байтах: 0 - без выравнивания, отрицательный - кадр снизу вверх</param>
public sealed record CapturedFrame(int Width, int Height, VideoFormat Format, int Stride, byte[] Data);

public sealed record DeviceSnapshot(byte[] Jpeg, int Width, int Height, TimeSpan Age);
