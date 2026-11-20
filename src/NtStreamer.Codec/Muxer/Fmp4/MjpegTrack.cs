namespace NtStreamer.Codec.Muxer.Fmp4;

public sealed class MjpegTrack
{
    private bool _dimensionsParsed;
    public ushort Width { get; private set; }
    public ushort Height { get; private set; }

    public MjpegTrack(ushort width, ushort height, uint timescale, int sampleDuration)
    {
        Width = width;
        Height = height;
        _dimensionsParsed = width > 0 && height > 0;
    }

    public void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        if (!_dimensionsParsed && TryParseJpegDimensions(sample, out var width, out var height))
        {
            Width = width;
            Height = height;
            _dimensionsParsed = true;
        }
        output = sample;
        isRandomAccessPoint = true;
    }

    private static bool TryParseJpegDimensions(ReadOnlySpan<byte> data, out ushort width, out ushort height)
    {
        width = height = 0;
        if (data.Length < 2 || data[0] != 0xff || data[1] != 0xd8)
            return false;
        for (var offset = 2; offset + 9 < data.Length;)
        {
            if (data[offset] != 0xff) { offset++; continue; }
            var marker = data[offset + 1];
            if (marker is 0xc0 or 0xc1 or 0xc2)
            {
                height = (ushort)((data[offset + 5] << 8) | data[offset + 6]);
                width = (ushort)((data[offset + 7] << 8) | data[offset + 8]);
                return width > 0 && height > 0;
            }
            if (offset + 3 >= data.Length) break;
            offset += 2 + (data[offset + 2] << 8) + data[offset + 3];
        }
        return false;
    }
}
