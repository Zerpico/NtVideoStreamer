using SharpISOBMFF;
using SharpMP4.Tracks;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// Opus sample entry for fragmented MP4 ("Encapsulation of Opus in ISOBMFF" v0.6.8):
/// standard "Opus"/AudioSampleEntry (v0) + mandatory "dOps" (OpusSpecificBox).
/// A stand-in for SharpMP4's OpusTrack whose CreateSampleEntryBox forgets to initialize
/// AudioSampleEntry.Children and throws NRE when serialized.
/// Timescale is fixed at 48 kHz; a default frame is 960 samples (20 ms).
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
        // OpusSampleEntry extends AudioSampleEntry (v0) — NOT the QuickTime v1 layout.
        // §4.3.1: samplerate field shall be 48000<<16 (we previously wrote 8000<<16, which
        // browsers reject, detaching the SourceBuffer on append).
        var audioSampleEntry = new OpusSampleEntry
        {
            Children = new List<Box>(),
            Channelcount = ChannelCount,
            Samplerate = OpusTimescale << 16,
            DataReferenceIndex = 1,
            Samplesize = 16,
            ReservedSampleEntry = new byte[6],
        };

        var dOps = new OpusSpecificBox();
        dOps.SetParent(audioSampleEntry);
        audioSampleEntry.Children.Add(dOps);

        dOps._Version = 0;
        dOps._OutputChannelCount = ChannelCount;
        dOps._PreSkip = PreSkip;
        dOps._InputSampleRate = OpusTimescale;
        dOps._OutputGain = OutputGain;
        // Channel mapping family 0: mapping is implied (mono/stereo), there is NO mapping
        // table on the wire (§4.3.2 / RFC 7845 §5.1.1). Writing one produces an invalid
        // OpusHead, which makes the browser detach the SourceBuffer on append.
        dOps._ChannelMappingFamily = 0;

        return audioSampleEntry;
    }

    public override void FillTkhdBox(TrackHeaderBox tkhd)
    {
        tkhd.Volume = 256;
    }

    public override ITrack Clone() => new OpusMuxTrack(ChannelCount) { PreSkip = PreSkip, OutputGain = OutputGain };
}
