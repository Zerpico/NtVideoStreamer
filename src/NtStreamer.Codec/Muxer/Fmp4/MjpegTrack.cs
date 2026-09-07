using SharpISOBMFF;
using SharpMP4.Tracks;

namespace NtStreamer.Codec.Muxer.Fmp4;

public class MjpegTrack : TrackBase
{
    public const string BRAND = "mjpa";

    private bool _dimensionsParsed;

    public ushort Width { get; private set; }
    public ushort Height { get; private set; }

    public MjpegTrack(ushort width, ushort height, uint timescale, int sampleDuration) : base()
    {
        Width = width;
        Height = height;
        Timescale = timescale;
        DefaultSampleDuration = sampleDuration;
        CompatibleBrand = BRAND;
        _dimensionsParsed = (width > 0 && height > 0);
    }

    public override string HandlerName => "VideoHandler";
    public override string HandlerType => "vide";
    public override string Language { get; set; } = "und";

    public override Box CreateSampleEntryBox()
    {
        var visualSampleEntry = new VisualSampleEntry(IsoStream.FromFourCC(BRAND))
        {
            Children = new List<Box>(),
            ReservedSampleEntry = new byte[6],
            PreDefined0 = new uint[3],

            DataReferenceIndex = 1,
            Depth = 24,
            FrameCount = 1,
            Horizresolution = 72 << 16,
            Vertresolution = 72 << 16,

            Width = Width,
            Height = Height,
            Compressorname = BinaryUTF8String.GetBytes("\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0")
        };

        return visualSampleEntry;
    }

    public override void FillTkhdBox(TrackHeaderBox tkhd)
    {
        tkhd.Width = (uint)Width << 16;
        tkhd.Height = (uint)Height << 16;
    }

    public override void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        if (!_dimensionsParsed && sample.Length > 0)
        {
            if (TryParseJpegDimensions(sample, out var width, out var height))
            {
                Width = width;
                Height = height;
                _dimensionsParsed = true;
            }
            else
            {
                throw new InvalidOperationException("Failed to parse JPEG dimensions from sample. JPEG must contain SOF0, SOF1, or SOF2 marker.");
            }
        }

        output = sample;
        isRandomAccessPoint = true;
    }

    private static bool TryParseJpegDimensions(byte[] jpegData, out ushort width, out ushort height)
    {
        width = 0;
        height = 0;

        if (jpegData.Length < 2 || jpegData[0] != 0xFF || jpegData[1] != 0xD8)
            return false;

        int offset = 2;
        while (offset < jpegData.Length - 1)
        {
            if (jpegData[offset] != 0xFF)
            {
                offset++;
                continue;
            }

            byte marker = jpegData[offset + 1];

            if (marker == 0xC0 || marker == 0xC1 || marker == 0xC2)
            {
                if (offset + 9 >= jpegData.Length)
                    return false;

                height = (ushort)((jpegData[offset + 5] << 8) | jpegData[offset + 6]);
                width = (ushort)((jpegData[offset + 7] << 8) | jpegData[offset + 8]);
                return width > 0 && height > 0;
            }

            if (offset + 3 >= jpegData.Length)
                break;

            int sectionLength = (jpegData[offset + 2] << 8) | jpegData[offset + 3];
            offset += 2 + sectionLength;
        }

        return false;
    }

    public override ITrack Clone()
    {
        return new MjpegTrack(Width, Height, Timescale, DefaultSampleDuration);
    }
}
