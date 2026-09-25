using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Models;

/// <summary>Геометрия и пиксельный формат видео-кадра</summary>
public sealed record FrameParameter(int Width, int Height, AVPixelFormat Format);

/// <summary>Sample rate, число каналов и формат сэмплов аудио-кадра</summary>
public sealed record AudioParameter(int SampleRate, int Channels, AVSampleFormat Format);
