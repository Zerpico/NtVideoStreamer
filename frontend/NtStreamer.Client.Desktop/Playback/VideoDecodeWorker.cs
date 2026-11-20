using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FFmpeg.AutoGen;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed unsafe class VideoDecodeWorker : IDisposable
{
    private readonly MediaTrackInfo _track;
    private readonly PacketQueue _packets;
    private readonly Action<DecodedVideoFrame> _onFrame;
    private readonly Action<string> _onError;
    private readonly CancellationTokenSource _cts = new();

    private Task? _task;
    private AVCodecContext* _video;
    private AVFrame* _frame;
    private SwsContext* _sws;
    private int _swsWidth;
    private int _swsHeight;
    private AVPixelFormat _swsFormat;
    private double _lastPts;
    private double _lastPacketPts = double.NegativeInfinity;
    private double _frameDuration = 0.04;
    private bool _waitingForKeyframe;
    private bool _disposed;

    // sws_scale принимает массивы плоскостей; держим их между кадрами, а не аллоцируем 30 раз в секунду.
    private readonly byte*[] _destinationData = new byte*[4];
    private readonly int[] _destinationLines = new int[4];

    public VideoDecodeWorker(
        MediaTrackInfo track,
        PacketQueue packets,
        Action<DecodedVideoFrame> onFrame,
        Action<string> onError)
    {
        _track = track;
        _packets = packets;
        _onFrame = onFrame;
        _onError = onError;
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
            throw new InvalidOperationException("Video decoder not found");
        }

        _video = ffmpeg.avcodec_alloc_context3(codec);
        if (_video == null)
        {
            throw new InvalidOperationException("Failed to allocate video codec context");
        }

        _video->pkt_timebase = _track.TimeBase;

        // FFmpeg на Windows при создании декодерных потоков поднимает MS_VC_EXCEPTION
        // (0x406d1388) в thread-naming; процесс падает внутри avcodec_open2. До исправления
        // сборки FFmpeg декодируем в одном потоке - без создания нативных потоков.
        _video->thread_count = 1;

        int result = ffmpeg.avcodec_parameters_to_context(_video, _track.Parameters);
        if (result < 0)
        {
            throw new InvalidOperationException(ErrorText(result));
        }

        result = ffmpeg.avcodec_open2(_video, codec, null);
        if (result < 0)
        {
            throw new InvalidOperationException(ErrorText(result));
        }

        _frame = ffmpeg.av_frame_alloc();
        if (_frame == null)
        {
            throw new InvalidOperationException("Failed to allocate video frame");
        }

        _frameDuration = ResolveFrameDuration();
    }

    /// <summary>Длительность кадра для восстановления PTS, когда поток его не прислал.</summary>
    private double ResolveFrameDuration()
    {
        foreach (AVRational rate in new[] { _video->framerate, _track.Parameters->framerate })
        {
            if (rate.num <= 0 || rate.den <= 0)
                continue;

            double fps = rate.num / (double)rate.den;
            if (fps is > 0 and < 1000)
                return 1.0 / fps;
        }

        return 0.04;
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
                        Math.Abs(packet.PtsSeconds - _lastPacketPts) > 0.25)
                    {
                        ffmpeg.avcodec_flush_buffers(_video);
                        _waitingForKeyframe = !packet.IsKeyFrame;
                        _lastPts = double.NegativeInfinity;
                    }

                    if (_waitingForKeyframe)
                    {
                        if (!packet.IsKeyFrame)
                        {
                            continue;
                        }

                        _waitingForKeyframe = false;
                        ffmpeg.avcodec_flush_buffers(_video);
                        _lastPts = double.NegativeInfinity;
                    }

                    _lastPacketPts = packet.PtsSeconds;

                    while (true)
                    {
                        int send = ffmpeg.avcodec_send_packet(_video, packet.Packet);
                        if (send == ffmpeg.AVERROR(ffmpeg.EAGAIN))
                        {
                            // Выходной буфер полон: вычитываем кадры и повторяем отправку того же пакета, иначе кадр теряется.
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
        while (ffmpeg.avcodec_receive_frame(_video, _frame) >= 0)
        {
            HandleFrame();
            ffmpeg.av_frame_unref(_frame);
        }
    }

    private void HandleFrame()
    {
        var width = _frame->width;
        var height = _frame->height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var format = (AVPixelFormat)_frame->format;
        if (_sws == null || width != _swsWidth || height != _swsHeight || format != _swsFormat)
        {
            if (_sws != null)
            {
                ffmpeg.sws_freeContext(_sws);
            }

            _sws = ffmpeg.sws_getContext(
                width,
                height,
                format,
                width,
                height,
                AVPixelFormat.AV_PIX_FMT_BGRA,
                ffmpeg.SWS_POINT,
                null,
                null,
                null);

            _swsWidth = width;
            _swsHeight = height;
            _swsFormat = format;

            if (_sws == null)
            {
                return;
            }
        }

        double pts = ReadPts();
        byte[] pixels = ArrayPool<byte>.Shared.Rent(width * height * 4);
        var frame = new DecodedVideoFrame(pixels, width, height, pts);

        try
        {
            fixed (byte* destination = pixels)
            {
                _destinationData[0] = destination;
                _destinationData[1] = null;
                _destinationData[2] = null;
                _destinationData[3] = null;
                _destinationLines[0] = width * 4;
                _destinationLines[1] = 0;
                _destinationLines[2] = 0;
                _destinationLines[3] = 0;

                ffmpeg.sws_scale(
                    _sws,
                    _frame->data,
                    _frame->linesize,
                    0,
                    height,
                    _destinationData,
                    _destinationLines);
            }

            _onFrame(frame);
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    private double ReadPts()
    {
        long timestamp = _frame->best_effort_timestamp;
        if (timestamp == ffmpeg.AV_NOPTS_VALUE)
        {
            timestamp = _frame->pts;
        }

        if (timestamp == ffmpeg.AV_NOPTS_VALUE)
        {
            _lastPts = double.IsNegativeInfinity(_lastPts) ? 0 : _lastPts + _frameDuration;
            return _lastPts;
        }

        double timeBase = _track.TimeBase.den == 0
            ? 0.001
            : _track.TimeBase.num / (double)_track.TimeBase.den;
        _lastPts = timestamp * timeBase;
        return _lastPts;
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
        if (_sws != null)
        {
            ffmpeg.sws_freeContext(_sws);
            _sws = null;
        }

        if (_frame != null)
        {
            AVFrame* frame = _frame;
            ffmpeg.av_frame_free(&frame);
            _frame = null;
        }

        if (_video != null)
        {
            AVCodecContext* video = _video;
            ffmpeg.avcodec_free_context(&video);
            _video = null;
        }
    }

    private static string ErrorText(int code)
    {
        var buffer = stackalloc byte[256];
        ffmpeg.av_strerror(code, buffer, 256);
        return Marshal.PtrToStringUTF8((IntPtr)buffer) ?? $"FFmpeg error {code}";
    }
}
