using FFmpeg.AutoGen;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Demuxer.Helpers;
using NtStreamer.Codec.Types;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Demuxer;

public unsafe class DemuxerMediaInfoBuilder : IMediaFileBuilder
{
    /// <summary>Ширина генерируемого JPEG-превью; высота считается по аспекту источника</summary>
    private const int ThumbnailWidth = 320;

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

    // Маппинг внутреннего имени FFmpeg -> короткое читаемое название
    private static readonly Dictionary<string, string> FormatShortNames = new()
    {
        {"mov",       "mp4"},      // mov,mp4,m4a,3gp,3g2,mj2 -> MP4
        {"mp4",       "mp4"},
        {"m4a",       "m4a"},
        {"3gp",       "3gp"},
        {"matroska",  "mkv"},
        {"webm",      "webm"},
        {"avi",       "avi"},
        {"flv",       "flv"},
        {"mpegts",    "mpegts"},
        {"mpeg",      "mpeg"},
        {"wav",       "wav"},
        {"mp3",       "mp3"},
        {"ogg",       "ogg"},
        {"opus",      "opus"},
        {"flac",      "flac"},
        {"aac",       "aac"},
        {"asf",       "asf/wmw"},
        {"wmv",       "wmv"},
        {"wma",       "wma"},
        {"mxf",       "mxf"},
        {"gif",       "gif"},
        {"png_pipe",  "png"},
        {"jpeg_pipe", "jpeg"},
    };

    public MediaFileInfo? Build(string filepath)
    {
        string path = filepath.Trim('/').Trim('\\');
        AVFormatContext* fmtCtx = null;

        AVDictionary* avopt = null;
        foreach (var optKv in _videoFormatOpt)
            ffmpeg.av_dict_set(&avopt, optKv.Key, optKv.Value, 0);

        try
        {
            var ret = ffmpeg.avformat_open_input(&fmtCtx, path, null, avopt == null ? null : &avopt);
            if (ret != 0)
                return null;

            ret = ffmpeg.avformat_find_stream_info(fmtCtx, null);
            if (ret != 0)
                return null;

            var filename = fmtCtx->url != null ? new IntPtr(fmtCtx->url).Utf8ToString() : string.Empty;
            var name = !string.IsNullOrEmpty(filename) ? Path.GetFileName(filename) : Path.GetFileName(filepath);

            return new MediaFileInfo()
            {
                FileName = name,
                Format = GetShortNameFormat(fmtCtx),
                Bitrate = FormatBitrate(fmtCtx->bit_rate),
                Duration = GetDurationContext(fmtCtx),
                Streams = FillStreams(fmtCtx),
                Thumbnail = VideoThumbnailExtractor.TryExtract(fmtCtx, ThumbnailWidth)
            };
        }
        finally
        {
            if (fmtCtx != null)
            {
                ffmpeg.avformat_close_input(&fmtCtx);
            }
            ffmpeg.av_dict_free(&avopt);
        }
    }

    public MediaFileInfo? Build(Stream stream)
    {
        AVDictionary* avopt = null;
        foreach (var optKv in _videoFormatOpt)
            ffmpeg.av_dict_set(&avopt, optKv.Key, optKv.Value, 0);

        AVFormatContext* fmtCtx = null;
        AvioContextRead? avioWrapper = null;
        try
        {
            avioWrapper = new AvioContextRead(stream);
            fmtCtx = ffmpeg.avformat_alloc_context();
            fmtCtx->pb = avioWrapper.AvioContext;
            fmtCtx->flags |= ffmpeg.AVFMT_FLAG_DISCARD_CORRUPT;
            fmtCtx->flags |= ffmpeg.AVFMT_FLAG_CUSTOM_IO;

            //  AVInputFormat* inputFormat = null;
            var ret = ffmpeg.avformat_open_input(&fmtCtx, null, null, &avopt);
            if (ret != 0)
                return null;

            ret = ffmpeg.avformat_find_stream_info(fmtCtx, null);
            if (ret != 0)
                return null;

            var name = fmtCtx->url != null ? new IntPtr(fmtCtx->url).Utf8ToString() : string.Empty;
            return new MediaFileInfo()
            {
                FileName = name,
                Format = GetShortNameFormat(fmtCtx),
                Bitrate = FormatBitrate(fmtCtx->bit_rate),
                Duration = GetDurationContext(fmtCtx),
                Streams = FillStreams(fmtCtx),
                Thumbnail = VideoThumbnailExtractor.TryExtract(fmtCtx, ThumbnailWidth)
            };
        }
        finally
        {
            // Сначала закрываем вход (демуксер может обращаться к pb), только потом освобождаем AVIO-обёртку.
            if (fmtCtx != null)
            {
                ffmpeg.avformat_close_input(&fmtCtx);
            }

            avioWrapper?.Dispose();
            ffmpeg.av_dict_free(&avopt);

            if (stream.CanSeek)
            {
                try
                {
                    stream.Seek(0, SeekOrigin.Begin);
                }
                catch (Exception ex) when (ex is IOException or NotSupportedException)
                {
                    // Поток могли закрыть раньше
                }
            }
        }
    }

