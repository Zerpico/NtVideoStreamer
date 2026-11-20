using NtStreamer.Codec.Bitstream;

namespace NtStreamer.Codec.Muxer.Fmp4;

public sealed class Vp9Track
{
    private bool _configParsed;
    public ushort Width { get; private set; }
    public ushort Height { get; private set; }
    public byte Profile { get; private set; }
    public byte BitDepth { get; private set; } = 8;
    public byte ChromaSubsampling { get; private set; }
    public bool VideoFullRangeFlag { get; private set; }

    public Vp9Track(ushort width, ushort height, uint timescale, int sampleDuration)
    {
        Width = width;
        Height = height;
        _configParsed = width > 0 && height > 0;
    }

    public void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        isRandomAccessPoint = sample.Length >= 4 && sample[1] == 0x49 && sample[2] == 0x83 && sample[3] == 0x42;
        if (!_configParsed && isRandomAccessPoint)
        {
            try
            {
                var br = new MsbBitReader(sample);
                br.Read(2);
                Profile = (byte)(br.ReadBit() | (br.ReadBit() << 1));
                br.Read(28);
                BitDepth = Profile >= 2 ? (byte)(br.ReadBit() == 1 ? 12 : 10) : (byte)8;
                var colorSpace = br.Read(3);
                if (colorSpace != 7)
                {
                    VideoFullRangeFlag = br.ReadBit() == 1;
                    if (Profile is 1 or 3)
                        ChromaSubsampling = (byte)(3 - br.Read(2));
                }
                Width = checked((ushort)(br.Read(16) + 1));
                Height = checked((ushort)(br.Read(16) + 1));
                _configParsed = !br.HasError;
            }
            catch (Exception) { }
        }
        output = sample;
    }
}
