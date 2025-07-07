using FFmpeg.AutoGen;
using NtStreamer.Core.Media;

namespace NtStreamer.Codec.Helpers;

internal static class EncoderSettingsExtensions
{

    /// <summary> Gets video frame rate as a FFmpeg <see cref="AVRational"/> value. </summary>
    internal static AVRational GetFramerateRational(this VideoEncoderSettings config) =>
        new() { num = config.Framerate, den = 1 };

    /// <summary> Gets the calculated time base for the video stream. </summary>
    internal static AVRational GetTimeBase(this VideoEncoderSettings config) =>
        new() { num = config.GetFramerateRational().den, den = config.GetFramerateRational().num };

    /// <summary> Gets the calculated time base of the audio stream. </summary>
    internal static AVRational GetTimeBase(this AudioEncoderSettings config) =>
        new() { num = config.SamplesPerFrame, den = config.SampleRate };
}

