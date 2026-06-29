using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Codec.Helpers;
using NtStreamer.Codec.Media;
using NtStreamer.Core.Media;
using NtStreamer.Sources.FFmpegUtils;
using NtStreamer.Sources.Types;

namespace NtStreamer.Sources.File;

public class FileSource : IMediaProducer
{
    private static readonly Dictionary<string, string> _videoFormatOpt = new()
    {
        // General
        { "probesize",          (50 * (long)1024 * 1024).ToString() },
        { "analyzeduration",    (10 * (long)1000 * 1000).ToString() },

        // HTTP
        { "reconnect",          "1" }, // auto reconnect after disconnect before EOF
        { "reconnect_streamed", "1" }, // auto reconnect streamed / non seekable streams (this can cause issues with HLS ts segments - disable this or http_persistent)
        { "reconnect_delay_max","7" }, // max reconnect delay in seconds after which to give up
        { "user_agent",         "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/92.0.4515.159 Safari/537.36" },

        // HLS
        { "http_persistent",    "0" }, // Disables keep alive for HLS - mainly when use reconnect_streamed and non-live HLS streams

        // RTSP
        { "rtsp_transport",     "tcp" },
    };

    private unsafe AVFormatContext* _fmtCtx;
    private unsafe AVPacket* _packet, _filteredPacket;

    private bool _isDisposed;
    private Dictionary<int, IntPtr> _bsfContexts = new();
    private Dictionary<int, TimeSpan> _initTimeSpans = new();
    private Dictionary<int, TimeSpan> _lastTimeSpans = new();
    private TimeSpan _duration;
    private TimeSpan _startTime;
    private readonly List<MediaStream> _streams = [];
    private MediaChannel? _channel;
    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private readonly ILogger<FileSource> _logger;

    public string Path { get; init; }

    public IReadOnlyList<MediaTrack> Tracks { get; }

    public FileSource(string path, string filePath, ILogger<FileSource>? logger = null)
    {
        _logger = logger ?? NullLogger<FileSource>.Instance;
        Path = path;
        unsafe
        {
            AVDictionary* avopt = null;
            foreach (var optKv in _videoFormatOpt)
                ffmpeg.av_dict_set(&avopt, optKv.Key, optKv.Value, 0);

            fixed (AVFormatContext** fmtCtxPtr = &_fmtCtx)
            {
                ffmpeg.avformat_open_input(fmtCtxPtr, filePath, null, avopt == null ? null : &avopt)
                    .ThrowIfError("An error occurred while opening the file");
            }

            ffmpeg.avformat_find_stream_info(_fmtCtx, null)
                .ThrowIfError("Cannot find stream info");
        }

        FillStreams();
        FillFilters();

        List<MediaTrack> mediaTracks = new();

        var videoStream = _streams.FirstOrDefault(s => s.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO);
        if (videoStream == null) throw new InvalidOperationException("No video stream found in the file");

        VideoTrack videoTrack;
        if (videoStream.CodecId == AVCodecID.AV_CODEC_ID_H264)
            videoTrack = new H264Track()
            {
                Index = videoStream.StreamIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
                PacketizationMode = 1,
            };
        else if (videoStream.CodecId == AVCodecID.AV_CODEC_ID_HEVC)
            videoTrack = new H265Track()
            {
                Index = videoStream.StreamIndex,
                TrackId = "trackID=0",
                TimebaseNum = 1,
                TimebaseDen = 90000,
            };
        else
            throw new NotSupportedException($"Video codec {videoStream.CodecId} is not supported");

        mediaTracks.Add(videoTrack);
        foreach (var stream in _streams)
        {
            _initTimeSpans[stream.StreamIndex] = TimeSpan.Zero;
            _lastTimeSpans[stream.StreamIndex] = TimeSpan.Zero;
        }


        var audioStream = _streams.FirstOrDefault(s => s.CodecType == AVMediaType.AVMEDIA_TYPE_AUDIO);
        if (audioStream != null && audioStream.CodecId == AVCodecID.AV_CODEC_ID_AAC)
        {
            var audioTrack = new AACTrack()
            {
                Index = audioStream.StreamIndex,
                TrackId = "trackID=1",
            };
            unsafe
            {
                audioTrack.Configure((audioStream as AudioStream).SampleRate, (audioStream as AudioStream).Channels, new Span<byte>(audioStream.ExtraData, audioStream.ExtraDataSize).ToArray());
            }
            mediaTracks.Add(audioTrack);
        }

        Tracks = mediaTracks;
        unsafe
        {
            _packet = ffmpeg.av_packet_alloc();
            _filteredPacket = ffmpeg.av_packet_alloc();
        }
    }

