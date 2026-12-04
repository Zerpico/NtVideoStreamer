using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

public interface IEncoderBuilder
{
    IMediaEncoder CreateAudioEncoder(CodecType codecType, SampleRate sampleRate, int channels, int bitrate);
    IMediaEncoder CreateVideoEncoder(CodecType codecType, int width, int height, int fps, bool globalHeader = false,
        int? bitrate = null, int? maxBitrate = null, int? quality = null);
}
