namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// MPEG-2 video track (mp4v-es, ISO/IEC 14496-2 registration: objectTypeIndication 0x61,
/// Main Profile). The sequence/sequence-extension headers of the first access unit become
/// the esds DecSpecificInfo and stay in-band; GOP headers mark random access points.
/// </summary>
public sealed class Mpeg2Track : MpegVideoTrackBase
{
    /// <summary> MPEG-2 Main Profile @ Main Level (same value FFmpeg's movenc writes). </summary>
    private const byte Mp2vMainOti = 0x61;

    private const byte PictureStartCode = 0x00;
    private const byte SequenceStartCode = 0xB3;

    public Mpeg2Track(ushort width, ushort height, uint timescale, int sampleDuration)
        : base(Mp2vMainOti, width, height, timescale, sampleDuration)
    {
    }

    protected override bool TryExtractConfig(byte[] accessUnit)
    {
        // Sequence headers may arrive as a leading unit of their own (encoders emit
        // B3/B8 before the first picture), so parse dimensions from the header whenever
        // it is present, but only mark config extraction complete once a picture follows.
        if (Width == 0 || Height == 0)
            TryParseDimensions(accessUnit);

        var pictureAt = FindStartCode(accessUnit, PictureStartCode);
        if (pictureAt < 0)
            return false; // headers-only unit so far, wait for the first picture

        if (pictureAt > 0)
            DecoderSpecificInfo = accessUnit[..pictureAt];

        return true;
    }

    protected override bool IsRandomAccessUnit(byte[] accessUnit)
    {
        // A new sequence header opens a self-contained GOP; an I-picture restarts decoding.
        if (FindStartCode(accessUnit, SequenceStartCode) >= 0)
            return true;

        var pictureAt = FindStartCode(accessUnit, PictureStartCode);
        if (pictureAt < 0 || pictureAt + 6 >= accessUnit.Length)
            return false;

        // picture_coding_type: 3 bits after the 10-bit temporal_reference
        // (8 bits in byte+4, 2 bits in byte+5) — 1 = intra.
        var codingType = (accessUnit[pictureAt + 5] >> 3) & 0x07;
        return codingType == 1;
    }

    private void TryParseDimensions(byte[] data)
    {
        var seqAt = FindStartCode(data, SequenceStartCode);
        if (seqAt < 0 || seqAt + 7 >= data.Length)
            return;

        // horizontal_size_value(12) | vertical_size_value(12)
        var width = (data[seqAt + 4] << 4) | (data[seqAt + 5] >> 4);
        var height = ((data[seqAt + 5] & 0x0F) << 8) | data[seqAt + 6];
        if (width is > 0 and <= ushort.MaxValue && height is > 0 and <= ushort.MaxValue)
        {
            Width = (ushort)width;
            Height = (ushort)height;
        }
    }

    public override SharpMP4.Tracks.ITrack Clone() =>
        new Mpeg2Track(Width, Height, Timescale, DefaultSampleDuration);
}
