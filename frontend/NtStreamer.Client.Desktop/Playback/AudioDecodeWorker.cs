using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FFmpeg.AutoGen;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed unsafe class AudioDecodeWorker : IDisposable
{
    private const int OutputRate = 48000;
    private const int OutputChannels = 2;
    private const int BytesPerSample = 2;
    private const int PlaneCount = 8;

    private readonly MediaTrackInfo _track;
    private readonly PacketQueue _packets;
    private readonly Action<DecodedAudioFrame> _onFrame;
    private readonly Action<string> _onError;
    private readonly CancellationTokenSource _cts = new();

    private Task? _task;
    private AVCodecContext* _audio;
    private AVFrame* _frame;
    private SwrContext* _swr;
    private AVRational _timeBase;
    private double _lastPts;
    private double _lastPacketPts = double.NegativeInfinity;
    private int _swrInputRate;
    private int _swrInputChannels;
    private AVSampleFormat _swrInputFormat;
    private bool _disposed;

    public AudioDecodeWorker(
        MediaTrackInfo track,
        PacketQueue packets,
        Action<DecodedAudioFrame> onFrame,
        Action<string> onError)
    {
        _track = track;
        _packets = packets;
        _onFrame = onFrame;
        _onError = onError;
        _timeBase = track.TimeBase;
    }

    public void Start()
    {
        Open();
        _task = Task.Run(() => RunAsync(_cts.Token));
    }

    private void Open()
    {
        AVCodec* codec = ffmpeg.avcodec_find_decoder(_track.CodecId);
        if (codec == null)
        {
            throw new InvalidOperationException("Audio decoder not found");
        }

        _audio = ffmpeg.avcodec_alloc_context3(codec);
        if (_audio == null)
        {
            throw new InvalidOperationException("Failed to allocate audio codec context");
        }

        _audio->pkt_timebase = _track.TimeBase;
        int result = ffmpeg.avcodec_parameters_to_context(_audio, _track.Parameters);
        if (result < 0)
        {
            throw new InvalidOperationException(ErrorText(result));
        }

        result = ffmpeg.avcodec_open2(_audio, codec, null);
        if (result < 0)
        {
            throw new InvalidOperationException(ErrorText(result));
        }

        _frame = ffmpeg.av_frame_alloc();
        if (_frame == null)
        {
            throw new InvalidOperationException("Failed to allocate audio frame");
        }
    }

    private void RunAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!_packets.TryDequeue(out CompressedPacket? packet, 50, ct))
                {
                    if (_packets.IsCompleted)
                    {
                        break;
                    }

                    continue;
                }

                if (packet is null)
                {
                    continue;
                }

                try
                {
                    if (!double.IsNegativeInfinity(_lastPacketPts) &&
                        Math.Abs(packet.PtsSeconds - _lastPacketPts) > 0.5)
                    {
                        ffmpeg.avcodec_flush_buffers(_audio);
                    }

                    _lastPacketPts = packet.PtsSeconds;

                    while (true)
                    {
                        int send = ffmpeg.avcodec_send_packet(_audio, packet.Packet);
                        if (send == ffmpeg.AVERROR(ffmpeg.EAGAIN))
                        {
                            ReceiveFrames();
                            continue;
                        }

                        if (send < 0)
                            break;

                        ReceiveFrames();
                        break;
                    }
                }
                finally
                {
                    packet.Dispose();
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!ct.IsCancellationRequested)
            {
                _onError(exception.Message);
            }
        }
    }

    private void ReceiveFrames()
    {
        while (ffmpeg.avcodec_receive_frame(_audio, _frame) >= 0)
        {
            HandleFrame();
            ffmpeg.av_frame_unref(_frame);
        }
    }

    private void HandleFrame()
    {
        int inputRate = _frame->sample_rate;
        int inputChannels = _frame->ch_layout.nb_channels;
        var inputFormat = (AVSampleFormat)_frame->format;

        if (inputRate <= 0)
        {
            inputRate = _audio->sample_rate;
        }

        if (inputChannels <= 0)
        {
            inputChannels = _audio->ch_layout.nb_channels;
        }

        if (inputRate <= 0 || inputChannels <= 0)
        {
            return;
        }

        EnsureResampler(inputFormat, inputRate, inputChannels);

        long delay = ffmpeg.swr_get_delay(_swr, inputRate);
        int outputSamples = (int)ffmpeg.av_rescale_rnd(
            delay + _frame->nb_samples,
            OutputRate,
            inputRate,
            AVRounding.AV_ROUND_UP);

        if (outputSamples <= 0)
        {
            return;
        }

        byte[] pcm = ArrayPool<byte>.Shared.Rent(outputSamples * OutputChannels * BytesPerSample);
        int converted;

        fixed (byte* destination = pcm)
        {
            byte** destinationPlanes = stackalloc byte*[1];
            destinationPlanes[0] = destination;

            byte** sourcePlanes = stackalloc byte*[PlaneCount];
            for (uint i = 0; i < PlaneCount; i++)
            {
                sourcePlanes[i] = _frame->data[i];
            }

            converted = ffmpeg.swr_convert(
                _swr,
                destinationPlanes,
                outputSamples,
                sourcePlanes,
                _frame->nb_samples);
        }

        if (converted < 0)
        {
            ArrayPool<byte>.Shared.Return(pcm);
            throw new InvalidOperationException(ErrorText(converted));
        }

        int length = converted * OutputChannels * BytesPerSample;
        if (length <= 0)
        {
            ArrayPool<byte>.Shared.Return(pcm);
            return;
        }

        double duration = converted / (double)OutputRate;
        double pts = ReadPts(duration);
        var frame = new DecodedAudioFrame(pcm, length, pts, duration);

        try
        {
            _onFrame(frame);
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    private void EnsureResampler(
        AVSampleFormat inputFormat,
        int inputRate,
        int inputChannels)
    {
        if (_swr != null &&
            inputFormat == _swrInputFormat &&
            inputRate == _swrInputRate &&
            inputChannels == _swrInputChannels)
        {
            return;
        }

        DisposeResampler();

        _swr = ffmpeg.swr_alloc();
        if (_swr == null)
        {
            throw new InvalidOperationException("Failed to allocate resampler");
        }

        AVChannelLayout inputLayout;
        ffmpeg.av_channel_layout_default(&inputLayout, inputChannels);

        AVChannelLayout outputLayout;
        ffmpeg.av_channel_layout_default(&outputLayout, OutputChannels);

        ffmpeg.av_opt_set_chlayout(_swr, "in_chlayout", &inputLayout, 0);
        ffmpeg.av_opt_set_chlayout(_swr, "out_chlayout", &outputLayout, 0);
        ffmpeg.av_opt_set_int(_swr, "in_sample_rate", inputRate, 0);
        ffmpeg.av_opt_set_int(_swr, "out_sample_rate", OutputRate, 0);
        ffmpeg.av_opt_set_sample_fmt(_swr, "in_sample_fmt", inputFormat, 0);
        ffmpeg.av_opt_set_sample_fmt(
            _swr, "out_sample_fmt", AVSampleFormat.AV_SAMPLE_FMT_S16, 0);

        int result = ffmpeg.swr_init(_swr);
        if (result < 0)
        {
            DisposeResampler();
            throw new InvalidOperationException(ErrorText(result));
        }

        _swrInputFormat = inputFormat;
        _swrInputRate = inputRate;
        _swrInputChannels = inputChannels;
    }

    private void DisposeResampler()
    {
        if (_swr != null)
        {
            SwrContext* swr = _swr;
            ffmpeg.swr_free(&swr);
            _swr = null;
        }

        _swrInputFormat = AVSampleFormat.AV_SAMPLE_FMT_NONE;
        _swrInputRate = 0;
        _swrInputChannels = 0;
    }

    private double ReadPts(double duration)
    {
        long timestamp = _frame->best_effort_timestamp;
        if (timestamp == ffmpeg.AV_NOPTS_VALUE)
        {
            timestamp = _frame->pts;
        }

        if (timestamp == ffmpeg.AV_NOPTS_VALUE)
        {
            double fallback = double.IsNegativeInfinity(_lastPts) ? 0 : _lastPts;
            _lastPts = fallback + duration;
            return fallback;
        }

        double timeBase = _timeBase.den == 0
            ? 0.001
            : _timeBase.num / (double)_timeBase.den;
        double pts = timestamp * timeBase;
        _lastPts = pts + duration;
        return pts;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();

        try
        {
            _task?.Wait(500);
        }
        catch
        {
        }

        Cleanup();
    }

    private void Cleanup()
    {
        DisposeResampler();

        if (_frame != null)
        {
            AVFrame* frame = _frame;
            ffmpeg.av_frame_free(&frame);
            _frame = null;
        }

        if (_audio != null)
        {
            AVCodecContext* audio = _audio;
            ffmpeg.avcodec_free_context(&audio);
            _audio = null;
        }
    }

    private static string ErrorText(int code)
    {
        var buffer = stackalloc byte[256];
        ffmpeg.av_strerror(code, buffer, 256);
        return Marshal.PtrToStringUTF8((IntPtr)buffer) ?? $"FFmpeg error {code}";
    }
}
