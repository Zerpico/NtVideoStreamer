namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// MPEG-4 Part 2 video track (mp4v-es, objectTypeIndication 0x20 = Simple Visual Profile, как
/// пишет movenc FFmpeg). Конфиг-заголовки (VOS/VOL, user data) вырезаются из сэмплов и один раз
/// публикуются в esds DecSpecificInfo - иначе строгий mp4v-декодер ругается "header damaged".
/// VOP (возможно, с повторными VOL) отмечает random access, если начинается с I-VOP или несёт VOL
/// </summary>
public sealed class Mpeg4Track : MpegVideoTrackBase
{
    // ISO/IEC 14496-2 Simple Visual Profile (значение, которое пишет FFmpeg)
    private const byte Mp4vSimpleOti = 0x20;

    private const byte VopStartCode = 0xB6;
    private const byte VolStartCode = 0xB0;

    private System.IO.MemoryStream? _configBuffer;
    private bool _firstVopSeen;

    public Mpeg4Track(ushort width, ushort height, uint timescale, int sampleDuration)
        : base(Mp4vSimpleOti, width, height, timescale, sampleDuration)
    {
    }

    protected override bool TryExtractConfig(byte[] accessUnit) => true; // handled in ProcessSample

    protected override bool IsRandomAccessUnit(byte[] accessUnit)
    {
        // A re-declared VOL restarts the decoder configuration; otherwise the first VOP's
        // 2-bit vop_coding_type (0 = intra) decides.
        if (FindStartCode(accessUnit, VolStartCode) >= 0)
            return true;

        var vopAt = FindStartCode(accessUnit, VopStartCode);
        if (vopAt < 0 || vopAt + 5 >= accessUnit.Length)
            return false;

        var codingType = (accessUnit[vopAt + 4] >> 6) & 0x03;
        return codingType == 0;
    }

    public override void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        isRandomAccessPoint = IsRandomAccessUnit(sample);

        var vopAt = FindStartCode(sample, VopStartCode);

        if (!_firstVopSeen)
        {
            if (vopAt < 0)
            {
                // Leading configuration unit (VOS/VOL/user data): publish it as esds dsi only.
                AppendConfig(sample, sample.Length);
                output = null!;
                return;
            }

            if (vopAt > 0)
                AppendConfig(sample, vopAt);

            _firstVopSeen = true;
            DecoderSpecificInfo = _configBuffer?.ToArray();
        }

        // Samples stay intact as the encoder emits them (in-band VOL at GOP boundaries is
        // handled by every mp4v decoder - stripping it desyncs vop_time_increment state)
        output = sample;
    }

    private void AppendConfig(byte[] data, int length)
    {
        _configBuffer ??= new System.IO.MemoryStream();
        _configBuffer.Write(data, 0, length);
    }

    public override SharpMP4.Tracks.ITrack Clone() =>
        new Mpeg4Track(Width, Height, Timescale, DefaultSampleDuration);
}
