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
/// Строит транскодеры на треки и соответствующие выходные треки из TranscodingConfig. Трек
/// транскодится, только если в конфиге есть нужный блок (Video/Audio), иначе passthrough.
/// Hardware acceleration выбирается автоматически по треку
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
    /// Строит транскодер для sourceTrack, либо null, если трек должен идти passthrough.
    /// Выходной трек возвращается через outputTrack.
    /// </summary>
    /// <param name="metricsSink">Приёмник телеметрии (опционально); null отключает её</param>
    public ITranscoder? TryCreate(
        MediaTrack sourceTrack, TranscodingConfig config, out MediaTrack outputTrack,
        IMetricsSink? metricsSink = null, string channel = "")
    {
        try
        {
            return Create(sourceTrack, config, out outputTrack, metricsSink, channel);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create transcoder for track {Index}; falling back to passthrough", sourceTrack.Index);
            outputTrack = sourceTrack;
            return null;
        }
    }

    /// <summary>
    /// Как <see cref="TryCreate"/>, но ошибка создания транскодера - исключение, а не passthrough.
    /// </summary>
    public ITranscoder? Create(
        MediaTrack sourceTrack, TranscodingConfig config, out MediaTrack outputTrack,
        IMetricsSink? metricsSink = null, string channel = "")
    {
        outputTrack = sourceTrack;

        var reporter = metricsSink != null
            ? new TranscodeMetricsReporter(metricsSink, channel, sourceTrack.Index)
            : null;

        return sourceTrack switch
        {
            VideoTrack videoTrack when config.Video is not null => CreateVideo(videoTrack, config.Video, out outputTrack, reporter),
            AudioTrack audioTrack when config.Audio is not null => CreateAudio(audioTrack, config.Audio, out outputTrack, reporter),
            _ => null,
        };
    }

    private ITranscoder CreateVideo(VideoTrack track, VideoTranscodeConfig config, out MediaTrack outputTrack, TranscodeMetricsReporter? metrics)
    {
        outputTrack = track;

        var sourceWidth = track.Width;
        var sourceHeight = track.Height;

        var (targetWidth, targetHeight) = VideoSizeResolver.Resolve(sourceWidth, sourceHeight, config);
        var rate = new BitrateRequest(config.Bitrate, config.MaxBitrate, config.Quality);
        var selection = _selector.Select(track.CodecType.ToAvCodecId(), config.Codec.ToAvCodecId());

        _logger.LogInformation(
            "Video track {Index}: {Requested} -> {DstWidth}x{DstHeight}, codec {Codec}, bitrate {Bitrate}",
            track.Index, $"{Side(config.Width)}:{Side(config.Height)}", targetWidth, targetHeight, config.Codec,
            config.Bitrate is { } bps ? $"{bps} bps" : "encoder default");

        VideoTranscoder? transcoder = null;
        try
        {
            transcoder = new VideoTranscoder(
                track.Index,
                track.CodecType,
                config.Codec,
                sourceWidth,
                sourceHeight,
                track.FrameRate,
                targetWidth,
                targetHeight,
                rate,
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
        catch
        {
            transcoder?.Dispose();
            throw;
        }
    }

    /// <summary>Сторона кадра так, как её записали: число или «src», когда размер берут с источника.</summary>
    private static string Side(double? value) =>
        value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "src";

    private ITranscoder? CreateAudio(AudioTrack track, AudioTranscodeConfig config, out MediaTrack outputTrack, TranscodeMetricsReporter? metrics)
    {
        outputTrack = track;

        var sourceSampleRate = SampleRate.TryCreate(track.SampleRate, out var trackRate) ? trackRate : SampleRate.Hz48000;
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

        AudioTranscoder? transcoder = null;
        try
        {
            var decoderParam = new AudioDecoderParameter(track.CodecType.ToAvCodecId(), sourceAudio, extradata);
            var encoderParam = new AudioEncoderParameter(config.Codec.ToAvCodecId(), targetAudio, config.Bitrate);

            transcoder = new AudioTranscoder(track.Index, decoderParam, encoderParam, _loggerFactory, metrics);

            // Prefer the encoder's real extradata (exact AudioSpecificConfig) so SDP advertises what the stream
            // actually carries; TrackFactory falls back to a synthesized config when it is empty.
            outputTrack = TrackFactory.CreateAudioTrack(
                config.Codec, track.Index, track.TrackId, targetSampleRate.Hz, targetChannels, transcoder.TargetExtradata,
                bitsPerCodedSample: G726BitsForTarget(config));
            return transcoder;
        }
        catch
        {
            transcoder?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Telephony-кодеки живут только на своей фиксированной частоте: G.722 - 16 kHz mono (RTP clock 8 kHz обрабатывается треком),
    /// G.711/G.726 - 8 kHz mono, остальные берут заданные значения
    /// </summary>
    private static (SampleRate SampleRate, int Channels) NormalizeTelephonyTarget(
        CodecType codec, SampleRate configuredRate, int configuredChannels, SampleRate sourceRate, int sourceChannels)
    {
        var rate = configuredRate.IsEmpty ? sourceRate : configuredRate;
        var channels = configuredChannels > 0 ? configuredChannels : sourceChannels;

        return codec switch
        {
            CodecType.PCM_ALAW or CodecType.PCM_MULAW => (SampleRate.Hz8000, 1),
            CodecType.ADPCM_G722 => (SampleRate.Hz16000, 1),
            CodecType.ADPCM_G726 or CodecType.ADPCM_G726LE => (SampleRate.Hz8000, 1),
            _ => (rate, channels),
        };
    }

    /// <summary>G.726 несёт свой rate в bits-per-sample (16/24/32/40 kbit/s); остальные кодеки -> 0</summary>
    private static int G726BitsForTarget(AudioTranscodeConfig config)
    {
        if (config.Codec is not (CodecType.ADPCM_G726 or CodecType.ADPCM_G726LE))
            return 0;

        var bits = config.Bitrate is { } bps ? bps / 8000 : 4;
        return bits is >= 2 and <= 5 ? bits : 4;
    }

    /// <summary>Предпочитаемый sample format для целевого аудио-кодека</summary>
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
