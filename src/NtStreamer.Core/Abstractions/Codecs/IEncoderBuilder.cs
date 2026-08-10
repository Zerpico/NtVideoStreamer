using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

public interface IEncoderBuilder
{
    IMediaEncoder CreateAudioEncoder(CodecType codecType, int sampleRate, int channels, int bitrate);
    IMediaEncoder CreateSubtitleEncoder(CodecType codecType);
    IMediaEncoder CreateVideoEncoder(CodecType codecType, int width, int height, int fps, bool globalHeader = false);
}
