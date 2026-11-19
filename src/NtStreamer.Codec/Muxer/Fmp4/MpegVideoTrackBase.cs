namespace NtStreamer.Codec.Muxer.Fmp4;

public abstract class MpegVideoTrackBase
{
    public ushort Width { get; protected set; }
    public ushort Height { get; protected set; }
    public byte[]? DecoderSpecificInfo { get; protected set; }

    protected MpegVideoTrackBase(ushort width, ushort height)
    {
        Width = width;
        Height = height;
    }

    public abstract void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint);

    protected static int FindStartCode(ReadOnlySpan<byte> data, byte code, int from = 0)
    {
        for (var i = from; i + 3 < data.Length; i++)
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1 && data[i + 3] == code)
                return i;
        return -1;
    }
}
