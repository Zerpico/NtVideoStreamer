
using FFmpeg.AutoGen;
using NtStreamer.Application.Abstractions;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Core.Abstractions;

namespace NtStreamer.Codec.Demuxer;

public unsafe class FileDemuxerFactory : IFileDemuxerFactory
{
    public IDemuxerFile Create(string filepath)
    {
        AVFormatContext* fmtCtx = null;
        try
        {
            AVDictionary* avopt = null;
            foreach (var optKv in MuxerConsts.VideoFormatOpt)
                ffmpeg.av_dict_set(&avopt, optKv.Key, optKv.Value, 0);

            ffmpeg.avformat_open_input(&fmtCtx, filepath, null, avopt == null ? null : &avopt)
                .ThrowIfError("An error occurred while opening the file");

            ffmpeg.avformat_find_stream_info(fmtCtx, null)
                .ThrowIfError("Cannot find stream info");

            return new DemuxerFile(fmtCtx);
        }
        catch (Exception)
        {
            if (fmtCtx != null)
            {
                ffmpeg.avformat_close_input(&fmtCtx);
            }
            throw;
        }
    }

    public IDemuxerFile Create(Stream stream)
    {
        AVFormatContext* fmtCtx = null;
        try
        {
            var avioWrapper = new AvioContextRead(stream);
            fmtCtx = ffmpeg.avformat_alloc_context();
            fmtCtx->pb = avioWrapper.AvioContext;
            fmtCtx->flags |= ffmpeg.AVFMT_FLAG_DISCARD_CORRUPT;
            fmtCtx->flags |= ffmpeg.AVFMT_FLAG_CUSTOM_IO;

            ffmpeg.avformat_open_input(&fmtCtx, null, null, null)
                .ThrowIfError("avformat_open_input failed");

            ffmpeg.avformat_find_stream_info(fmtCtx, null)
                .ThrowIfError("Cannot find stream info");

            return new DemuxerFile(fmtCtx, avioWrapper);
        }
        catch (Exception)
        {
            if (fmtCtx != null)
            {
                ffmpeg.avformat_close_input(&fmtCtx);
            }
            throw;
        }
    }
}