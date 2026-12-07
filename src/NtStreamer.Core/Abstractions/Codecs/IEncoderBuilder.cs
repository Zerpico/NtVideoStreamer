using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

public interface IEncoderBuilder
{
    IAudioEncoder CreateAudioEncoder(CodecType codecType, SampleRate sampleRate, int channels, int? bitrate);

    IVideoEncoder CreateVideoEncoder(CodecType codecType, int width, int height, double fps, bool globalHeader = false,
        int? bitrate = null, int? maxBitrate = null, int? quality = null);
}
