namespace NtStreamer.Codec.Muxer.Fmp4;

public sealed class Mpeg4Track : MpegVideoTrackBase
{
    private readonly MemoryStream _configuration = new();
    private bool _firstVopSeen;

    public Mpeg4Track(ushort width, ushort height, uint timescale, int sampleDuration) : base(width, height) { }

    public override void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        var vop = FindStartCode(sample, 0xB6);
        isRandomAccessPoint = FindStartCode(sample, 0xB0) >= 0 || vop >= 0 && vop + 5 < sample.Length && (sample[vop + 4] >> 6) == 0;
        if (!_firstVopSeen)
        {
            if (vop < 0)
            {
                _configuration.Write(sample);
                output = null!;
                return;
            }
            if (vop > 0)
                _configuration.Write(sample, 0, vop);
            DecoderSpecificInfo = _configuration.ToArray();
            _firstVopSeen = true;
        }
        output = sample;
    }
}