    public unsafe void Dispose()
    {
        if (_isDisposed) return;
        foreach (var bsf in _bsfContexts)
        {
            AVBSFContext* bsfContext = (AVBSFContext*)bsf.Value;
            if (bsfContext != null)
                ffmpeg.av_bsf_free(&bsfContext);
        }

        if (_fmtCtx != null)
        {
            fixed (AVFormatContext** fmtCtxPtr = &_fmtCtx)
                ffmpeg.avformat_close_input(fmtCtxPtr);
        }

        fixed (AVPacket** p1 = &_packet, p2 = &_filteredPacket)
        {
            ffmpeg.av_packet_free(p1);
            ffmpeg.av_packet_free(p2);
        }
        _isDisposed = true;
    }

    private unsafe void FillStreams()
    {
        if (_streams.Count >= _fmtCtx->nb_streams)
            return;

        _duration = _fmtCtx->duration != ffmpeg.AV_NOPTS_VALUE
            ? _fmtCtx->duration.ToTimeSpan(new AVRational { num = 1, den = ffmpeg.AV_TIME_BASE })
            : TimeSpan.Zero;

        _startTime = _fmtCtx->start_time != ffmpeg.AV_NOPTS_VALUE
            ? _fmtCtx->start_time.ToTimeSpan(new AVRational { num = 1, den = ffmpeg.AV_TIME_BASE })
            : TimeSpan.Zero;

        int i = _streams.Count;
        for (; i < _fmtCtx->nb_streams; i++)
        {
            var stream = _fmtCtx->streams[i]->codecpar->codec_type switch
            {
                AVMediaType.AVMEDIA_TYPE_VIDEO => new VideoStream(_fmtCtx->streams[i], _duration, _startTime),
                AVMediaType.AVMEDIA_TYPE_AUDIO => new AudioStream(_fmtCtx->streams[i], _duration, _startTime),
                _ => new MediaStream(_fmtCtx->streams[i], _duration, _startTime)
            };

            //stream.Pointer->discard = AVDiscard.; // disabled by default
            _fmtCtx->streams[i]->discard = AVDiscard.AVDISCARD_NONE;
            _streams.Add(stream);
        }
    }

    private unsafe void FillFilters()
    {
        foreach (var videoStream in _streams.Where(x => x.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO))
        {
            // Create a bitstream filter for converting MP4/H.264(5) to Annex B format
            var filterName = videoStream.CodecId switch
            {
                AVCodecID.AV_CODEC_ID_H264 => "h264_mp4toannexb",
                AVCodecID.AV_CODEC_ID_HEVC => "hevc_mp4toannexb",
                _ => string.Empty
            };
            if (string.IsNullOrEmpty(filterName))
                continue;

            var bsf = ffmpeg.av_bsf_get_by_name(filterName);
            if (bsf == null)
                continue;

            AVBSFContext* bsfContext = null;

            if (ffmpeg.av_bsf_alloc(bsf, &bsfContext) != 0)
                continue;

            // Copy the codec parameters to the filter context
            if (ffmpeg.avcodec_parameters_copy(bsfContext->par_in, videoStream.CodecPair) != 0)
                throw new FFmpegException("Failed to copy codec parameters to filter.");

            if (ffmpeg.av_bsf_init(bsfContext) != 0)
                throw new FFmpegException("Failed to initialize bitstream filter.");

            _bsfContexts[videoStream.StreamIndex] = (IntPtr)bsfContext;
        }
    }

    public async IAsyncEnumerable<PooledMediaPacket> ReadPacketsAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        Queue<PooledMediaPacket> readPackets = new(2);

