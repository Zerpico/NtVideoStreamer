// using FFmpeg.AutoGen;
// using NtStreamer.Codec.Common;
// using NtStreamer.Codec.Helpers;
// using NtStreamer.Codec.MediaStream;
// using NtStreamer.Codec.Utils;
// using System.Net.Sockets;
// using System.Runtime.InteropServices;
// using System.Text;
// using Stream = NtStreamer.Codec.MediaStream.Stream;

// namespace NtStreamer.Codec.MediaDemuxer;

// public unsafe class Demuxer : IDisposable
// {
//     private bool _isDisposed;
//     private readonly AVFormatContext* _formatContext;
//     private unsafe Dictionary<AVCodecID, AvbsfWrapper> _bitstreamFilters = new();

//     public List<Stream> Streams = [];
//     private bool _endOfFile;

//     public VideoStream? VideoStream => Streams.FirstOrDefault(x => x.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO) as VideoStream;
//     public AudioStream? AudioStream => Streams.FirstOrDefault(x => x.CodecType == AVMediaType.AVMEDIA_TYPE_AUDIO) as AudioStream;

//     private static readonly Dictionary<string, string> VideoFormatOpt = new()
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

//     protected Demuxer(AVFormatContext* ptr)
//     {
//         _formatContext = ptr;
//         FillStreams();
//     }

//     public static Demuxer Open(string url)
//     {
//         AVInputFormat* inFmt = null;
//         AVFormatContext* fmtCtx = ffmpeg.avformat_alloc_context();

//         AVDictionary* avopt = null;
//         foreach (var optKv in VideoFormatOpt)
//             ffmpeg.av_dict_set(&avopt, optKv.Key, optKv.Value, 0);

//         ffmpeg.avformat_open_input(&fmtCtx, url, inFmt, avopt == null ? null : &avopt)
//             .ThrowIfError("An error occurred while opening the file");

//         /* ffmpeg.avformat_open_input(&context, url, null, null)
//              .ThrowIfError("An error occurred while opening the file");
//         */
//         ffmpeg.avformat_find_stream_info(fmtCtx, null)
//             .ThrowIfError("Cannot find stream info");

//         if (fmtCtx->pb != null)
//             fmtCtx->pb->eof_reached = 0;

//         return new Demuxer(fmtCtx);
//     }

//     public void Dispose()
//     {
//         if (_isDisposed)
//             return;
//         if (_formatContext != null)
//             ffmpeg.avformat_free_context(_formatContext);
//         _isDisposed = true;
//     }

//     private void FillStreams()
//     {
//         if (Streams.Count >= _formatContext->nb_streams)
//             return;

//         var metadata = new Dictionary<string, string>();
//         AVDictionaryEntry* b = null;
//         while (true)
//         {
//             b = ffmpeg.av_dict_get(_formatContext->metadata, "", b, ffmpeg.AV_DICT_IGNORE_SUFFIX);
//             if (b == null) break;
//             metadata.Add(PtrHelpers.BytePtrToStringUtf8(b->key), PtrHelpers.BytePtrToStringUtf8(b->value));
//         }

//         int i = Streams.Count;
//         for (; i < _formatContext->nb_streams; i++)
//         {
//             var stream = _formatContext->streams[i]->codecpar->codec_type switch
//             {
//                 AVMediaType.AVMEDIA_TYPE_VIDEO => new VideoStream(_formatContext->streams[i], _formatContext),
//                 AVMediaType.AVMEDIA_TYPE_AUDIO => new AudioStream(_formatContext->streams[i]),
//                 _ => new Stream(_formatContext->streams[i])
//             };

//             stream.Pointer->discard = AVDiscard.AVDISCARD_ALL; // disabled by default
//             Streams.Add(stream);
//             FillBitstreamFilter(stream);
//         }
//     }

//     private void FillBitstreamFilter(Stream stream)
//     {
//         string filterName;

//         switch (stream.CodecId)
//         {
//             case AVCodecID.AV_CODEC_ID_H264:
//                 filterName = "h264_mp4toannexb";
//                 break;
//             case AVCodecID.AV_CODEC_ID_HEVC:
//                 filterName = "hevc_mp4toannexb";
//                 break;
//             case AVCodecID.AV_CODEC_ID_MPEG4:
//                 filterName = "mpeg4_unpack_bframes";
//                 break;
//             case AVCodecID.AV_CODEC_ID_AAC:
//                 filterName = "aac_adtstoasc";
//                 break;
//             default:
//                 return;
//         }

//         AVBitStreamFilter* filter = ffmpeg.av_bsf_get_by_name(filterName);
//         if (filter == null)
//             return;

//         AVBSFContext* bsfContext;
//         int ret = ffmpeg.av_bsf_alloc(filter, &bsfContext);
//         if (ret < 0)
//             return;

//         ret = ffmpeg.avcodec_parameters_copy(bsfContext->par_in, stream.CodecPair);
//         if (ret < 0)
//         {
//             ffmpeg.av_bsf_free(&bsfContext);
//             return;
//         }

//         bsfContext->time_base_in = stream.Timebase;