    private static IReadOnlyList<MediaStreamInfo> FillStreams(AVFormatContext* fmtCtx)
    {
        var durationFile = GetDurationContext(fmtCtx);
        var streams = new List<MediaStreamInfo>((int)fmtCtx->nb_streams);
        for (uint i = 0; i < fmtCtx->nb_streams; i++)
        {
            var stream = fmtCtx->streams[i];
            MediaStreamInfo mediaStream = fmtCtx->streams[i]->codecpar->codec_type switch
            {
                AVMediaType.AVMEDIA_TYPE_VIDEO => new VideoStreamInfo()
                {
                    Codec = stream->codecpar->codec_id.ToCodecType(),
                    BitRate = stream->codecpar->bit_rate,
                    Duration = GetDurationStream(stream, durationFile),
                    Fps = VideoStream.GuessFps(stream),
                    Width = stream->codecpar->width,
                    Height = stream->codecpar->height
                },
                AVMediaType.AVMEDIA_TYPE_AUDIO => new AudioStreamInfo()
                {
                    Codec = stream->codecpar->codec_id.ToCodecType(),
                    BitRate = stream->codecpar->bit_rate,
                    Duration = GetDurationStream(stream, durationFile),
                    SampleRate = stream->codecpar->sample_rate,
                    Channels = stream->codecpar->ch_layout.nb_channels,
                },
                _ => new MediaStreamInfo()
                {
                    Codec = stream->codecpar->codec_id.ToCodecType(),
                    BitRate = stream->codecpar->bit_rate,
                    Duration = GetDurationStream(stream, durationFile),
                }
            };

            streams.Add(mediaStream);
        }
        return streams;
    }

    private static TimeSpan GetDurationStream(AVStream* Pointer, TimeSpan durationContext)
    {
        return Pointer->duration != ffmpeg.AV_NOPTS_VALUE
            ? TimeSpan.FromMilliseconds(Pointer->duration * ffmpeg.av_q2d(Pointer->time_base) * 1000.0)
            : durationContext;
    }

    private static TimeSpan GetDurationContext(AVFormatContext* fmtCtx)
    {
        return fmtCtx->duration != ffmpeg.AV_NOPTS_VALUE
            ? fmtCtx->duration.ToTimeSpan(new AVRational { num = 1, den = ffmpeg.AV_TIME_BASE })
            : TimeSpan.Zero;
    }

    private static string FormatBitrate(long bitrate)
    {
        if (bitrate <= 0)
            return "N/A";
        if (bitrate >= 1000000)
            return $"{bitrate / 1000000}.{(bitrate % 1000000 / 100000).ToString().Substring(0, 1)} Mbps";
        return $"{bitrate / 1000} kbps";
    }

    static string GetMetadataValue(AVDictionary* metadata, string key)
    {
        if (metadata == null)
            return "";
        AVDictionaryEntry* entry = ffmpeg.av_dict_get(metadata, key, null, 0);
        return entry != null ? new IntPtr(entry->value).Utf8ToString() : "";
    }

    private static string GetShortNameFormat(AVFormatContext* fmt_ctx)
    {
        if (fmt_ctx == null || fmt_ctx->iformat == null)
            return "Unknown";

        string raw_name = new IntPtr(fmt_ctx->iformat->name).Utf8ToString();
        string first_ext = raw_name;
        var comma_pos = first_ext.IndexOf(',');
        if (comma_pos > 0)
            first_ext = first_ext.Substring(0, comma_pos);

        var filename = fmt_ctx->url != null ? new IntPtr(fmt_ctx->url).Utf8ToString() : "";

        // Специальный случай: matroska/webm разделяем по расширению файла
        if (first_ext == "matroska")
        {
            // Находим последнее расширение
            var dot = filename.LastIndexOf('.');
            if (dot > 0)
            {
                string ext = filename.Substring(dot + 1).ToLower();
                if (ext == "webm")
                    return "WebM";
                if (ext == "mkv")
                    return "MKV";
                if (ext == "mka")
                    return "MKA";
                if (ext == "mks")
                    return "MKS";
            }
            return "MKV"; // default для matroska
        }

        if (FormatShortNames.TryGetValue(first_ext, out var it))
        {
            return it;
        }

        var extention = Path.GetExtension(filename).Trim('.').ToUpper();
        return !string.IsNullOrEmpty(extention)
            ? extention
            : new IntPtr(fmt_ctx->iformat->long_name).Utf8ToString();
    }
}
