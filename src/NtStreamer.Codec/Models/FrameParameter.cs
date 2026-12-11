using FFmpeg.AutoGen;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Models;

/// <summary>Геометрия и пиксельный формат видео-кадра</summary>
public sealed record FrameParameter(int Width, int Height, AVPixelFormat Format);

/// <summary>Sample rate, число каналов и формат сэмплов аудио-кадра</summary>
public sealed record AudioParameter(SampleRate SampleRate, int Channels, AVSampleFormat Format);
