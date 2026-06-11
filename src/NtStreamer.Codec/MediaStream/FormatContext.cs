// using FFmpeg.AutoGen;
// using NtStreamer.Codec.Common;
// using NtStreamer.Codec.Helpers;
// using NtStreamer.Codec.MediaStream;

// namespace NtStreamer.Codec.Format;

// public unsafe class FormatContext : Wrapper<AVFormatContext>
// {
//     public static readonly DateTime Epoch = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc); // To calculate StartRealTime
//     public long StartTimeMcs => Pointer->start_time;
//     public long StartRealTimeMcs => Pointer->start_time_realtime;
//     public DateTime StartRealTimeEpoch => Epoch.AddMicroseconds(Pointer->start_time_realtime);

//     public long DurationMcs => Pointer->duration;
//     public long BitRate => Pointer->bit_rate;

//     public List<Stream> Streams = [];

//     public AVCodecID AudioCodecId => Streams.FirstOrDefault(x => x.CodecType == AVMediaType.AVMEDIA_TYPE_AUDIO)?.CodecId ?? AVCodecID.AV_CODEC_ID_NONE;
//     public AVCodecID VideoCodecId => Streams.FirstOrDefault(x => x.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO)?.CodecId ?? AVCodecID.AV_CODEC_ID_NONE;
//     public AVCodecID SubtitleCodecId => Streams.FirstOrDefault(x => x.CodecType == AVMediaType.AVMEDIA_TYPE_SUBTITLE)?.CodecId ?? AVCodecID.AV_CODEC_ID_NONE;

//     private AVBSFContext* bsf_ctx = null;
//     public FormatContext(AVFormatContext* ptr)
//         : base(ptr)
//     {
//         FillStreams();
//     }

//     private static Dictionary<string, string> defaults = new()
//     {
//         // General
//         { "probesize",          (50 * (long)1024 * 1024).ToString() },      // (Bytes) Default 5MB | Higher for weird formats (such as .ts?) and 4K/Hevc
//         { "analyzeduration",    (10 * (long)1000 * 1000).ToString() },      // (Microseconds) Default 5 seconds | Higher for network streams

//         // HTTP
//         { "reconnect",          "1" },                                       // auto reconnect after disconnect before EOF
//         { "reconnect_streamed", "1" },                                       // auto reconnect streamed / non seekable streams (this can cause issues with HLS ts segments - disable this or http_persistent)
//         { "reconnect_delay_max","7" },                                       // max reconnect delay in seconds after which to give up
//         { "user_agent",         "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/92.0.4515.159 Safari/537.36" },

//         // HLS
//         { "http_persistent",    "0" },                                       // Disables keep alive for HLS - mainly when use reconnect_streamed and non-live HLS streams

//         // RTSP
//         //  { "rtsp_transport",     "tcp" },                                     // Seems UDP causing issues
//     };


//     public static FormatContext Open(string url)
//     {
//         var context = ffmpeg.avformat_alloc_context();
//         if (context == null)
//         {
//             throw new FFmpegException("Cannot allocate AVFormatContext", ffmpeg.ENOMEM);
//         }
//         /*
//                 AVInputFormat* inFmt = null;
//                 AVDictionary* avopt = null;
//                 var curOpt = defaults;
//                 foreach (var optKv in curOpt)
//                     ffmpeg.av_dict_set(&avopt, optKv.Key, optKv.Value, 0);

//                 ffmpeg.avformat_open_input(&context, url, inFmt, avopt == null ? null : &avopt)
//                     .ThrowIfError("An error occurred while opening the file");
//                 */

//         ffmpeg.avformat_open_input(&context, url, null, null)
//             .ThrowIfError("An error occurred while opening the file");

//         ffmpeg.avformat_find_stream_info(context, null)
//             .ThrowIfError("Cannot find stream info");

//         return new FormatContext(context);
//     }

//     AVBSFContext* setup_bitstream_filter(AVCodecParameters* codecpar)
//     {
//         AVBitStreamFilter* bsf = null;

//         if (codecpar->codec_id == AVCodecID.AV_CODEC_ID_H264)
//         {
//             bsf = ffmpeg.av_bsf_get_by_name("h264_mp4toannexb");
//         }
//         else if (codecpar->codec_id == AVCodecID.AV_CODEC_ID_HEVC)
//         {
//             bsf = ffmpeg.av_bsf_get_by_name("hevc_mp4toannexb");
//         }

//         if (bsf == null) return null;

//         AVBSFContext* bsf_ctx = null;
//         ffmpeg.av_bsf_alloc(bsf, &bsf_ctx);
//         ffmpeg.avcodec_parameters_copy(bsf_ctx->par_in, codecpar);
//         ffmpeg.av_bsf_init(bsf_ctx);

//         return bsf_ctx;
//     }

//     protected override void OnDisposing()
//     {
//         if (Pointer == null) return;
//         var ptr = Pointer;
//         ffmpeg.avformat_free_context(ptr);
//     }

//     public static implicit operator AVFormatContext*(FormatContext ctx) => ctx.Pointer;

//     private void FillStreams()
//     {
//         if (Streams.Count >= Pointer->nb_streams)
//             return;

//         int i = Streams.Count;
//         int video_stream_index = 0;
//         for (; i < Pointer->nb_streams; i++)
//         {
//             if (Pointer->streams[i]->codecpar->codec_type == AVMediaType.AVMEDIA_TYPE_VIDEO)
//                 video_stream_index = i;
//             var stream = Pointer->streams[i]->codecpar->codec_type switch
//             {
//                 AVMediaType.AVMEDIA_TYPE_VIDEO => new VideoStream(Pointer->streams[i], Pointer),
//                 AVMediaType.AVMEDIA_TYPE_AUDIO => new AudioStream(Pointer->streams[i]),
//                 _ => new Stream(Pointer->streams[i])
//             };

//             stream.Pointer->discard = AVDiscard.AVDISCARD_ALL; // disabled by default
//             Streams.Add(stream);
//         }

//         bsf_ctx = setup_bitstream_filter(Pointer->streams[video_stream_index]->codecpar);
//     }

//     public bool TryReadNextPacket(out MediaPacket packet)
//     {
//         packet = MediaPacket.AllocateEmpty();
//         var result = ffmpeg.av_read_frame(Pointer, packet.Pointer); // Gets the next packet from the file.

//         if (result < 0)
//         {
//             packet.Dispose();

//             // Check if the end of file error occurred
//             if (result == ffmpeg.AVERROR_EOF)
//             {
//                 return false;
//             }

//             result.ThrowIfError("Cannot read next packet from the file");
//         }


//         if (packet.Pointer->stream_index == 0)
//         {
//             // Применяем фильтр для конвертации в Annex B
//             ffmpeg.av_bsf_send_packet(bsf_ctx, packet);
//             ffmpeg.av_bsf_receive_packet(bsf_ctx, packet);
//         }

//         return true;
//     }
// }