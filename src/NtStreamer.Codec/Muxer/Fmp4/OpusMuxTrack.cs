using SharpISOBMFF;
using SharpMP4.Tracks;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// Opus sample entry for fragmented MP4 (RFC 7587 / "opus in ISOBMFF"): "Opus" entry +
/// "dOps" (OpusSpecificBox). A stand-in for SharpMP4's OpusTrack whose CreateSampleEntryBox
/// forgets to initialize AudioSampleEntry.Children and throws NRE when serialized.
/// Timescale is fixed at 48 kHz per the spec; a default frame is 960 samples (20 ms).
/// </summary>
public sealed class OpusMuxTrack : TrackBase
{
    public const int OpusSampleSize = 960;
    private const uint OpusTimescale = 48000;

    public byte ChannelCount { get; }
    public ushort PreSkip { get; init; } = 3840;
    public short OutputGain { get; init; }

    public override string HandlerName => "SoundHandler";
    public override string HandlerType => "soun";
    public override string Language { get; set; } = "und";

    public OpusMuxTrack(byte channelCount)
    {
        ChannelCount = Math.Max((byte)1, channelCount);
        Timescale = OpusTimescale;
        DefaultSampleDuration = OpusSampleSize;
        CompatibleBrand = "isom";
    }

    public override void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        isRandomAccessPoint = true;
        output = sample;
    }

    public override Box CreateSampleEntryBox()
    {
        var audioSampleEntry = new AudioSampleEntryV1(IsoStream.FromFourCC("Opus"))
        {
            Children = new List<Box>(),
            Channelcount = ChannelCount,
            // RFC 7587 §2: the sample entry sample rate field must be 8000 while timescale is 48000.
            Samplerate = 8000 << 16,
            DataReferenceIndex = 1,
            Samplesize = 16,
            ReservedSampleEntry = new byte[6],
            Reserved = new ushort[3],
        };

        var dOps = new OpusSpecificBox();
        dOps.SetParent(audioSampleEntry);
        audioSampleEntry.Children.Add(dOps);

        dOps._Version = 0;
        dOps._OutputChannelCount = ChannelCount;
        dOps._PreSkip = PreSkip;
        dOps._InputSampleRate = OpusTimescale;
        dOps._OutputGain = OutputGain;
        dOps._ChannelMappingFamily = 0;
        dOps._ChannelMappingTable = new ChannelMappingTable(ChannelCount)
        {
            _StreamCount = 1,
            _CoupledCount = (byte)(ChannelCount >= 2 ? 1 : 0),
            _ChannelMapping = ChannelCount >= 2 ? new byte[] { 0, 1 } : new byte[] { 0 },
        };

        return audioSampleEntry;
    }

    public override void FillTkhdBox(TrackHeaderBox tkhd)
    {
        tkhd.Volume = 256;
    }

    public override ITrack Clone() => new OpusMuxTrack(ChannelCount) { PreSkip = PreSkip, OutputGain = OutputGain };
}
