using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Transcoder.Types;
using NtStreamer.Codec.Transcoder.Utils;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Transcoder.Encoder;

/// <summary>
/// Audio encoder. Accepts frames in the encoder's target sample format, buffers samples through an
/// <c>AVAudioFifo</c> so it can emit fixed-size frames, and produces packets with monotonic timestamps.
/// Parameterized by the target codec (AAC / MP3 / Vorbis / Opus).
/// </summary>
public sealed unsafe class AudioEncoder : IDisposable
{
    private readonly ILogger _logger;

    private AVCodecContext* _codecContext;
    private AVAudioFifo* _fifo;
    private readonly FfMediaPacket _encoderPacket = FfMediaPacket.AllocateEmpty();

    private CodecType _codecType;
    private int _sampleRate;
    private int _channels;
    private int _frameSize;
    private AVSampleFormat _sampleFormat = AVSampleFormat.AV_SAMPLE_FMT_FLTP;

    private long _nextPtsInSamples;
    private long _startPtsInTicks;
    private bool _startPtsInitialized;
    private bool _disposed;

    public AudioEncoder(ILogger? logger = null)
    {
        _logger = logger ?? NullLogger.Instance;
    }

    public int FrameSize => _frameSize;

    /// <summary> The sample format the encoder expects on its input frames. </summary>
    public AVSampleFormat SampleFormat => _sampleFormat;

    public int SampleRate => _sampleRate;

    public int Channels => _channels;

    public CodecType CodecType => _codecType;

    /// <summary> The codec extradata produced by the encoder (e.g. the AAC AudioSpecificConfig), or empty. </summary>
    public byte[] GetExtradata()
    {
        if (_codecContext == null || _codecContext->extradata == null || _codecContext->extradata_size <= 0)
            return [];

        var result = new byte[_codecContext->extradata_size];
        System.Runtime.InteropServices.Marshal.Copy((nint)_codecContext->extradata, result, 0, result.Length);
        return result;
    }

    public void Initialize(CodecType codecType, int sampleRate, int channels, int? bitrate = null)
    {
        DisposeCodec();

        _codecType = codecType;
        _sampleRate = sampleRate;
        _channels = channels;

        var codecId = codecType.ToAvCodecId();
        var codec = ffmpeg.avcodec_find_encoder(codecId);
        if (codec == null)
            throw new InvalidOperationException($"Audio encoder not found for codec {codecType}");

        _codecContext = ffmpeg.avcodec_alloc_context3(codec);
        if (_codecContext == null)
            throw new InvalidOperationException($"Failed to allocate audio encoder context for {codecType}");

        _sampleFormat = PickSampleFormat(codec);

        _codecContext->sample_rate = sampleRate;
        _codecContext->sample_fmt = _sampleFormat;
        _codecContext->time_base = new AVRational { num = 1, den = sampleRate };
        ffmpeg.av_channel_layout_from_mask(
            &_codecContext->ch_layout, channels == 2 ? TranscoderUtils.AvChLayoutStereo : TranscoderUtils.AvChLayoutMono);
        _codecContext->bit_rate = bitrate ?? 128000;

        // Ask the encoder to produce out-of-band extradata (the exact AudioSpecificConfig for AAC / OpusHead / etc.),
        // so the output track advertises the real config in SDP instead of a synthesized one.
        _codecContext->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;

        ffmpeg.avcodec_open2(_codecContext, codec, null).ThrowIfError("Failed to open audio encoder");

        // Some codecs (e.g. PCM) report frame_size 0 and accept any number of samples per frame.
        _frameSize = _codecContext->frame_size > 0 ? _codecContext->frame_size : 1024;

        _fifo = ffmpeg.av_audio_fifo_alloc(_sampleFormat, channels, _frameSize * 4);
        if (_fifo == null)
            throw new InvalidOperationException("Failed to allocate audio FIFO");

        _nextPtsInSamples = 0;
        _startPtsInTicks = 0;
        _startPtsInitialized = false;

        _logger.LogInformation("Audio encoder initialized: {Codec} {SampleRate} Hz {Channels} ch fmt={Format} frame={FrameSize}",
            codecType, sampleRate, channels, _sampleFormat, _frameSize);
    }

    /// <summary> Buffers a frame and encodes any complete frames. <paramref name="inputPts"/> is in TimeSpan ticks. </summary>
    public List<PooledMediaPacket> Encode(MediaFrame frame, long inputPts, int streamIndex, CancellationToken cancellationToken)
    {
        var packets = new List<PooledMediaPacket>();
        if (_codecContext == null || _fifo == null)
            throw new InvalidOperationException("Encoder not initialized");

        if (!_startPtsInitialized)
        {
            _startPtsInTicks = inputPts > 0 ? inputPts : 0;
            _startPtsInitialized = true;
        }

        var samples = frame.Pointer->nb_samples;
        var frameChannels = frame.Pointer->ch_layout.nb_channels;
        var frameFormat = (AVSampleFormat)frame.Pointer->format;

        if (samples <= 0)
            return packets;

        if (frameChannels != _channels || frameFormat != _sampleFormat)
        {
            _logger.LogWarning("Audio frame dropped: expected {ExpCh} ch / {ExpFmt}, got {Ch} ch / {Fmt}",
                _channels, _sampleFormat, frameChannels, frameFormat);
            return packets;
        }

        void** planes = stackalloc void*[_channels];
        for (uint ch = 0; ch < (uint)_channels; ch++)
            planes[ch] = frame.Pointer->data[ch];

        var written = ffmpeg.av_audio_fifo_write(_fifo, planes, samples);
        if (written <= 0)
            return packets;

        DrainFifo(packets, streamIndex, flushTail: false, cancellationToken);
        return packets;
    }

