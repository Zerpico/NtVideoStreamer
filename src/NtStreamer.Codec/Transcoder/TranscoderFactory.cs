using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Transcoder.Hardware;
using NtStreamer.Codec.Transcoder.Utils;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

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

        /*if (track.CodecType == config.Codec && config.Width is null && config.Height is null)
        {
            // Same codec, no resize: nothing to do.
            return null;
        }*/

        var sourceWidth = track.Width > 0 ? track.Width : 1920;
        var sourceHeight = track.Height > 0 ? track.Height : 1080;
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

        if (track.CodecType == config.Codec
            && track.SampleRate == config.SampleRate
            && track.Channels == config.Channels)
        {
            return null;
        }

        var sourceSampleRate = track.SampleRate > 0 ? track.SampleRate : 48000;
        var sourceChannels = track.Channels > 0 ? track.Channels : 2;
        var extradata = (track as AACTrack)?.AudioSpecificConfig ?? [];

        try
        {
            var transcoder = new AudioTranscoder(
                track.Index,
                track.CodecType,
                config.Codec,
                sourceSampleRate,
                sourceChannels,
                config.SampleRate,
                config.Channels,
                config.Bitrate,
                extradata,
                _loggerFactory);

            // Prefer the encoder's real extradata (exact AudioSpecificConfig) so SDP advertises what the stream
            // actually carries; TrackFactory falls back to a synthesized config when it is empty.
            outputTrack = TrackFactory.CreateAudioTrack(
                config.Codec, track.Index, track.TrackId, config.SampleRate, config.Channels, transcoder.TargetExtradata);
            return transcoder;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create audio transcoder for track {Index}; falling back to passthrough", track.Index);
            return null;
        }
    }
}
