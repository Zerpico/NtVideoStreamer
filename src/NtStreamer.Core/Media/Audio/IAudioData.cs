namespace NtStreamer.Core.Media.Audio;

public interface IAudioData
{
    public AudioSampleFormat SampleFormat { get; }
    /// <summary> Gets the number of channels. </summary>
    public int NumChannels { get; }

    /// <summary> Gets the number of samples. </summary>
    public int NumSamples { get; }

    /// <summary> Fetches raw audio data from this audio frame for specified channel. </summary>
    /// <param name="channel">The index of audio channel that should be retrieved, allowed range: [0..<see cref="NumChannels"/>).</param>
    /// <returns>The span with samples in range of [-1.0, ..., 1.0].</returns>
    public Span<float> GetChannelData(uint channel);

    /// <summary> Copies raw multichannel audio data from this frame to a heap allocated array. </summary>
    public float[][] GetSampleData();
}