        while (!token.IsCancellationRequested)
        {
            // Read the next packet from the file (blocking call, but runs in its own task)
            int result;
            unsafe
            {
                result = ffmpeg.av_read_frame(_fmtCtx, _packet);
            }
            if (result < 0)
            {
                if (result == ffmpeg.AVERROR_EOF)
                {
                    Console.WriteLine("End of file reached.");
                    unsafe
                    {
                        ffmpeg.av_seek_frame(_fmtCtx, -1, 0, ffmpeg.AVSEEK_FLAG_BACKWARD);
                        foreach (var pkt in _lastTimeSpans)
                        {
                            AVRational p;
                            if (_streams[pkt.Key] is VideoStream v)
                                p = v.FrameRate;
                            else p = _streams[pkt.Key].Timebase;
                            _initTimeSpans[pkt.Key] = pkt.Value + MathHelper.ToTimeSpan(1, MathHelper.ToDouble(p));
                        }
                    }
                    continue;
                }
                else
                {
                    Console.WriteLine($"Error reading frame: {result}");
                }
                break;
            }

            IntPtr bsfPtr;
            unsafe
            {
                _bsfContexts.TryGetValue(_packet->stream_index, out bsfPtr);
            }

            if (bsfPtr != IntPtr.Zero)
            {
                unsafe
                {
                    var bsf = (AVBSFContext*)bsfPtr;
                    if (ffmpeg.av_bsf_send_packet(bsf, _packet) != 0)
                    {
                        Console.WriteLine("Failed to send packet to bitstream filter.");
                        ffmpeg.av_packet_unref(_packet);
                        continue;
                    }

                    // Receive the filtered packet (now in Annex B format)
                    while (ffmpeg.av_bsf_receive_packet(bsf, _filteredPacket) == 0)
                    {
                        var lastPts = MathHelper.ToTimeSpan(_filteredPacket->pts, _streams[_filteredPacket->stream_index].Timebase);
                        _lastTimeSpans[_filteredPacket->stream_index] = lastPts + _initTimeSpans[_filteredPacket->stream_index];

                        var codec = _streams[_filteredPacket->stream_index].CodecId;
                        var readPacket = PooledMediaPacket.Create(new ReadOnlySpan<byte>(_filteredPacket->data, _filteredPacket->size),
                            Convert(codec), _packet->stream_index, _lastTimeSpans[_filteredPacket->stream_index],
                            (_filteredPacket->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0);

                        //  _initTimeSpans[_filteredPacket->stream_index] = _initTimeSpans[_filteredPacket->stream_index] + lastPts;
                        ffmpeg.av_packet_unref(_filteredPacket);
                        readPackets.Enqueue(readPacket);
                    }
                    //ffmpeg.av_packet_free(&filteredPacket);
                }
            }
            else
            {
                unsafe
                {
                    var lastPts = MathHelper.ToTimeSpan(_packet->pts, _streams[_packet->stream_index].Timebase);
                    _lastTimeSpans[_packet->stream_index] = lastPts;

                    //_initTimeSpans[_packet->stream_index] = lastPts;
                    var codec = _streams[_packet->stream_index].CodecId;
                    var readPacket = PooledMediaPacket.Create(new ReadOnlySpan<byte>(_packet->data, _packet->size),
                        Convert(codec), _packet->stream_index, lastPts,
                        (_packet->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0);

                    //_initTimeSpans[_packet->stream_index] = _initTimeSpans[_packet->stream_index] + lastPts;
                    ffmpeg.av_packet_unref(_packet);
                    readPackets.Enqueue(readPacket);
                }
            }

            while (readPackets.Count > 0)
            {
                yield return readPackets.Dequeue();
            }
        }


        while (readPackets.Count > 0)
        {
            readPackets.Dequeue().Dispose();
        }
    }

    private long GetTicksFromPacket(AVRational timebase, long pts)
    {
        var ts = ffmpeg.av_q2d(timebase);
        return (long)(ts * TimeSpan.TicksPerSecond * pts);
    }

    private CodecType Convert(AVCodecID codec)
    {
        return codec switch
        {
            AVCodecID.AV_CODEC_ID_H264 => CodecType.H264,
            AVCodecID.AV_CODEC_ID_HEVC => CodecType.HEVC,
            AVCodecID.AV_CODEC_ID_AAC => CodecType.AAC,
            _ => CodecType.NONE
        };
    }

    public async Task StartAsync(MediaChannel channel, CancellationToken cancellationToken)
    {
        _channel = channel;
        _runCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runTask = Task.Factory.StartNew(
            () => RunLoop(_runCts.Token),
            _runCts.Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap();

        _logger.LogInformation(
            "File Source started on '{Path}' ({CodecType})",
            Path, Tracks.First().CodecType);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try { _runCts?.Cancel(); }
        catch (ObjectDisposedException) { }

        if (_runTask != null)
        {
            try { await _runTask.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _logger.LogWarning(ex, "Generator stop wait failed"); }
        }
        Dispose();
        _channel = null;
    }

    private async Task RunLoop(CancellationToken ct)
    {
        var videoTrack = Tracks.First(t => t is VideoTrack vt);

        await foreach (var pkt in ReadPacketsAsync(ct).WithCancellation(ct))
        {
            if (_channel == null) break;

            try
            {
                if (!(pkt.CodecType == CodecType.H264 || pkt.CodecType == CodecType.HEVC || pkt.CodecType == CodecType.AAC))
                {
                    pkt.Dispose();
                    continue;
                }
                // await Task.Delay(1, ct);

                //pkt.StreamIndex = videoTrack.Index;

                if (pkt.StreamIndex == videoTrack.Index && pkt.IsKeyPacket)
                {
                    Console.WriteLine($"Key packet: {pkt.Timestamp}");
                    videoTrack.TryUpdateFromAccessUnit(pkt.Data);
                }

                // Передаём канал «как есть»: refcount=1 от Create() уйдёт к каналу,
                // канал сам распределит +1 на каждого подписчика.
                _channel.Publish(pkt);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to publish packet from file source");
                break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await ((IMediaProducer)this).StopAsync(CancellationToken.None).ConfigureAwait(false);
        _runCts?.Dispose();
        _runCts = null;
    }
}