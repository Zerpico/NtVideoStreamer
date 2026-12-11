
using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Core.Abstractions.Codecs;

namespace NtStreamer.Codec.Demuxer;

public unsafe class FileDemuxerFactory : IFileDemuxerFactory
{
    private readonly ILogger<DemuxerFile> _demuxerLogger;

    public FileDemuxerFactory(ILoggerFactory? loggerFactory = null)
    {
        _demuxerLogger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<DemuxerFile>();
    }

    public IDemuxerFile Create(string filepath)
    {
        AVFormatContext* fmtCtx = null;
        AVDictionary* avopt = null;
        try
        {
            foreach (var optKv in MuxerConsts.VideoFormatOpt)
                ffmpeg.av_dict_set(&avopt, optKv.Key, optKv.Value, 0);

            var result = ffmpeg.avformat_open_input(&fmtCtx, filepath, null, avopt == null ? null : &avopt);
            if (result == ffmpeg.AVERROR(2)) throw new FileNotFoundException("File not found", filepath); // ENOENT
            if (result == ffmpeg.AVERROR(13)) throw new UnauthorizedAccessException("File access denied"); // EACCES
            result.ThrowIfError("An error occurred while opening the file");

            ffmpeg.avformat_find_stream_info(fmtCtx, null)
                .ThrowIfError("Cannot find stream info");

            var ownedCtx = fmtCtx;
            fmtCtx = null;
            return new DemuxerFile(ownedCtx, logger: _demuxerLogger);
        }
        catch (Exception)
        {
            if (fmtCtx != null)
            {
                ffmpeg.avformat_close_input(&fmtCtx);
            }
            throw;
        }
        finally
        {
            ffmpeg.av_dict_free(&avopt);
        }
    }

    public IDemuxerFile Create(Stream stream)
    {
        AvioContextRead? avioWrapper = null;
        AVFormatContext* fmtCtx = null;
        try
        {
            avioWrapper = new AvioContextRead(stream);
            fmtCtx = ffmpeg.avformat_alloc_context();
            if (fmtCtx == null)
                throw new InvalidOperationException("Failed to allocate AVFormatContext");

            fmtCtx->pb = avioWrapper.AvioContext;
            fmtCtx->flags |= ffmpeg.AVFMT_FLAG_DISCARD_CORRUPT;
            fmtCtx->flags |= ffmpeg.AVFMT_FLAG_CUSTOM_IO;

            ffmpeg.avformat_open_input(&fmtCtx, null, null, null)
                .ThrowIfError("avformat_open_input failed");

            ffmpeg.avformat_find_stream_info(fmtCtx, null)
                .ThrowIfError("Cannot find stream info");

            var ownedCtx = fmtCtx;
            var ownedAvio = avioWrapper;
            fmtCtx = null;
            avioWrapper = null;
            return new DemuxerFile(ownedCtx, ownedAvio, _demuxerLogger);
        }
        catch (Exception)
        {
            if (fmtCtx != null)
            {
                ffmpeg.avformat_close_input(&fmtCtx);
            }
            avioWrapper?.Dispose();
            throw;
        }
    }
}
