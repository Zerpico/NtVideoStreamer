using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.Demuxer.Helpers;
using NtStreamer.Codec.Scaler;
using NtStreamer.Codec.Models;
using NtStreamer.Codec.Types;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Codec.Demuxer.FFmpegUtils;

namespace NtStreamer.Codec.Encoder;

/// <summary>
/// Аудио-энкодер, используемый в AudioTranscoder (AudioFrame)
/// При несовпадении формата/rate/каналов сначала ресемплит аудио данные
/// Сэмплы буферизуются в AVAudioFifo ради кадров фиксированного размера. AAC/MP3/Opus.
/// </summary>
internal sealed unsafe class AudioEncoder : IAudioEncoder
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;

    private AvCodecContextWrapper? _context;
    private AVCodecContext* _codecContext;
    private AVAudioFifo* _fifo;
    private readonly FfMediaPacket _encoderPacket = FfMediaPacket.AllocateEmpty();

    // Lazily created; converts input frames to the encoder's format only when they differ (mirrors VideoScale).
    private AudioResampler? _resampler;

    // Reusable input frame for IAudioEncoder.Encode.
    private AudioFrame? _inputFrame;

    private int _sampleRate;
    private int _channels;
    private int _frameSize;
    private AVSampleFormat _sampleFormat = AVSampleFormat.AV_SAMPLE_FMT_FLTP;

    // Anchor encoded sample positions to hardware capture times. Packets may arrive
    // later than the input block (FIFO, resampling, AAC encoder delay).
    private readonly Queue<(long Sample, long Ticks)> _captureAnchors = new();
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

    // Sample format, который энкодер ждёт на входе.
    public AVSampleFormat SampleFormat => _sampleFormat;

    public int SampleRate => _sampleRate;

    public int Channels => _channels;

    public CodecType CodecType { get; private set; } = CodecType.NONE;

    /// <summary>Extradata кодека (например AAC AudioSpecificConfig) от энкодера, либо пусто.</summary>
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

        _sampleRate = parameter.AudioParameter.SampleRate.Hz;
        _channels = parameter.AudioParameter.Channels;
        CodecType = parameter.Codec.ToCodecType();

        _context = EncoderFactory.CreateAudioEncoderContext(_loggerFactory, parameter, out _sampleFormat, out _frameSize);
        _codecContext = _context.Pointer;

        _fifo = ffmpeg.av_audio_fifo_alloc(_sampleFormat, _channels, _frameSize * 4);
        if (_fifo == null)
            throw new InvalidOperationException("Failed to allocate audio FIFO");

        _nextPtsInSamples = 0;
        _startPtsInTicks = 0;
        _startPtsInitialized = false;
        _captureAnchors.Clear();
    }

    /// <summary>
    /// Кусок PCM в его собственном формате: в формат энкодера его приводит ресемплер.
    /// Отдаёт все пакеты, которые набрались в FIFO: из одного куска их может выйти 0..N.
    /// </summary>
    IReadOnlyList<PooledMediaPacket> IAudioEncoder.Encode(CapturedAudio audio)
    {
        if (_codecContext == null)
            return [];

        var (format, bytesPerSample) = audio.Format.Codec.ToSampleFormat();
        var channels = audio.Format.Channels;
        if (channels <= 0)
            return [];

        var nbSamples = audio.Data.Length / (bytesPerSample * channels);
        if (nbSamples <= 0)
            return [];

        var frame = BuildInputFrame(audio.Data, nbSamples, format, bytesPerSample, audio.Format.SampleRate.Hz, channels);
        if (frame == null)
            return [];

        if (audio.IsMonotonicTimestamp)
        {
            var sample = _nextPtsInSamples + ffmpeg.av_audio_fifo_size(_fifo);
            _captureAnchors.Enqueue((sample, audio.Timestamp.Ticks));
        }
        return Encode(frame, audio.Timestamp.Ticks, streamIndex: 0, CancellationToken.None);
    }

    IReadOnlyList<PooledMediaPacket> IMediaEncoder.Flush() => Flush(streamIndex: 0, CancellationToken.None);

    void IMediaEncoder.Reset()
    {
        if (_codecContext != null)
            ffmpeg.avcodec_flush_buffers(_codecContext);
        if (_fifo != null)
            ffmpeg.av_audio_fifo_reset(_fifo);

        _startPtsInitialized = false;
        _captureAnchors.Clear();
    }

    /// <summary>
    /// Копирует сырые сэмплы в переиспользуемый input-кадр в формате <paramref name="format"/>. rawFrame
    /// разложен по нему: для planar - плоскости по каналам подряд, для packed - interleaved.
    /// <paramref name="bytesPerSample"/> = 3 - упакованный S24, расширяется до S32.
    /// </summary>
    private AudioFrame? BuildInputFrame(
        ReadOnlySpan<byte> rawFrame, int nbSamples, AVSampleFormat format, int bytesPerSample, int sampleRate, int channels)
    {
        _inputFrame ??= AudioFrame.CreateEmpty();
        _inputFrame.Wipe();

        _inputFrame.SampleFormat = format;
        _inputFrame.SampleRate = sampleRate;
        _inputFrame.NbSamples = nbSamples;
        _inputFrame.SetDefaultChannelLayout(channels);

        if (ffmpeg.av_frame_get_buffer(_inputFrame, 0) < 0 || ffmpeg.av_frame_make_writable(_inputFrame) < 0)
            return null;

        var planar = ffmpeg.av_sample_fmt_is_planar(format) != 0;

        fixed (byte* src = rawFrame)
        {
            if (planar)
            {
                // Each channel occupies a contiguous plane of nbSamples * bytesPerSample bytes.
                var planeBytes = nbSamples * bytesPerSample;
                for (var ch = 0; ch < channels; ch++)
                    Buffer.MemoryCopy(src + ch * planeBytes, _inputFrame.Pointer->data[(uint)ch], planeBytes, planeBytes);
            }
            else if (bytesPerSample == 3)
            {
                // Packed S24 -> S32: старшие три байта, младший нулевой.
                var count = nbSamples * channels;
                var dst = _inputFrame.Pointer->data[0];
                for (int i = 0, j = 0; i < count * 3; i += 3, j += 4)
                {
                    dst[j] = 0;
                    dst[j + 1] = src[i];
                    dst[j + 2] = src[i + 1];
                    dst[j + 3] = src[i + 2];
                }
            }
            else
            {
                // Interleaved: a single buffer of nbSamples * channels * bytesPerSample bytes.
                var totalBytes = (long)nbSamples * channels * bytesPerSample;
                Buffer.MemoryCopy(src, _inputFrame.Pointer->data[0], totalBytes, Math.Min(totalBytes, rawFrame.Length));
            }
        }

        return _inputFrame;
    }

    /// <summary>
    /// Ресемплит кадр к формату энкодера, если отличается, кладёт в FIFO и кодирует готовые кадры.
    /// inputPts - в тиках TimeSpan.
    /// </summary>
    public List<PooledMediaPacket> Encode(AudioFrame frame, long inputPts, int streamIndex, CancellationToken cancellationToken)
    {
        var packets = new List<PooledMediaPacket>();
        if (_codecContext == null || _fifo == null)
            throw new InvalidOperationException("Encoder not initialized");

        if (!_startPtsInitialized)
        {
            // Счётчик сэмплов после Reset не обнуляется (не все энкодеры сбрасывают очередь меток),
            // поэтому база сдвигается на уже насчитанное.
            _startPtsInTicks = (inputPts > 0 ? inputPts : 0) - SamplesToDurationTicks(_nextPtsInSamples);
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
    /// Конвертит кадр к sample format / rate / channel layout энкодера, либо null, если уже совпадает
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

    /// <summary>Сбрасывает хвост ресемплера, FIFO и внутренний буфер энкодера </summary>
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
        ffmpeg.av_channel_layout_default(&frame->ch_layout, Math.Max(1, _channels));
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

                long packetPts = _encoderPacket.Pointer->pts;
                var timestamp = packetPts == ffmpeg.AV_NOPTS_VALUE
                    ? TimeSpan.FromTicks(SamplesToTicks(_nextPtsInSamples))
                    : TimeSpan.FromTicks(SamplesToTicks(packetPts));
                var outputPacket = PooledMediaPacket.Create(data, CodecType, streamIndex, timestamp, isKeyPacket: true);
                outputPacket.Duration = TimeSpan.FromTicks(SamplesToDurationTicks(
                    _encoderPacket.Pointer->duration > 0 ? _encoderPacket.Pointer->duration : _frameSize));
                packets.Add(outputPacket);
            }

            ffmpeg.av_packet_unref(_encoderPacket);
        }
    }

    private long SamplesToTicks(long samples)
    {
        while (_captureAnchors.TryPeek(out var anchor) && anchor.Sample <= samples)
        {
            _startPtsInTicks = anchor.Ticks - SamplesToDurationTicks(anchor.Sample);
            _captureAnchors.Dequeue();
        }
        return Math.Max(0, _startPtsInTicks + SamplesToDurationTicks(samples));
    }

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
    }
}
