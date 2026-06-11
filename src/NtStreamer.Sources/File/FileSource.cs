using FFmpeg.AutoGen;
using NtStreamer.Codec.Helpers;
using NtStreamer.Core.Media;
using NtStreamer.Sources.FFmpegUtils;
using NtStreamer.Sources.Types;

namespace NtStreamer.Sources.File;

public unsafe class FileSource : IDisposable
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

    private AVFormatContext* _fmtCtx;
    private AVPacket* _packet;

    private bool _isDisposed;
    private Dictionary<int, IntPtr> _bsfContexts = new();
    private TimeSpan _duration;
    private TimeSpan _startTime;
    private readonly List<MediaStream> _streams = [];

    public FileSource(string filePath)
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

        FillStreams();
        FillFilters();

        _packet = ffmpeg.av_packet_alloc();
    }

    public void Dispose()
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
        _isDisposed = true;
    }

    private void FillStreams()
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

    private void FillFilters()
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
        try
        {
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
                        var filteredPacket = ffmpeg.av_packet_alloc();
                        while (ffmpeg.av_bsf_receive_packet(bsf, filteredPacket) == 0)
                        {
                            var codec = _streams[filteredPacket->stream_index].CodecId;
                            var readPacket = PooledMediaPacket.Create(new ReadOnlySpan<byte>(filteredPacket->data, filteredPacket->size),
                            Convert(codec), 0, GetTicksFromPacket(filteredPacket->time_base, filteredPacket->pts),
                            (filteredPacket->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0);

                            ffmpeg.av_packet_unref(filteredPacket);
                            readPackets.Enqueue(readPacket);
                        }
                        ffmpeg.av_packet_free(&filteredPacket);
                    }

                }
                else
                {
                    unsafe
                    {
                        var codec = _streams[_packet->stream_index].CodecId;
                        var readPacket = PooledMediaPacket.Create(new ReadOnlySpan<byte>(_packet->data, _packet->size),
                        Convert(codec), 0, GetTicksFromPacket(_packet->time_base, _packet->pts),
                        (_packet->flags & ffmpeg.AV_PKT_FLAG_KEY) > 0);
                        readPackets.Enqueue(readPacket);
                    }
                }

                while (readPackets.Count > 0)
                {
                    yield return readPackets.Dequeue();
                }
            }
        }
        finally
        {
            while (readPackets.Count > 0)
            {
                readPackets.Dequeue().Dispose();
            }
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
            _ => CodecType.NONE
        };
    }

}