    /// <summary> Flushes the FIFO tail and the encoder's internal buffer. </summary>
    public List<PooledMediaPacket> Flush(int streamIndex, CancellationToken cancellationToken)
    {
        var packets = new List<PooledMediaPacket>();
        if (_codecContext == null || _fifo == null)
            return packets;

        DrainFifo(packets, streamIndex, flushTail: true, cancellationToken);
        ffmpeg.avcodec_send_frame(_codecContext, null);
        ReceivePackets(packets, streamIndex, cancellationToken);
        return packets;
    }

    private void DrainFifo(List<PooledMediaPacket> packets, int streamIndex, bool flushTail, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var available = ffmpeg.av_audio_fifo_size(_fifo);
            if (available <= 0)
                return;
            if (available < _frameSize && !flushTail)
                return;

            var samples = Math.Min(available, _frameSize);
            if (!EncodeOneFrame(samples, packets, streamIndex, cancellationToken))
                return;
        }
    }

    private bool EncodeOneFrame(int samples, List<PooledMediaPacket> packets, int streamIndex, CancellationToken cancellationToken)
    {
        var frame = ffmpeg.av_frame_alloc();
        if (frame == null)
            return false;

        frame->nb_samples = samples;
        frame->sample_rate = _sampleRate;
        frame->format = (int)_sampleFormat;
        ffmpeg.av_channel_layout_from_mask(
            &frame->ch_layout, _channels == 2 ? TranscoderUtils.AvChLayoutStereo : TranscoderUtils.AvChLayoutMono);
        frame->pts = _nextPtsInSamples;

        if (ffmpeg.av_frame_get_buffer(frame, 0) < 0 || ffmpeg.av_frame_make_writable(frame) < 0)
        {
            ffmpeg.av_frame_free(&frame);
            return false;
        }

        void** planes = stackalloc void*[_channels];
        for (uint ch = 0; ch < (uint)_channels; ch++)
            planes[ch] = frame->data[ch];

        var read = ffmpeg.av_audio_fifo_read(_fifo, planes, samples);
        if (read < samples)
        {
            ffmpeg.av_frame_free(&frame);
            return false;
        }

        _nextPtsInSamples += samples;

        var ret = ffmpeg.avcodec_send_frame(_codecContext, frame);
        ffmpeg.av_frame_free(&frame);

        if (ret < 0)
        {
            _logger.LogWarning("avcodec_send_frame failed for audio encoder: {Error}", ret);
            return true;
        }

        ReceivePackets(packets, streamIndex, cancellationToken);
        return true;
    }

    private void ReceivePackets(List<PooledMediaPacket> packets, int streamIndex, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var ret = ffmpeg.avcodec_receive_packet(_codecContext, _encoderPacket);
            if (ret < 0)
                return;

            if (_encoderPacket.Pointer->size > 0)
            {
                var data = new ReadOnlySpan<byte>(_encoderPacket.Pointer->data, _encoderPacket.Pointer->size);
                var timestamp = TimeSpan.FromTicks(SamplesToTicks(_encoderPacket.Pointer->pts));
                var outputPacket = PooledMediaPacket.Create(data, _codecType, streamIndex, timestamp, isKeyPacket: true);
                outputPacket.Duration = TimeSpan.FromTicks(SamplesToDurationTicks(
                    _encoderPacket.Pointer->duration > 0 ? _encoderPacket.Pointer->duration : _frameSize));
                packets.Add(outputPacket);
            }

            ffmpeg.av_packet_unref(_encoderPacket);
        }
    }

    private long SamplesToTicks(long samples) => Math.Max(0, _startPtsInTicks + SamplesToDurationTicks(samples));

    private long SamplesToDurationTicks(long samples) =>
        _sampleRate <= 0 ? 0 : samples * TimeSpan.TicksPerSecond / _sampleRate;

    /// <summary> Chooses a sample format the encoder supports, preferring planar float. </summary>
    private static AVSampleFormat PickSampleFormat(AVCodec* codec)
    {
        // sample_fmts is a -1 terminated array (AV_SAMPLE_FMT_NONE == -1).
        if (codec->sample_fmts == null)
            return AVSampleFormat.AV_SAMPLE_FMT_FLTP;

        for (var i = 0; codec->sample_fmts[i] != AVSampleFormat.AV_SAMPLE_FMT_NONE; i++)
            if (codec->sample_fmts[i] == AVSampleFormat.AV_SAMPLE_FMT_FLTP)
                return AVSampleFormat.AV_SAMPLE_FMT_FLTP;

        return codec->sample_fmts[0];
    }

    private void DisposeCodec()
    {
        if (_codecContext != null)
        {
            fixed (AVCodecContext** ptr = &_codecContext)
                ffmpeg.avcodec_free_context(ptr);
            _codecContext = null;
        }

        if (_fifo != null)
        {
            ffmpeg.av_audio_fifo_free(_fifo);
            _fifo = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        DisposeCodec();
        _encoderPacket.Dispose();
    }
}
