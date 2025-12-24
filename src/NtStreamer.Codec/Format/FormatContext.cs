using FFmpeg.AutoGen;
using NtStreamer.Codec.Common;
using NtStreamer.Codec.Helpers;
using NtStreamer.Codec.MediaEncoder;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NtStreamer.Codec.Format;

public unsafe class FormatContext : Wrapper<AVFormatContext>
{
    public static readonly DateTime Epoch = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc); // To calculate StartRealTime
    public long StartTimeMcs => Pointer->start_time;
    public long StartRealTimeMcs => Pointer->start_time_realtime;
    public DateTime StartRealTimeEpoch => Epoch.AddMicroseconds(Pointer->start_time_realtime);

    public long DurationMcs => Pointer->duration;
    public long BitRate => Pointer->bit_rate;

    protected List<MediaStream> Streams = [];

    public AVCodecID AudioCodecId => Streams.FirstOrDefault(x=>x.CodecType == AVMediaType.AVMEDIA_TYPE_AUDIO)?.CodecId ?? AVCodecID.AV_CODEC_ID_NONE; 
    public AVCodecID VideoCodecId => Streams.FirstOrDefault(x => x.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO)?.CodecId ?? AVCodecID.AV_CODEC_ID_NONE;
    public AVCodecID SubtitleCodecId => Streams.FirstOrDefault(x => x.CodecType == AVMediaType.AVMEDIA_TYPE_SUBTITLE)?.CodecId ?? AVCodecID.AV_CODEC_ID_NONE;

    public FormatContext(AVFormatContext* ptr)
        : base(ptr)
    {
        FillStreams();
    }


    public static FormatContext Open(string url)
    {
        var context = ffmpeg.avformat_alloc_context();
        if (context == null)
        {
            throw new FFmpegException("Cannot allocate AVFormatContext", ffmpeg.ENOMEM);
        }

        ffmpeg.avformat_open_input(&context, url, null, null)
            .ThrowIfError("An error occurred while opening the file");

        ffmpeg.avformat_find_stream_info(context, null)
            .ThrowIfError("Cannot find stream info");

        return new FormatContext(context);
    }

    protected override void OnDisposing()
    {
        if (Pointer == null) return;
        var ptr = Pointer;
        ffmpeg.avformat_free_context(ptr);
    }

    public static implicit operator AVFormatContext*(FormatContext ctx) => ctx.Pointer;

    private void FillStreams()
    {
        if (Streams.Count >= Pointer->nb_streams)
            return;

        int i = Streams.Count;
        for (; i < Pointer->nb_streams; i++)
        {
            var stream = Pointer->streams[i]->codecpar->codec_type switch
            {
                AVMediaType.AVMEDIA_TYPE_VIDEO => new VideoStream(Pointer->streams[i]),
                AVMediaType.AVMEDIA_TYPE_AUDIO => new AudioStream(Pointer->streams[i]),
                _ => new MediaStream(Pointer->streams[i])
            };

            stream.Pointer->discard = AVDiscard.AVDISCARD_ALL; // disabled by default
            Streams.Add(stream);
        }
    }

    public bool TryReadNextPacket(out MediaPacket packet)
    {
        packet = MediaPacket.AllocateEmpty();
        var result = ffmpeg.av_read_frame(Pointer, packet.Pointer); // Gets the next packet from the file.

        if (result < 0)
        {
            packet.Dispose();

            // Check if the end of file error occurred
            if (result == ffmpeg.AVERROR_EOF)
            {
                return false;
            }

            result.ThrowIfError("Cannot read next packet from the file");
        }

        return true;
    }
}