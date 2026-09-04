using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Demuxer.Helpers;
using NtStreamer.Codec.Scaler;
using NtStreamer.Codec.Models;
using NtStreamer.Codec.Types;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;
using NtStreamer.Codec.Demuxer.FFmpegUtils;

namespace NtStreamer.Codec.Encoder;

/// <summary>
/// The single audio encoder used across the codebase. Driven directly by <see cref="AudioTranscoder"/> (which feeds it
/// decoded <see cref="AudioFrame"/>s) and, via the byte-array <see cref="IMediaEncoder"/> contract, by producers that
/// hand it raw samples (e.g. a tone/noise generator). When an input frame doesn't already match the encoder's target
/// sample format / rate / channel layout it is resampled first — the audio counterpart of the <see cref="VideoScale"/>
/// step built into <see cref="VideoEncoder"/>. Samples are buffered through an <c>AVAudioFifo</c> so the encoder can
/// emit fixed-size frames with monotonic timestamps. Parameterized by the target codec (AAC / MP3 / Opus).
/// </summary>
internal sealed unsafe class AudioEncoder : IMediaEncoder
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;

    private AvCodecContextWrapper? _context;
    private AVCodecContext* _codecContext;
    private AVAudioFifo* _fifo;
    private readonly FfMediaPacket _encoderPacket = FfMediaPacket.AllocateEmpty();

    // Lazily created; converts input frames to the encoder's format only when they differ (mirrors VideoScale).
    private AudioResampler? _resampler;

    // Reusable input frame and output queue for the single-packet IMediaEncoder contract.
    private AudioFrame? _inputFrame;
    private readonly Queue<PooledMediaPacket> _pending = new();

    private int _sampleRate;
    private int _channels;
    private int _frameSize;
    private AVSampleFormat _sampleFormat = AVSampleFormat.AV_SAMPLE_FMT_FLTP;

    private long _nextPtsInSamples;
    private long _startPtsInTicks;
    private bool _startPtsInitialized;
    private bool _disposed;

    public AudioEncoder(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<AudioEncoder>();
    }

    public int FrameSize => _frameSize;

    /// <summary> The sample format the encoder expects on its input frames. </summary>
    public AVSampleFormat SampleFormat => _sampleFormat;

    public int SampleRate => _sampleRate;

    public int Channels => _channels;

    // ── IMediaEncoder ────────────────────────────────────────────────────────
    public EncoderConfig EncoderConfig { get; private set; } = new AudioEncoderConfig(0, 0, 0);

    public CodecType CodecType { get; private set; } = CodecType.NONE;

    /// <summary> The codec extradata produced by the encoder (e.g. the AAC AudioSpecificConfig), or empty. </summary>
    public byte[] GetExtradata()
    {
        if (_codecContext == null || _codecContext->extradata == null || _codecContext->extradata_size <= 0)
            return [];

        var result = new byte[_codecContext->extradata_size];
        System.Runtime.InteropServices.Marshal.Copy((nint)_codecContext->extradata, result, 0, result.Length);
        return result;
    }

    public void Initialize(AudioEncoderParameter parameter)
    {
        DisposeCodec();

        _sampleRate = parameter.AudioParameter.SampleRate;
        _channels = parameter.AudioParameter.Channels;
        CodecType = parameter.Codec.ToCodecType();

        _context = EncoderFactory.CreateAudioEncoderContext(_loggerFactory, parameter, out _sampleFormat, out _frameSize);
        _codecContext = _context.Pointer;

        // EncoderConfig reflects the actual parameters the encoder was opened with (including the real sample format).
        EncoderConfig = new AudioEncoderConfig(_sampleRate, _channels, (int)_sampleFormat);

        _fifo = ffmpeg.av_audio_fifo_alloc(_sampleFormat, _channels, _frameSize * 4);
        if (_fifo == null)
            throw new InvalidOperationException("Failed to allocate audio FIFO");

        _nextPtsInSamples = 0;
        _startPtsInTicks = 0;
        _startPtsInitialized = false;
    }

    /// <summary>
    /// <see cref="IMediaEncoder"/> entry point for byte-array producers. <paramref name="rawFrame"/> is raw samples in
    /// the encoder's sample format (see <see cref="EncoderConfig"/>); <paramref name="ptsTicks"/> is a TimeSpan-tick
    /// timestamp. Returns a single packet; extras are buffered and returned on subsequent calls.
    /// </summary>
    PooledMediaPacket? IMediaEncoder.EncodeFrame(ReadOnlySpan<byte> rawFrame, long ptsTicks)
    {
        if (_codecContext == null)
            return null;

        var bytesPerSample = ffmpeg.av_get_bytes_per_sample(_sampleFormat);
        if (bytesPerSample <= 0 || _channels <= 0)
            return null;

        var nbSamples = rawFrame.Length / (bytesPerSample * _channels);
        if (nbSamples <= 0)
            return null;

        var frame = BuildInputFrame(rawFrame, nbSamples);
        if (frame == null)
            return null;

        foreach (var packet in Encode(frame, ptsTicks, streamIndex: 0, CancellationToken.None))
            _pending.Enqueue(packet);

        return _pending.Count > 0 ? _pending.Dequeue() : null;
    }

    void IMediaEncoder.Flush()
    {
        foreach (var packet in Flush(streamIndex: 0, CancellationToken.None))
            _pending.Enqueue(packet);
    }

    void IMediaEncoder.Reset()
    {
        if (_codecContext != null)
            ffmpeg.avcodec_flush_buffers(_codecContext);
        if (_fifo != null)
            ffmpeg.av_audio_fifo_reset(_fifo);

        _nextPtsInSamples = 0;
        _startPtsInitialized = false;

        while (_pending.Count > 0)
            _pending.Dequeue().Dispose();
    }

    /// <summary>
    /// Copies raw samples into a reusable input frame in the encoder's format. Assumes <paramref name="rawFrame"/> is
    /// laid out as the encoder expects: for planar formats, per-channel planes back to back; for packed, interleaved.
    /// </summary>
    private AudioFrame? BuildInputFrame(ReadOnlySpan<byte> rawFrame, int nbSamples)
    {
        _inputFrame ??= AudioFrame.CreateEmpty();
        _inputFrame.Wipe();

        _inputFrame.SampleFormat = _sampleFormat;
        _inputFrame.SampleRate = _sampleRate;
        _inputFrame.NbSamples = nbSamples;
        _inputFrame.SetDefaultChannelLayout(_channels);

        if (ffmpeg.av_frame_get_buffer(_inputFrame, 0) < 0 || ffmpeg.av_frame_make_writable(_inputFrame) < 0)
            return null;

        var planar = ffmpeg.av_sample_fmt_is_planar(_sampleFormat) != 0;
        var bytesPerSample = ffmpeg.av_get_bytes_per_sample(_sampleFormat);

        fixed (byte* src = rawFrame)
        {
            if (planar)
            {
                // Each channel occupies a contiguous plane of nbSamples * bytesPerSample bytes.
                var planeBytes = nbSamples * bytesPerSample;
                for (var ch = 0; ch < _channels; ch++)
                    Buffer.MemoryCopy(src + ch * planeBytes, _inputFrame.Pointer->data[(uint)ch], planeBytes, planeBytes);
            }
            else
            {
                // Interleaved: a single buffer of nbSamples * channels * bytesPerSample bytes.
                var totalBytes = (long)nbSamples * _channels * bytesPerSample;
                Buffer.MemoryCopy(src, _inputFrame.Pointer->data[0], totalBytes, Math.Min(totalBytes, rawFrame.Length));
            }
        }

        return _inputFrame;
    }

    /// <summary>
    /// Resamples the frame to the encoder format when it differs, then buffers it and encodes any complete frames.
    /// <paramref name="inputPts"/> is in TimeSpan ticks.
    /// </summary>
    public List<PooledMediaPacket> Encode(AudioFrame frame, long inputPts, int streamIndex, CancellationToken cancellationToken)
    {
        var packets = new List<PooledMediaPacket>();
        if (_codecContext == null || _fifo == null)
            throw new InvalidOperationException("Encoder not initialized");

        if (!_startPtsInitialized)
        {
            _startPtsInTicks = inputPts > 0 ? inputPts : 0;
            _startPtsInitialized = true;
        }

        if (frame.NbSamples <= 0)
            return packets;

        // Bring the frame into the encoder's format when needed (like VideoScale for video).
        var resampled = ResampleIfNeeded(frame);
        var source = resampled ?? frame;
        try
        {
            WriteToFifo(source);
            DrainFifo(packets, streamIndex, flushTail: false, cancellationToken);
        }
        finally
        {
            resampled?.Dispose();
        }

        return packets;
    }

    /// <summary>
    /// Converts <paramref name="frame"/> to the encoder's sample format / rate / channel layout, or returns null when
    /// it already matches. The returned frame is owned by the caller.
    /// </summary>
    private AudioFrame? ResampleIfNeeded(AudioFrame frame)
    {
        if (frame.SampleFormat == _sampleFormat && frame.SampleRate == _sampleRate && frame.Channels == _channels)
            return null;

        _resampler ??= new AudioResampler();
        _resampler.SetOutputFormat(_sampleFormat, _sampleRate, _channels);
        return _resampler.Convert(frame);
    }

    private void WriteToFifo(AudioFrame frame)
    {
        var samples = frame.NbSamples;
        if (samples <= 0)
            return;

        void** planes = stackalloc void*[_channels];
        for (uint ch = 0; ch < (uint)_channels; ch++)
            planes[ch] = frame.Pointer->data[ch];

        var written = ffmpeg.av_audio_fifo_write(_fifo, planes, samples);
        if (written < samples)
            _logger.LogWarning("Audio FIFO overflow: wrote {Written} of {Samples} samples", written, samples);
    }

    /// <summary> Flushes the resampler tail, the FIFO tail and the encoder's internal buffer. </summary>
    public List<PooledMediaPacket> Flush(int streamIndex, CancellationToken cancellationToken)
    {
        var packets = new List<PooledMediaPacket>();
        if (_codecContext == null || _fifo == null)
            return packets;

        // Drain any samples buffered inside the resampler first.
        var tail = _resampler?.Flush();
        if (tail != null)
        {
            using (tail)
                WriteToFifo(tail);
        }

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
            &frame->ch_layout, _channels == 2 ? MathHelper.AvChLayoutStereo : MathHelper.AvChLayoutMono);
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
                var outputPacket = PooledMediaPacket.Create(data, CodecType, streamIndex, timestamp, isKeyPacket: true);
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

    private void DisposeCodec()
    {
        _context?.Dispose();
        _context = null;
        _codecContext = null;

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
        _resampler?.Dispose();
        _resampler = null;
        _inputFrame?.Dispose();
        _inputFrame = null;
        _encoderPacket.Dispose();

        while (_pending.Count > 0)
            _pending.Dequeue().Dispose();
    }
}
