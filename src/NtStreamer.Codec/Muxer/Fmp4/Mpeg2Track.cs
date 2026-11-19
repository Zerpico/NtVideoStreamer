namespace NtStreamer.Codec.Muxer.Fmp4;

public sealed class Mpeg2Track : MpegVideoTrackBase
{
    private readonly MemoryStream _configuration = new();

    public Mpeg2Track(ushort width, ushort height, uint timescale, int sampleDuration) : base(width, height) { }

    public override void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        var picture = FindStartCode(sample, 0x00);
        var sequence = FindStartCode(sample, 0xB3);
        isRandomAccessPoint = sequence >= 0 || picture >= 0 && picture + 6 < sample.Length && ((sample[picture + 5] >> 3) & 7) == 1;
        if (Width == 0 || Height == 0)
        {
            if (sequence >= 0 && sequence + 7 < sample.Length)
            {
                Width = (ushort)((sample[sequence + 4] << 4) | (sample[sequence + 5] >> 4));
                Height = (ushort)(((sample[sequence + 5] & 0x0f) << 8) | sample[sequence + 6]);
            }
        }
        if (sequence >= 0)
        {
            var length = picture >= 0 ? picture : sample.Length;
            _configuration.Write(sample, 0, length);
        }
        if (picture >= 0 && _configuration.Length > 0)
        {
            if (sequence < 0 && picture > 0)
                _configuration.Write(sample, 0, picture);
            DecoderSpecificInfo = _configuration.ToArray();
            _configuration.SetLength(0);
        }
        output = sample;
    }
}
