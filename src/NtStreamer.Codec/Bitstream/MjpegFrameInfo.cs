namespace NtStreamer.Codec.Bitstream;

/// <summary>
/// Результат парсинга JPEG-заголовка для RTP/JPEG (RFC 2435).
/// </summary>
public sealed class MjpegFrameInfo
{
    public MjpegFrameInfo(
        byte rtpType,
        byte widthInBlocks,
        byte heightInBlocks,
        ushort restartInterval,
        IReadOnlyList<byte[]> quantizationTables,
        int scanOffset,
        int scanDataLength)
    {
        RtpType = rtpType;
        WidthInBlocks = widthInBlocks;
        HeightInBlocks = heightInBlocks;
        RestartInterval = restartInterval;
        QuantizationTables = quantizationTables;
        ScanOffset = scanOffset;
        ScanDataLength = scanDataLength;
    }

    /// <summary>Type field для RTP/JPEG main header (включая бит 0x40 для DRI).</summary>
    public byte RtpType { get; }

    public byte WidthInBlocks { get; }
    public byte HeightInBlocks { get; }
    public ushort RestartInterval { get; }

    /// <summary>Q-tables в порядке следования в JPEG-потоке (как в C++ ZLMediaKit).</summary>
    public IReadOnlyList<byte[]> QuantizationTables { get; }

    /// <summary>Смещение начала scan data внутри access unit.</summary>
    public int ScanOffset { get; }

    /// <summary>Длина scan data без EOI маркера.</summary>
    public int ScanDataLength { get; }

    public int PixelWidth => WidthInBlocks * 8;
    public int PixelHeight => HeightInBlocks * 8;

    public bool HasSameCodecConfig(MjpegFrameInfo? other)
    {
        if (other is null)
            return false;
        if (RtpType != other.RtpType ||
            WidthInBlocks != other.WidthInBlocks ||
            HeightInBlocks != other.HeightInBlocks ||
            RestartInterval != other.RestartInterval)
            return false;

        if (QuantizationTables.Count != other.QuantizationTables.Count)
            return false;

        for (int i = 0; i < QuantizationTables.Count; i++)
        {
            if (!((ReadOnlySpan<byte>)QuantizationTables[i]).SequenceEqual(other.QuantizationTables[i]))
                return false;
        }
        return true;
    }
}