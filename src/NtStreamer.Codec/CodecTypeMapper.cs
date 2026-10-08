using FFmpeg.AutoGen;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec;

/// <summary> Маппер кодеков между FFmpeg <see cref="AVCodecID"/> и пайплайновым <see cref="CodecType"/> </summary>
public static class CodecTypeMapper
{
    public static CodecType ToCodecType(this AVCodecID codecId) => (CodecType)(int)codecId;


    public static AVCodecID ToAvCodecId(this CodecType codecType) => (AVCodecID)(int)codecType;

}
