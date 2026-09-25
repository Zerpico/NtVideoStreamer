using SharpISOBMFF;
using SharpMP4.Tracks;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// Общая реализация MPEG video-треков в mp4v-es (sample entry "mp4v" + esds descriptor), как
/// пишут FFmpeg и libmov из ZLMediaKit. Конфиг-заголовки первого access unit (sequence headers
/// для MPEG-2, VOL для MPEG-4 Part 2) уходят в esds DecSpecificInfo, но остаются и in-band -
/// так их понимают FFmpeg/VLC. Для браузеров через MSE эти кодеки недоступны, только архив
/// </summary>
public abstract class MpegVideoTrackBase : TrackBase
{
    // streamType для visual streams (ISO/IEC 14496-1).
    private const byte VisualStreamType = 4;

    private readonly byte _objectTypeIndication;
    private bool _configParsed;

    public ushort Width { get; protected set; }
    public ushort Height { get; protected set; }

    // Elementary-stream header bytes, публикуемые как esds DecSpecificInfo
    protected byte[]? DecoderSpecificInfo { get; set; }

    protected MpegVideoTrackBase(byte objectTypeIndication, ushort width, ushort height, uint timescale, int sampleDuration)
    {
        _objectTypeIndication = objectTypeIndication;
        Width = width;
        Height = height;
        Timescale = timescale;
        DefaultSampleDuration = sampleDuration;
        CompatibleBrand = "mp42";
    }

    public override string HandlerName => "VideoHandler";
    public override string HandlerType => "vide";
    public override string Language { get; set; } = "und";

    /// <summary>
    /// Вытаскивает in-band конфиг-заголовки из accessUnit. true - поток классифицирован
    /// (в юните может вовсе не быть заголовков), false - повторить на следующем access unit
    /// </summary>
    protected abstract bool TryExtractConfig(byte[] accessUnit);

    /// <summary>True, если access unit может перезапустить декодирование (I-picture / closed GOP)</summary>
    protected abstract bool IsRandomAccessUnit(byte[] accessUnit);

    public override void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        isRandomAccessPoint = sample.Length > 0 && IsRandomAccessUnit(sample);

        if (!_configParsed && sample.Length > 4)
            _configParsed = TryExtractConfig(sample);

        output = sample;
    }

    public override Box CreateSampleEntryBox()
    {
        var visualSampleEntry = new VisualSampleEntry(IsoStream.FromFourCC("mp4v"))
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
            // Compressorname is a 32-byte field (Pascal string); like the other tracks in
            // this project we leave it blank. BinaryUTF8String.GetBytes of a short literal
            // would return <32 bytes and overflow the fixed-width VisualSampleEntry writer.
            Compressorname = new byte[32]
        };

        var esds = new ESDBox();
        esds.SetParent(visualSampleEntry);
        visualSampleEntry.Children.Add(esds);

        var descriptor = new ES_Descriptor { Children = new List<Descriptor>() };
        esds._ES = descriptor;
        descriptor.ESID = (ushort)TrackID;

        var decoderConfig = new DecoderConfigDescriptor { Children = new List<Descriptor>() };
        decoderConfig.SetParent(descriptor);
        descriptor.Children.Add(decoderConfig);
        decoderConfig.ObjectTypeIndication = _objectTypeIndication;
        decoderConfig.StreamType = VisualStreamType;
        decoderConfig.BufferSizeDB = 0;
        decoderConfig.MaxBitrate = 0;
        decoderConfig.AvgBitrate = 0;

        if (DecoderSpecificInfo is { Length: > 0 } dsi)
        {
            var specificInfo = new GenericDecoderSpecificInfo { Data = dsi };
            specificInfo.SetParent(decoderConfig);
            decoderConfig.Children.Add(specificInfo);
        }

        var slConfig = new SLConfigDescriptor
        {
            Predefined = 2,
            Ocr = [],
            UseTimeStampsFlag = true
        };
        slConfig.SetParent(descriptor);
        descriptor.Children.Add(slConfig);

        return visualSampleEntry;
    }

    public override void FillTkhdBox(TrackHeaderBox tkhd)
    {
        tkhd.Width = (uint)Width << 16;
        tkhd.Height = (uint)Height << 16;
    }

    /// <summary>Индекс первого 4-байтного start code 00 00 01 XX в юните, -1 если нет</summary>
    protected static int FindStartCode(byte[] data, byte code, int from = 0)
    {
        for (int i = from; i + 3 < data.Length; i++)
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1 && data[i + 3] == code)
                return i;
        return -1;
    }
}
