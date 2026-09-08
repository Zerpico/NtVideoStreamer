namespace NtStreamer.Codec.Muxer.Webm.Ebml;

/// <summary>
/// Идентификаторы EBML/Matroska элементов (ITU/Matroska spec, значения совпадают с
/// libmkv из ZLMediaKit). ID хранятся как есть (VINT-маркер уже вшит в константу) и
/// пишутся big-endian «как число».
/// </summary>
internal static class MatroskaIds
{
    // ── EBML header ──
    public const uint EbmlHeader = 0x1A45DFA3;
    public const uint EbmlVersion = 0x4286;
    public const uint EbmlReadVersion = 0x42F7;
    public const uint EbmlMaxIdLength = 0x42F2;
    public const uint EbmlMaxSizeLength = 0x42F3;
    public const uint DocType = 0x4282;
    public const uint DocTypeVersion = 0x4287;
    public const uint DocTypeReadVersion = 0x4285;

    // ── Segment ──
    public const uint Segment = 0x18538067;

    // ── Info ──
    public const uint Info = 0x1549A966;
    public const uint TimecodeScale = 0x2AD7B1;
    public const uint MuxingApp = 0x4D80;
    public const uint WritingApp = 0x5741;
    public const uint SegmentUid = 0x73A4;
    public const uint Duration = 0x4489;

    // ── Tracks ──
    public const uint Tracks = 0x1654AE6B;
    public const uint TrackEntry = 0xAE;
    public const uint TrackNumber = 0xD7;
    public const uint TrackUid = 0x73C5;
    public const uint TrackType = 0x83;
    public const uint CodecId = 0x86;
    public const uint CodecPrivate = 0x63A2;
    public const uint FlagLacing = 0x9C;
    public const uint DefaultDuration = 0x23E383;

    // ── Video ──
    public const uint Video = 0xE0;
    public const uint PixelWidth = 0xB0;
    public const uint PixelHeight = 0xBA;

    // ── Audio ──
    public const uint Audio = 0xE1;
    public const uint Channels = 0x9F;
    public const uint SamplingFrequency = 0xB5;
    public const uint BitDepth = 0x6264;
    public const uint SeekPreRoll = 0x56BB;
    public const uint CodecDelay = 0x56AA;

    // ── Cluster ──
    public const uint Cluster = 0x1F43B675;
    public const uint Timestamp = 0xE7;
    public const uint SimpleBlock = 0xA3;

    // TrackType values.
    public const byte TrackTypeVideo = 1;
    public const byte TrackTypeAudio = 2;

    // Matroska CodecID strings.
    public const string CodecVp8 = "V_VP8";
    public const string CodecVp9 = "V_VP9";
    public const string CodecAv1 = "V_AV1";
    public const string CodecOpus = "A_OPUS";
    public const string CodecVorbis = "A_VORBIS";
}
