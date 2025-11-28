using FFmpeg.AutoGen;
using NtStreamer.Codec.Helpers;

namespace NtStreamer.Codec.Utils;

public readonly struct FFmpegResult(int result)
{
    public static readonly FFmpegResult Default = new(0);

    public readonly int Result = result;

    public bool Success => Result >= 0;
    public bool Failed => Result < 0;

    public bool Eof => Result == ffmpeg.AVERROR_EOF;
    public bool ImmediateExit => Result == ffmpeg.AVERROR_EXIT;
    public bool InvalidData => Result == ffmpeg.AVERROR_INVALIDDATA;
    public bool InvalidArgument => Result == ffmpeg.EINVAL;
    public bool NoMemory => Result == ffmpeg.ENOMEM;
    public bool TryAgain => Result == ffmpeg.EAGAIN;

    public void ThrowOnFailure() { if (Result < 0) throw new FFmpegException(Result); }
    public override string ToString() => Success ? "Success" : StringConverter.DecodeMessage(Result);
}
