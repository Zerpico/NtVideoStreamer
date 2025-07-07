using NtStreamer.Core.Media.Audio;

namespace NtStreamer.Codec.Common;

/// <summary> Represents a lightweight container for audio data. </summary>
public ref struct AudioData 
{
    private readonly AudioFrame frame;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioData"/> struct.
    /// </summary>
    /// <param name="frame">frame object containing raw audio data.</param>
    internal AudioData(AudioFrame frame)
    {
        this.frame = frame;
    }

    /// <summary> Gets the number of samples. </summary>
    public int NumSamples => frame.NumSamples;

    /// <summary> Gets the number of channels. </summary>
    public int NumChannels => frame.NumChannels;

    public AudioSampleFormat SampleFormat => throw new NotImplementedException();

    /// <summary> Fetches raw audio data from this audio frame for specified channel. </summary>
    /// <param name="channel">The index of audio channel that should be retrieved, allowed range: [0..<see cref="NumChannels"/>).</param>
    /// <returns>The span with samples in range of [-1.0, ..., 1.0].</returns>
    public Span<float> GetChannelData(uint channel)
    {
        return frame.GetChannelData(channel);
    }

    /// <summary> Copies raw multichannel audio data from this frame to a heap allocated array. </summary>
    /// <returns>
    /// The span with <see cref="NumChannels"/> rows and <see cref="NumSamples"/> columns;
    /// samples in range of [-1.0, ..., 1.0].
    /// </returns>
    public float[][] GetSampleData()
    {
        return frame.GetSampleData();
    }

    /// <summary> Updates the specified channel of this audio frame with the given sample data. </summary>
    /// <param name="samples">An array of samples with length <see cref="NumSamples"/>.</param>
    /// <param name="channel">The index of audio channel that should be updated, allowed range: [0..<see cref="NumChannels"/>).</param>
    public void UpdateChannelData(float[] samples, uint channel)
    {
        frame.UpdateChannelData(samples, channel);
    }

    public static int EstimateStride(int numChannels, int numSamples, AudioSampleFormat format)
    {
        int bitsPerSample = GetBitsPerSample(format);
        int planar = GetPlanarPerSample(format);

        if (numSamples <= 0 || numChannels <= 0)
            return 0;

        var lineSize = planar > 0
            ? AllignSize(numSamples * bitsPerSample, 4)
            : AllignSize(numSamples * bitsPerSample * numChannels, 4);

        return planar > 0 ? lineSize * numChannels : lineSize;
    }

    /// <summary>
    /// Updates this audio frame with the specified multi-channel sample data.
    /// </summary>
    /// <param name="samples">
    /// A 2D jagged array of multi-channel sample data
    /// with <see cref="NumChannels"/> rows and <see cref="NumSamples"/> columns.
    /// </param>
    public void UpdateFromSampleData(float[][] samples)
    {
        frame.UpdateFromSampleData(samples);
    }

    /// <summary>
    /// Releases all unmanaged resources associated with this instance.
    /// </summary>
    public void Dispose()
    {
        frame.Dispose();
    }

    private static int GetBitsPerSample(AudioSampleFormat format)
    {
        var bits = format switch
        {
            AudioSampleFormat.UnsignedByte =>  8,
            AudioSampleFormat.SignedShort => 16,
            AudioSampleFormat.SignedInt => 32,
            AudioSampleFormat.SignedLong => 64,
            AudioSampleFormat.Float => 32,
            AudioSampleFormat.Double => 64,
            AudioSampleFormat.UnsignedByteP =>  8,
            AudioSampleFormat.SignedShortP => 16,
            AudioSampleFormat.SignedIntP => 32,
            AudioSampleFormat.SignedLongP => 64,
            AudioSampleFormat.FloatP => 32,
            AudioSampleFormat.DoubleP => 64,
            _ => 0
        };

        return format < 0 || format >= AudioSampleFormat.NB ?
            0 : bits >> 3;
    }

    private static int GetPlanarPerSample(AudioSampleFormat format)
    {
        if (format < 0 || format >= AudioSampleFormat.NB)
            return 0;

        return format switch
        {
            AudioSampleFormat.UnsignedByte => 0,
            AudioSampleFormat.SignedShort => 0,
            AudioSampleFormat.SignedInt => 0,
            AudioSampleFormat.Float => 0,
            AudioSampleFormat.SignedLong => 0,
            AudioSampleFormat.Double => 0,
            AudioSampleFormat.UnsignedByteP => 1,
            AudioSampleFormat.SignedShortP => 1,
            AudioSampleFormat.SignedIntP => 1,
            AudioSampleFormat.FloatP => 1,
            AudioSampleFormat.DoubleP => 1,
            AudioSampleFormat.SignedLongP => 1,
            _ => 0
        };
    }

    private static int AllignSize(int size, int align) =>
        (size + align - 1) & ~(align - 1);
}
