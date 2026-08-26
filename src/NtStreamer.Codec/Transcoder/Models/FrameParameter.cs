using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Transcoder.Models;

/// <summary> Geometry and pixel format of a video frame. </summary>
public sealed record FrameParameter(int Width, int Height, AVPixelFormat Format);

/// <summary> Sample rate, channel count and sample format of an audio frame. </summary>
public sealed record AudioParameter(int SampleRate, int Channels, AVSampleFormat Format);
