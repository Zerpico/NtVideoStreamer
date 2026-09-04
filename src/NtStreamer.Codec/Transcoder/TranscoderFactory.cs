using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Hardware;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Models;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Codec.Demuxer.FFmpegUtils;

namespace NtStreamer.Codec.Transcoder;

/// <summary>
/// Builds per-track transcoders and their matching output tracks from a <see cref="TranscodingConfig"/>.
/// A track is transcoded only when the config carries the corresponding block (<see cref="TranscodingConfig.Video"/>
/// / <see cref="TranscodingConfig.Audio"/>); otherwise it is passed through. Hardware acceleration is selected
/// automatically per track.
/// </summary>
public sealed class TranscoderFactory
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<TranscoderFactory> _logger;
    private readonly HardwareAccelerationSelector _selector;

    public TranscoderFactory(ILoggerFactory loggerFactory, TimeSpan? capabilityTtl = null)
    {
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<TranscoderFactory>();
        var cache = new HardwareCapabilityCache(capabilityTtl);
        _selector = new HardwareAccelerationSelector(cache, loggerFactory);
    }

    /// <summary>
    /// Builds a transcoder for <paramref name="sourceTrack"/>, or returns null when the track should be passed through.
    /// The matching output track is returned via <paramref name="outputTrack"/>.
    /// </summary>
    public ITranscoder? TryCreate(MediaTrack sourceTrack, TranscodingConfig config, out MediaTrack outputTrack)
    {
        outputTrack = sourceTrack;

        return sourceTrack switch
        {
            VideoTrack videoTrack when config.Video is not null => TryCreateVideo(videoTrack, config.Video, out outputTrack),
            AudioTrack audioTrack when config.Audio is not null => TryCreateAudio(audioTrack, config.Audio, out outputTrack),
            _ => null,
        };
    }

    private ITranscoder? TryCreateVideo(VideoTrack track, VideoTranscodeConfig config, out MediaTrack outputTrack)
    {
        outputTrack = track;

        var sourceWidth = track.Width;
        var sourceHeight = track.Height;
        var targetWidth = config.Width ?? sourceWidth;
        var targetHeight = config.Height ?? sourceHeight;

        var selection = _selector.Select(track.CodecType.ToAvCodecId(), config.Codec.ToAvCodecId());

        try
        {
            var transcoder = new VideoTranscoder(
                track.Index,
                track.CodecType,
                config.Codec,
                sourceWidth,
                sourceHeight,
                track.FrameRate,
                targetWidth,
                targetHeight,
                config.Bitrate,
                selection,
                _loggerFactory);

            outputTrack = TrackFactory.CreateVideoTrack(config.Codec, track.Index, track.TrackId);
            return transcoder;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create video transcoder for track {Index}; falling back to passthrough", track.Index);
            return null;
        }
    }

    private ITranscoder? TryCreateAudio(AudioTrack track, AudioTranscodeConfig config, out MediaTrack outputTrack)
    {
        outputTrack = track;

        var sourceSampleRate = track.SampleRate > 0 ? track.SampleRate : 48000;
        var sourceChannels = track.Channels > 0 ? track.Channels : 2;
        var targetSampleRate = config.SampleRate > 0 ? config.SampleRate : sourceSampleRate;
        var targetChannels = config.Channels > 0 ? config.Channels : sourceChannels;
        var targetFormat = DesiredFormatForCodec(config.Codec);

        // Passthrough: same codec and parameters.
        if (track.CodecType == config.Codec
            && sourceSampleRate == targetSampleRate
            && sourceChannels == targetChannels)
        {
            return null;
        }

        var sourceAudio = new AudioParameter(sourceSampleRate, sourceChannels, AVSampleFormat.AV_SAMPLE_FMT_NONE);
        var targetAudio = new AudioParameter(targetSampleRate, targetChannels, targetFormat);
        var extradata = (track as AACTrack)?.AudioSpecificConfig ?? [];

        try
        {
            var decoderParam = new AudioDecoderParameter(track.CodecType.ToAvCodecId(), sourceAudio, extradata);
            var encoderParam = new AudioEncoderParameter(config.Codec.ToAvCodecId(), targetAudio, config.Bitrate);

            var transcoder = new AudioTranscoder(track.Index, decoderParam, encoderParam, _loggerFactory);

            // Prefer the encoder's real extradata (exact AudioSpecificConfig) so SDP advertises what the stream
            // actually carries; TrackFactory falls back to a synthesized config when it is empty.
            outputTrack = TrackFactory.CreateAudioTrack(
                config.Codec, track.Index, track.TrackId, targetSampleRate, targetChannels, transcoder.TargetExtradata);
            return transcoder;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create audio transcoder for track {Index}; falling back to passthrough", track.Index);
            return null;
        }
    }

    /// <summary> Returns the preferred sample format for the target audio codec. </summary>
    private static AVSampleFormat DesiredFormatForCodec(CodecType codec) => codec switch
    {
        CodecType.AAC => AVSampleFormat.AV_SAMPLE_FMT_FLTP,
        CodecType.OPUS => AVSampleFormat.AV_SAMPLE_FMT_FLTP,
        CodecType.MP3 => AVSampleFormat.AV_SAMPLE_FMT_S16P,
        _ => AVSampleFormat.AV_SAMPLE_FMT_FLTP,
    };
}
