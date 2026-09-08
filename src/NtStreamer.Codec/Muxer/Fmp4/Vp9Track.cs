using NtStreamer.Codec.Bitstream;
using SharpISOBMFF;
using SharpMP4.Tracks;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// VP9 track ("vp09" sample entry + "vpcC" configuration), per the Google
/// "VP9 in ISOBMFF" spec (https://www.webmproject.org/vp9/mp4/). Samples are raw
/// VP9 frames with no extra framing — the same layout ZLMediaKit's libmov ships.
/// The vpcC config (profile/bitDepth/chroma/range + geometry) is parsed from the
/// first key frame's uncompressed header, mirroring libflv's webm-vpx.c.
/// Chrome plays this codec in MSE/fMP4; it is also a valid archive container.
/// </summary>
public class Vp9Track : TrackBase
{
    public const string BRAND = "vp09";

    // VP9 levels are a resolution/fps matrix; 31 (1280x720p30 class) is what
    // libmov/ZLMediaKit write unconditionally and every player accepts.
    private const byte ConfigLevel = 31;

    private bool _configParsed;

    public ushort Width { get; private set; }
    public ushort Height { get; private set; }
    public byte Profile { get; private set; }
    public byte BitDepth { get; private set; } = 8;
    public byte ChromaSubsampling { get; private set; }
    public bool VideoFullRangeFlag { get; private set; }

    public Vp9Track(ushort width, ushort height, uint timescale, int sampleDuration) : base()
    {
        Width = width;
        Height = height;
        Timescale = timescale;
        DefaultSampleDuration = sampleDuration;
        CompatibleBrand = BRAND;
        _configParsed = width > 0 && height > 0;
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

        var vpcC = new VPCodecConfigurationBox
        {
            Version = 1, // same as libmov/ZLMediaKit
            Profile = Profile,
            Level = ConfigLevel,
            BitDepth = BitDepth,
            ChromaSubsampling = ChromaSubsampling,
            VideoFullRangeFlag = VideoFullRangeFlag,
            ColourPrimaries = 2,   // unspecified
            TransferCharacteristics = 2,
            MatrixCoefficients = 2,
            CodecInitializationData = 0
        };
        vpcC.SetParent(visualSampleEntry);
        visualSampleEntry.Children.Add(vpcC);

        return visualSampleEntry;
    }

    public override void FillTkhdBox(TrackHeaderBox tkhd)
    {
        tkhd.Width = (uint)Width << 16;
        tkhd.Height = (uint)Height << 16;
    }

    public override void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        isRandomAccessPoint = IsKeyFrame(sample);

        if (!_configParsed && isRandomAccessPoint && sample.Length >= 8)
            _configParsed = TryParseConfig(sample);

        output = sample;
    }

    /// <summary>
    /// A VP9 key frame carries the 24-bit frame_sync_code (0x49 0x83 0x42) right after
    /// the frame marker / show-existing / frame_type / profile / reserved bits.
    /// </summary>
    private static bool IsKeyFrame(byte[] sample)
    {
        return sample.Length >= 4 &&
            sample[1] == 0x49 && sample[2] == 0x83 && sample[3] == 0x42;
    }

    /// <summary>
    /// Bit-exact port of webm_vpx_codec_configuration_record_from_vp9() from
    /// ZLMediaKit's libflv (VP9 bitstream spec v0.6 §6.2 uncompressed header).
    /// </summary>
    private bool TryParseConfig(byte[] keyframe)
    {
        var br = new MsbBitReader(keyframe);

        br.Read(2);                                   // frame_marker
        Profile = (byte)(br.ReadBit() | (br.ReadBit() << 1));
        br.Read(4 + 24);                              // reserved + frame_sync_code

        BitDepth = Profile >= 2
            ? (byte)(br.ReadBit() == 1 ? 12 : 10)     // ten_or_twelve_bit
            : (byte)8;

        var colorSpace = br.Read(3);
        var chromaSubsampling = (byte)0;              // 4:2:0
        var fullRange = false;
        if (colorSpace != 7)                          // CS_RGB
        {
            fullRange = br.ReadBit() == 1;            // video_full_range_flag
            if (Profile == 1 || Profile == 3)         // profile-dependent chroma
            {
                chromaSubsampling = (byte)(3 - br.Read(2));
                br.ReadBit();                         // reserved_zero
            }
        }
        else if (Profile == 1 || Profile == 3)
        {
            br.ReadBit();
        }

        var width = br.Read(16) + 1;
        var height = br.Read(16) + 1;
        if (br.HasError || width is > ushort.MaxValue or <= 0 || height is > ushort.MaxValue or <= 0)
            return false;

        Width = (ushort)width;
        Height = (ushort)height;
        ChromaSubsampling = chromaSubsampling;
        VideoFullRangeFlag = fullRange;
        return true;
    }

    public override ITrack Clone()
    {
        return new Vp9Track(Width, Height, Timescale, DefaultSampleDuration);
    }
}
