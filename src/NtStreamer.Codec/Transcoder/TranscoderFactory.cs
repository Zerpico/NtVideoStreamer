using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Hardware;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Models;
using NtStreamer.Core.Abstractions.Telemetry;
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

    public TranscoderFactory(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<TranscoderFactory>();
        _selector = new HardwareAccelerationSelector(HardwareCapabilityCache.Shared, loggerFactory);
    }

    /// <summary>
    /// Builds a transcoder for <paramref name="sourceTrack"/>, or returns null when the track should be passed through.
    /// The matching output track is returned via <paramref name="outputTrack"/>.
    /// </summary>
    /// <param name="metricsSink">
    /// Приёмник телеметрии (опционально): если задан, транскодер эмитит метрики декода/энкода
    /// по треку канала <paramref name="channel"/>. null отключает телеметрию транскодирования.
    /// </param>
    public ITranscoder? TryCreate(
        MediaTrack sourceTrack, TranscodingConfig config, out MediaTrack outputTrack,
        IMetricsSink? metricsSink = null, string channel = "")
    {
        outputTrack = sourceTrack;

        var reporter = metricsSink != null
            ? new TranscodeMetricsReporter(metricsSink, channel, sourceTrack.Index)
            : null;

        return sourceTrack switch
        {
            VideoTrack videoTrack when config.Video is not null => TryCreateVideo(videoTrack, config.Video, out outputTrack, reporter),
            AudioTrack audioTrack when config.Audio is not null => TryCreateAudio(audioTrack, config.Audio, out outputTrack, reporter),
            _ => null,
        };
    }

    private ITranscoder? TryCreateVideo(VideoTrack track, VideoTranscodeConfig config, out MediaTrack outputTrack, TranscodeMetricsReporter? metrics)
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
                _loggerFactory,
                metrics);

            // Carry the geometry/fps onto the output track: VP9/VP8 bitstreams don't signal fps,
            // so without this the channel reports FrameRate 0 and fMP4 falls back to 25fps.
            outputTrack = TrackFactory.CreateVideoTrack(
                config.Codec, track.Index, track.TrackId,
                width: targetWidth,
                height: targetHeight,
                fps: track.FrameRate > 0 ? track.FrameRate : null);
            return transcoder;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create video transcoder for track {Index}; falling back to passthrough", track.Index);
            return null;
        }
    }

    private ITranscoder? TryCreateAudio(AudioTrack track, AudioTranscodeConfig config, out MediaTrack outputTrack, TranscodeMetricsReporter? metrics)
    {
        outputTrack = track;

        var sourceSampleRate = track.SampleRate > 0 ? track.SampleRate : 48000;
        var sourceChannels = track.Channels > 0 ? track.Channels : 2;

        // Telephony/PCM codecs only exist at fixed rates in RTP; clamp the target before any comparison.
        var (rate, channels) = NormalizeTelephonyTarget(config.Codec, config.SampleRate, config.Channels, sourceSampleRate, sourceChannels);
        var targetSampleRate = rate;
        var targetChannels = channels;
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

            var transcoder = new AudioTranscoder(track.Index, decoderParam, encoderParam, _loggerFactory, metrics);

            // Prefer the encoder's real extradata (exact AudioSpecificConfig) so SDP advertises what the stream
            // actually carries; TrackFactory falls back to a synthesized config when it is empty.
            outputTrack = TrackFactory.CreateAudioTrack(
                config.Codec, track.Index, track.TrackId, targetSampleRate, targetChannels, transcoder.TargetExtradata,
                bitsPerCodedSample: G726BitsForTarget(config));
            return transcoder;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create audio transcoder for track {Index}; falling back to passthrough", track.Index);
            return null;
        }
    }

    /// <summary>
    /// Telephony codecs only exist at their fixed clock: G.722 is 16 kHz mono (its RTP clock is 8 kHz,
    /// handled by the track), G.711/G.726 are 8 kHz mono; others keep the configured/requested values.
    /// </summary>
    private static (int SampleRate, int Channels) NormalizeTelephonyTarget(
        CodecType codec, int configuredRate, int configuredChannels, int sourceRate, int sourceChannels)
    {
        var rate = configuredRate > 0 ? configuredRate : sourceRate;
        var channels = configuredChannels > 0 ? configuredChannels : sourceChannels;

        return codec switch
        {
            CodecType.PCM_ALAW or CodecType.PCM_MULAW => (8000, 1),
            CodecType.ADPCM_G722 => (16000, 1),
            CodecType.ADPCM_G726 or CodecType.ADPCM_G726LE => (8000, 1),
            _ => (rate, channels),
        };
    }

    /// <summary> G.726 carries its rate in bits-per-sample (16/24/32/40 kbit/s); other codecs → 0. </summary>
    private static int G726BitsForTarget(AudioTranscodeConfig config)
    {
        if (config.Codec is not (CodecType.ADPCM_G726 or CodecType.ADPCM_G726LE))
            return 0;

        var bits = config.Bitrate is { } bps ? bps / 8000 : 4;
        return bits is >= 2 and <= 5 ? bits : 4;
    }

    /// <summary> Returns the preferred sample format for the target audio codec. </summary>
    private static AVSampleFormat DesiredFormatForCodec(CodecType codec) => codec switch
    {
        CodecType.AAC => AVSampleFormat.AV_SAMPLE_FMT_FLTP,
        CodecType.OPUS => AVSampleFormat.AV_SAMPLE_FMT_FLTP,
        CodecType.MP3 => AVSampleFormat.AV_SAMPLE_FMT_S16P,
        CodecType.MP2 => AVSampleFormat.AV_SAMPLE_FMT_S16P,
        // Fixed-point PCM/ADPCM encoders: let the factory pick from the codec's supported list.
        CodecType.PCM_ALAW or CodecType.PCM_MULAW or CodecType.ADPCM_G722
            or CodecType.ADPCM_G726 or CodecType.ADPCM_G726LE or CodecType.PCM_S16LE or CodecType.PCM_S16BE
            => AVSampleFormat.AV_SAMPLE_FMT_NONE,
        _ => AVSampleFormat.AV_SAMPLE_FMT_FLTP,
    };
}
