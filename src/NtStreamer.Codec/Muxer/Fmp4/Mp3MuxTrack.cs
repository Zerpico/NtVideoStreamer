using SharpISOBMFF;
using SharpMP4.Tracks;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// MP3 (MPEG audio layer III) sample entry для fMP4: "mp4a" с esds descriptor (OTI 0x6B,
/// streamType audio, без DecSpecificInfo) - точь-в-точь как пишет movenc FFmpeg. MSE-поддержка
/// mp4a.6B только в свежем Chromium (Firefox/Safari отклоняют), поэтому Fmp4MuxerFactory не
/// объявляет MP3 для web; трек остаётся для файлов/архива. Timescale = частота сэмплирования,
/// фрейм - 1152 сэмпла (MPEG-1 L3) или 576 (MPEG-2 L3)
/// </summary>
public sealed class Mp3MuxTrack : TrackBase
{
    private const byte Mp3ObjectTypeIndication = 0x6B;
    private const byte AudioStreamType = 5;

    public byte ChannelCount { get; }
    public uint SamplingRate { get; }

    public override string HandlerName => "SoundHandler";
    public override string HandlerType => "soun";
    public override string Language { get; set; } = "und";

    public Mp3MuxTrack(byte channelCount, uint samplingRate)
    {
        ChannelCount = channelCount;
        SamplingRate = samplingRate;
        Timescale = samplingRate;
        // MPEG-1 layer III frame = 1152 samples; MPEG-2/LSF layer III = 576.
        DefaultSampleDuration = samplingRate > 24000 ? 1152 : 576;
        CompatibleBrand = "isom";
    }

    public override void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        isRandomAccessPoint = true; // audio: implied
        output = sample;           // MPEG audio frames are self-delimiting, no ADTS-like wrapper on mp4
    }

    public override Box CreateSampleEntryBox()
    {
        // Standard "mp4a"/AudioSampleEntry (v0) + esds (OTI 0x6B), matching FFmpeg's movenc.
        var audioSampleEntry = new AudioSampleEntry(IsoStream.FromFourCC("mp4a"))
        {
            Children = new List<Box>(),
            Channelcount = ChannelCount,
            Samplerate = SamplingRate << 16,
            DataReferenceIndex = 1,
            Samplesize = 16,
            ReservedSampleEntry = new byte[6],
        };

        var esds = new ESDBox();
        esds.SetParent(audioSampleEntry);
        audioSampleEntry.Children.Add(esds);

        var descriptor = new ES_Descriptor { Children = new List<Descriptor>() };
        esds._ES = descriptor;
        descriptor.ESID = (ushort)TrackID;

        var decoderConfig = new DecoderConfigDescriptor { Children = new List<Descriptor>() };
        decoderConfig.SetParent(descriptor);
        descriptor.Children.Add(decoderConfig);
        decoderConfig.ObjectTypeIndication = Mp3ObjectTypeIndication;
        decoderConfig.StreamType = AudioStreamType;
        decoderConfig.BufferSizeDB = 0;
        decoderConfig.MaxBitrate = 0;
        decoderConfig.AvgBitrate = 0;

        var slConfig = new SLConfigDescriptor
        {
            Predefined = 2,
            Ocr = [],
            UseTimeStampsFlag = true,
        };
        slConfig.SetParent(descriptor);
        descriptor.Children.Add(slConfig);

        return audioSampleEntry;
    }

    public override void FillTkhdBox(TrackHeaderBox tkhd)
    {
        tkhd.Volume = 256;
    }

    public override ITrack Clone() => new Mp3MuxTrack(ChannelCount, SamplingRate);
}