//         ret = ffmpeg.av_bsf_init(bsfContext);
//         if (ret < 0)
//         {
//             ffmpeg.av_bsf_free(&bsfContext);
//             return;
//         }

//         _bitstreamFilters[stream.CodecId] = new(bsfContext);
//     }

//     private AVPacket* _currentPacket;
//     public MediaPacket? GetNextPacket()
//     {
//         if (_isDisposed)
//             throw new ObjectDisposedException(nameof(Demuxer));

//         //var packet = MediaPacket.AllocateEmpty();
//         /*
//         int ret;
//         while ((ret = ffmpeg.av_read_frame(_formatContext, packet)) >= 0)
//         {
//             // Применяем фильтр если нужно
//             var codecPacket = Streams.FirstOrDefault(x => x.Index == packet.StreamIndex)?.CodecId ?? AVCodecID.AV_CODEC_ID_NONE;
//             if (_bitstreamFilters.TryGetValue(codecPacket, out var bsfContext))
//             {
//                 ret = ffmpeg.av_bsf_send_packet(bsfContext.Pointer, packet);
//                 if (ret < 0)
//                 {
//                     ffmpeg.av_packet_unref(packet);
//                     continue;
//                 }

//                 ret = ffmpeg.av_bsf_receive_packet(bsfContext.Pointer, packet);
//                 if (ret < 0)
//                 {
//                     ffmpeg.av_packet_unref(packet);
//                     continue;
//                 }
//             }

//             return packet;
//         }*/

//         // Читаем следующий пакет
//         if (_endOfFile)
//             return null;

//         // Если есть пакет в буфере, очищаем его
//         if (_currentPacket != null)
//         {
//             ffmpeg.av_packet_unref(_currentPacket);
//             fixed (AVPacket** ptr = &_currentPacket)
//                 ffmpeg.av_packet_free(ptr);
//             _currentPacket = null;
//         }

//         // Выделяем новый пакет
//         _currentPacket = ffmpeg.av_packet_alloc();
//         if (_currentPacket == null)
//             return null;

//         // Читаем следующий пакет
//         int ret = ffmpeg.av_read_frame(_formatContext, _currentPacket);

//         if (ret < 0)
//         {
//             // Проверяем, это конец файла или ошибка
//             if (ret == ffmpeg.AVERROR_EOF)
//             {
//                 _endOfFile = true;
//                 Console.WriteLine("End of file reached");
//             }
//             else
//             {
//                 Console.WriteLine($"Error reading packet: {ret} ({StringConverter.DecodeMessage(ret)})");
//             }

//             fixed (AVPacket** ptr = &_currentPacket)
//                 ffmpeg.av_packet_free(ptr);
//             return null;
//         }

//         // Проверяем индекс потока
//         if (_currentPacket->stream_index < 0 || _currentPacket->stream_index >= _formatContext->nb_streams)
//         {
//             Console.WriteLine($"Invalid stream index: {_currentPacket->stream_index}");
//             fixed (AVPacket** ptr = &_currentPacket)
//                 ffmpeg.av_packet_free(ptr);
//             return GetNextPacket(); // Пробуем следующий пакет
//         }

//         // Применяем битстрим-фильтр если нужно
//         var codecPacket = Streams.FirstOrDefault(x => x.Index == _currentPacket->stream_index)?.CodecId ?? AVCodecID.AV_CODEC_ID_NONE;
//         if (_bitstreamFilters.TryGetValue(codecPacket, out var bsfContext))
//         {
//             return ApplyBitstreamFilter(bsfContext.Pointer, _currentPacket);
//         }

//         return null;
//     }

//     private unsafe MediaPacket? ApplyBitstreamFilter(AVBSFContext* bsfContext, AVPacket* packet)
//     {
//         // Отправляем пакет в фильтр
//         int ret = ffmpeg.av_bsf_send_packet(bsfContext, packet);
//         if (ret < 0)
//         {
//             Console.WriteLine($"Error sending packet to bitstream filter: {ret}");
//             ffmpeg.av_packet_unref(packet);
//             return null;
//         }

//         // Получаем обработанный пакет
//         var filteredPacket = MediaPacket.AllocateEmpty();
//         Queue<MediaPacket> queue = new();
//         while (ffmpeg.av_bsf_receive_packet(bsfContext, filteredPacket) >= 0)
//         {
//             queue.Enqueue(filteredPacket);
//             filteredPacket = MediaPacket.AllocateEmpty();
//         }
//         //if (ret < 0)
//         //{
//         //    filteredPacket.Dispose();
//         //    ffmpeg.av_packet_unref(packet);

//         //    // Возможно, фильтру нужно больше данных
//         //    if (ret == ffmpeg.AVERROR(ffmpeg.EAGAIN))
//         //    {
//         //        return GetNextPacket(); // Получаем следующий пакет
//         //    }

//         //    Console.WriteLine($"Error receiving packet from bitstream filter: {ret}");
//         //    return null;
//         //}

//         // Освобождаем исходный пакет и возвращаем отфильтрованный
//         ffmpeg.av_packet_unref(packet);
//         return filteredPacket;
//     }

// }