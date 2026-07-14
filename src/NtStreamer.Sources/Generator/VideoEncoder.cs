// using FFmpeg.AutoGen;
// using NtStreamer.Codec.Configuration;
// using NtStreamer.Codec.MediaFrame;
// using NtStreamer.Codec.Utils;
// using System;
// using static FFmpeg.AutoGen.ffmpeg;

// namespace NtStreamer.Codec.MediaEncoder;



// public unsafe class VideoEncoder : IDisposable
// {
//     private struct EncoderContext
//     {
//         public AVBufferRef* HwDeviceRef = null;

//         public AVPixelFormat HwPixelFormat = AVPixelFormat.AV_PIX_FMT_NONE;

//         public EncoderContext()
//         {
//         }
//     }

//     AVPixelFormat get_format(AVCodecContext* avctx, AVPixelFormat* @fmts)
//     {
//         int AllignImageSize(int size, int align) =>
//             (((size) + (align) - 1) & ~((align) - 1));


//         EncoderContext* opaque = (EncoderContext*)avctx->opaque;

//         while (*@fmts != AVPixelFormat.AV_PIX_FMT_NONE)
//         {
//             if (*@fmts == opaque->HwPixelFormat)
//             {

//                 AVHWFramesContext* frames_ctx;
//                 int ret;

//                 /* create a pool of surfaces to be used by the decoder */
//                 avctx->hw_frames_ctx = av_hwframe_ctx_alloc(opaque->HwDeviceRef);
//                 if (avctx->hw_frames_ctx != null)
//                     return AVPixelFormat.AV_PIX_FMT_NONE;
//                 frames_ctx = (AVHWFramesContext*)avctx->hw_frames_ctx->data;
//                 //frames_hwctx = frames_ctx->hwctx;

//                 frames_ctx->format = opaque->HwPixelFormat;
//                 frames_ctx->sw_format = avctx->sw_pix_fmt;
//                 frames_ctx->width = AllignImageSize(avctx->coded_width, 4);
//                 frames_ctx->height = AllignImageSize(avctx->coded_height, 4);
//                 frames_ctx->initial_pool_size = 32;

//                 //frames_hwctx->frame_type = MFX_MEMTYPE_VIDEO_MEMORY_DECODER_TARGET;

//                 ret = av_hwframe_ctx_init(avctx->hw_frames_ctx);
//                 if (ret < 0)
//                     return AVPixelFormat.AV_PIX_FMT_NONE;

//                 return opaque->HwPixelFormat;
//             }

//             @fmts++;
//         }


//         return AVPixelFormat.AV_PIX_FMT_NONE;
//     }

//     protected AVCodecContext* CodecCtx = null;
//     protected AVPacket* OutPacket = null;

//     private AVFrame* _hwFrame = null;
//     private SwsContext* _swsContext = null;
//     private AVPixelFormat _srcScaleFormat;
//     private long _calcTimestamp = 0;
//     private AVDictionary* _encodingOpt;
//     private AVBufferRef* _hwDeviceCtx;
//     private AVPixelFormat _format, _swFormat;

//     private AVCodecParameters* _codecPrmCtx = null;
//     private AVBSFContext* _bsfCtx = null;

//     private EncoderContext mEncoderContext = new();

//     private IReadOnlyList<string> knowHwCodecs = [/*"_mf",*/ "_nvenc", "_qsv", "_vaapi", "_rkmpp"];
//     private IReadOnlyDictionary<string, AVHWDeviceType> knowHwTypes = new Dictionary<string, AVHWDeviceType>()
//     {
//         //["_mf"] = AVHWDeviceType.AV_HWDEVICE_TYPE_DXVA2,
//         ["_nvenc"] = AVHWDeviceType.AV_HWDEVICE_TYPE_CUDA,
//         ["_qsv"] = AVHWDeviceType.AV_HWDEVICE_TYPE_QSV,
//         ["_vaapi"] = AVHWDeviceType.AV_HWDEVICE_TYPE_VAAPI,
//         ["_rkmpp"] = (AVHWDeviceType)12
//     };

//     private IReadOnlyDictionary<string, AVPixelFormat> knowHwPixelFormats = new Dictionary<string, AVPixelFormat>()
//     {
//         // ["_mf"] = AVPixelFormat.AV_PIX_FMT_D3D11VA_VLD,
//         ["_nvenc"] = AVPixelFormat.AV_PIX_FMT_CUDA,
//         ["_qsv"] = AVPixelFormat.AV_PIX_FMT_QSV,
//         ["_vaapi"] = AVPixelFormat.AV_PIX_FMT_VAAPI,
//         ["_rkmpp"] = AVPixelFormat.AV_PIX_FMT_DRM_PRIME
//     };

//     public void Dispose()
//     {
//         //free resource
//         if (OutPacket != null)
//             fixed (AVPacket** ptr = &OutPacket)
//                 av_packet_free(ptr);

//         if (_encodingOpt != null)
//             fixed (AVDictionary** ptr = &_encodingOpt)
//                 av_dict_free(ptr);

//         if (CodecCtx != null)
//             fixed (AVCodecContext** ptr = &CodecCtx)
//                 avcodec_free_context(ptr);

//         if (_hwFrame != null)
//             fixed (AVFrame** ptr = &_hwFrame)
//                 av_frame_free(ptr);

//         if (_swsContext != null)
//             sws_freeContext(_swsContext);

//         if (_hwDeviceCtx != null)
//             fixed (AVBufferRef** hwDeviceCtxPtr = &_hwDeviceCtx)
//                 av_buffer_unref(hwDeviceCtxPtr);

//         if (_codecPrmCtx != null)
//             fixed (AVCodecParameters** codecPrmPtr = &_codecPrmCtx)
//                 avcodec_parameters_free(codecPrmPtr);

//         if (_bsfCtx != null)
//             fixed (AVBSFContext** bsfPtr = &_bsfCtx)
//                 av_bsf_free(bsfPtr);
//     }

//     public bool Open(VideoEncoderConfig config)
//     {
//         _calcTimestamp = 0;
//         int ret = 0;
//         AVCodec* codec = null;

//         if (!string.IsNullOrEmpty(config.CodecName))
//             codec = avcodec_find_encoder_by_name(config.CodecName);
//         if (codec == null)
//         {
//             //Log.Warn($"Can't open codec by name '{config.CodecName}'. Try open codec {config.CodecID}");
//             codec = avcodec_find_encoder((AVCodecID)config.CodecID);
//             if (codec == null)
//                 return false;
//         }

//         CodecCtx = avcodec_alloc_context3(codec);
//         if (CodecCtx == null)
//         {
//             return false;
//         }


//         var framerate = av_d2q(config.Fps, 100);
//         if (config.CodecName.Contains("_rkmpp"))
//         {
//             _format = AVPixelFormat.AV_PIX_FMT_DRM_PRIME;
//             _swFormat = (AVPixelFormat)config.FramePixelFormat;
//         }
//         else _format = avcodec_find_best_pix_fmt_of_list(codec->pix_fmts, (AVPixelFormat)config.FramePixelFormat, 0, null);

//         var knowFormat = knowHwPixelFormats.FirstOrDefault(x => config.CodecName.Contains(x.Key)).Value;
//         if (knowFormat != AVPixelFormat.AV_PIX_FMT_NONE)
//         {
//             int pix_fmts_index = 0;
//             while (codec->pix_fmts[pix_fmts_index] != AVPixelFormat.AV_PIX_FMT_NONE)
//             {
//                 _swFormat = codec->pix_fmts[pix_fmts_index++];
//                 break;
//             }

//             _format = knowFormat;
//         }

//         CodecCtx->width = config.Width;
//         CodecCtx->height = config.Height;
//         CodecCtx->time_base = new AVRational { num = 1, den = 25 };
//         CodecCtx->framerate = new AVRational { num = 25, den = 1 };
//         CodecCtx->sample_aspect_ratio = new AVRational { num = 1, den = 1 };
//         CodecCtx->pix_fmt = _format;

//         if (codec->id == AVCodecID.AV_CODEC_ID_H264 || codec->id == AVCodecID.AV_CODEC_ID_HEVC ||
//             codec->id == AVCodecID.AV_CODEC_ID_MPEG4 || codec->id == AVCodecID.AV_CODEC_ID_MPEG2VIDEO)
//         {
//             CodecCtx->thread_count = 1;
//         }

//         if (codec->id == AVCodecID.AV_CODEC_ID_MPEG4 || codec->id == AVCodecID.AV_CODEC_ID_MPEG2VIDEO)
//         {
//             CodecCtx->max_b_frames = 1;
//         }

//         if (knowHwCodecs.Any(config.CodecName.Contains))
//         {
//             // init hwdevice and hwFramesContext
//             _hwDeviceCtx = null;
//             var hwDeviceType = knowHwTypes.FirstOrDefault(x => config.CodecName.Contains(x.Key)).Value;
//             if (hwDeviceType != AVHWDeviceType.AV_HWDEVICE_TYPE_NONE)
//                 fixed (AVBufferRef** ptr = &_hwDeviceCtx)
//                     ret = av_hwdevice_ctx_create(ptr, hwDeviceType, null, null, 0);

//             if (ret != 0)
//                 return false;

//             AVBufferRef* hwFramesRef = null;
//             hwFramesRef = av_hwframe_ctx_alloc(_hwDeviceCtx);
//             if (hwFramesRef == null)
//             {
//                 av_log(null, AV_LOG_ERROR, "Error on 'av_hwframe_ctx_alloc'");
//                 return false;
//             }

//             AVHWFramesContext* frames_ctx;
//             frames_ctx = (AVHWFramesContext*)(hwFramesRef->data);
//             frames_ctx->format = _format;
//             frames_ctx->sw_format = _swFormat;
//             frames_ctx->width = CodecCtx->width;
//             frames_ctx->height = CodecCtx->height;
//             frames_ctx->initial_pool_size = 32;

//             ret = av_hwframe_ctx_init(hwFramesRef);
//             if (ret != 0)
//             {
//                 av_log(null, AV_LOG_ERROR, Utils.PtrHelpers.AvErrorToString(ret));
//                 return false;
//             }

//             CodecCtx->hw_frames_ctx = av_buffer_ref(hwFramesRef);

//             _hwFrame = av_frame_alloc();
//             _hwFrame->format = (int)_format;

//             av_hwframe_get_buffer(CodecCtx->hw_frames_ctx, _hwFrame, 0);

//             //var hw_device_ctx = (AVHWDeviceContext*)_hwDeviceCtx->data;

//             //if (ret != 0)
//             //{
//             //    //Log.Warn($"Error on 'av_hwdevice_ctx_create' : '{Utils.PtrHelpers.AvErrorToString(ret)}'");
//             //    return false;
//             //}

//             //AVBufferRef* hwFramesRef = null;
//             //hwFramesRef = av_hwframe_ctx_alloc(_hwDeviceCtx);
//             //if (hwFramesRef == null)
//             //{
//             //    //Log.Warn("Error on 'av_hwframe_ctx_alloc'");
//             //    return false;
//             //}

//             //AVHWFramesContext* framesCtx = null;
//             //framesCtx = (AVHWFramesContext*)hwFramesRef->data;
//             //framesCtx->format = _format;
//             //framesCtx->sw_format = AVPixelFormat.AV_PIX_FMT_NV12;
//             //framesCtx->width = CodecCtx->width;
//             //framesCtx->height = CodecCtx->height;
//             //framesCtx->initial_pool_size = 1;
//             //_swFormat = framesCtx->sw_format;

//             //// allocate frame for hw encoding, this frame belongs to hw device
//             //av_hwframe_ctx_init(hwFramesRef);
//             //CodecCtx->hw_frames_ctx = av_buffer_ref(hwFramesRef);
//             //_hwFrame = av_frame_alloc();
//             //av_hwframe_get_buffer(CodecCtx->hw_frames_ctx, _hwFrame, 0);
//             //var ff = _hwFrame->format;
//         }

//         //добавляем словарь метаданные для кодировщика
//         fixed (AVDictionary** optPtr = &_encodingOpt)
//         {
//             foreach (var opt in config.Metadata)
//             {
//                 switch (opt.Value)
//                 {
//                     case string a:
//                         av_dict_set(optPtr, opt.Key, a, 0);
//                         break;
//                     case int b:
//                         av_dict_set_int(optPtr, opt.Key, b, 0);
//                         break;
//                     case System.Text.Json.JsonElement j:
//                         {
//                             if (j.ValueKind == System.Text.Json.JsonValueKind.String)
//                                 av_dict_set(optPtr, opt.Key, j.GetString(), 0);
//                             if (j.ValueKind == System.Text.Json.JsonValueKind.Number)
//                                 av_dict_set_int(optPtr, opt.Key, j.GetInt32(), 0);
//                             break;
//                         }
//                 }
//             }
//         }

//         CodecCtx->flags &= ~AV_CODEC_FLAG_GLOBAL_HEADER;

//         fixed (AVDictionary** optPtr = &_encodingOpt)
//             ret = avcodec_open2(CodecCtx, codec, optPtr);

//         if (ret != 0)
//         {
//             av_log(null, AV_LOG_ERROR, Utils.PtrHelpers.AvErrorToString(ret));
//             return false;
//         }

//         OutPacket = av_packet_alloc();

//         _codecPrmCtx = avcodec_parameters_alloc();
//         ret = avcodec_parameters_from_context(_codecPrmCtx, CodecCtx);
//         if (ret != 0)
//         {
//             //Log.Warn($"Error on 'avcodec_parameters_from_context' : '{Utils.PtrHelpers.AvErrorToString(ret)}'");
//             return false;
//         }

//         if (_hwDeviceCtx != null)
//         {
//             AVBitStreamFilter* bsfilter = av_bsf_get_by_name("h264_mp4toannexb");
//             //  Initializing the filter context
//             fixed (AVBSFContext** bsfPtr = &_bsfCtx)
//                 av_bsf_alloc(bsfilter, bsfPtr);
//             // add a encoder properties
//             avcodec_parameters_copy(_bsfCtx->par_in, _codecPrmCtx);
//             av_bsf_init(_bsfCtx);
//         }


//         //указываем что не все метаданные кодировщика использованы
//         if (_encodingOpt != null)
//         {
//             AVDictionaryEntry* dictEntry = null;
//             dictEntry = av_dict_get(_encodingOpt, "", dictEntry, AV_DICT_IGNORE_SUFFIX);
//             do
//             {
//                 Console.WriteLine($"Codec option not used: '{PtrHelpers.BytePtrToStringUtf8(dictEntry->key)}' = '{PtrHelpers.BytePtrToStringUtf8(dictEntry->value)}'");
//                 //Log.Warn($"Codec option not used: '{PtrHelpers.BytePtrToStringUTF8(dictEntry->key)}' = '{PtrHelpers.BytePtrToStringUTF8(dictEntry->value)}'");
//             } while ((dictEntry = av_dict_get(_encodingOpt, "", dictEntry, AV_DICT_IGNORE_SUFFIX)) != null);
//         }

//         return true;
//     }

//     public bool PushFrame(ref SafeAvFrame sframe)
//     {
//         int ret = 0;

//         AVFrame* frame = sframe.Convert();
//         AVFrame* convFrame;
//         bool isNeedConvert = (AVPixelFormat)frame->format != CodecCtx->pix_fmt;

//         //software encoding
//         if (_hwDeviceCtx == null)
//         {
//             if (isNeedConvert)
//             {
//                 //Log.Debug($"try convert frame from '{((AVPixelFormat)frame->format).ToString()}' to '{_swFormat.ToString()}'");
//                 convFrame = av_frame_alloc();
//                 convFrame->format = (int)CodecCtx->pix_fmt;
//                 convFrame->width = CodecCtx->width;
//                 convFrame->height = CodecCtx->height;
//                 var sts = av_frame_get_buffer(convFrame, 0);
//                 if (sts != 0)
//                 {
//                     av_frame_free(&convFrame);
//                     return false;
//                 }

//                 var swsContext = GetSwsContext(frame);
//                 ret = sws_scale(swsContext, frame->data, frame->linesize, 0, frame->height, convFrame->data,
//                     convFrame->linesize);
//                 if (ret <= 0)
//                 {
//                     av_frame_free(&convFrame);
//                     return false;
//                 }

//                 convFrame->pts = frame->pts;
//             }
//             else
//                 convFrame = frame;
//         }
//         //hardware encoding
//         else
//         {
//             isNeedConvert = (AVPixelFormat)frame->format != _swFormat;
//             if (isNeedConvert)
//             {
//                 //Log.Debug($"try convert frame from '{((AVPixelFormat)frame->format).ToString()}' to '{_swFormat.ToString()}'");
//                 convFrame = av_frame_alloc();
//                 convFrame->format = (int)_swFormat;
//                 convFrame->width = CodecCtx->width;
//                 convFrame->height = CodecCtx->height;
//                 var sts = av_frame_get_buffer(convFrame, 0);
//                 if (sts != 0)
//                 {
//                     av_frame_free(&convFrame);
//                     return false;
//                 }

//                 var swsContext = GetSwsContext(frame, convFrame);
//                 ret = sws_scale(swsContext, frame->data, frame->linesize, 0, frame->height, convFrame->data,
//                     convFrame->linesize);
//                 if (ret <= 0)
//                 {
//                     av_frame_free(&convFrame);
//                     return false;
//                 }

//                 convFrame->pts = frame->pts;
//             }
//             else convFrame = frame;

//             //Log.Debug($"try transfer data to hwFrame");
//             _hwFrame->pts = convFrame->pts;
//             ret = av_hwframe_transfer_data(_hwFrame, convFrame, 0);
//             if (ret != 0)
//             {
//                 Console.WriteLine($"Error on transfer hwFrame: '{PtrHelpers.AvErrorToString(ret)}'");
//                 return false;
//             }
//         }

//         if (convFrame->pts < 0)
//         {
//             _calcTimestamp += av_rescale_q(1, CodecCtx->time_base, CodecCtx->time_base);
//             convFrame->pts = _calcTimestamp;
//         }

//         av_packet_unref(OutPacket);
//         //send encode software or hardware
//         ret = avcodec_send_frame(CodecCtx, _hwDeviceCtx == null ? convFrame : _hwFrame);

//         //free converted frame
//         if (isNeedConvert)
//             av_frame_free(&convFrame);

//         if (ret != 0)
//         {
//             return false;
//         }

//         ret = avcodec_receive_packet(CodecCtx, OutPacket);
//         if (ret != 0)
//         {
//             av_log(null, AV_LOG_WARNING, $"Error on receive packet: '{PtrHelpers.AvErrorToString(ret)}'");
//             if (ret == AVERROR(EAGAIN))
//             {
//                 return true;
//             }
//             return false;
//         }

//         if (_bsfCtx != null)
//         {
//             // BitStreamfilter to maintain memory space inside
//             ret = av_bsf_send_packet(_bsfCtx, OutPacket);
//             if (ret != 0)
//             {
//                 av_log(null, AV_LOG_WARNING,
//                     $"Error on send packet to annexb filter : '{PtrHelpers.AvErrorToString(ret)}'");
//                 av_packet_unref(OutPacket); //  You don't have to release resources.
//                 return false;
//             }

//             // BitStreamfilter to maintain memory space inside
//             ret = av_bsf_receive_packet(_bsfCtx, OutPacket);
//             if (ret != 0)
//             {
//                 av_log(null, AV_LOG_WARNING,
//                     $"Error on receive packet from annexb filter: '{PtrHelpers.AvErrorToString(ret)}'");
//                 return false;
//             }
//         }

//         return true;
//     }

//     public SafeAvPacket PopPacket()
//     {
//         return new(OutPacket);
//     }

//     private SwsContext* GetSwsContext(AVFrame* srcFrame)
//     {
//         //если конвертер еще не создан
//         if (_swsContext == null)
//         {
//             _swsContext = sws_getCachedContext(_swsContext, srcFrame->width, srcFrame->height, (AVPixelFormat)srcFrame->format,
//                 CodecCtx->width, CodecCtx->height, CodecCtx->pix_fmt,
//                 SWS_FAST_BILINEAR, null, null, null);
//             _srcScaleFormat = (AVPixelFormat)srcFrame->format;
//         }

//         //если изменился формат или разрешение исходного разрешения от кодека
//         if (CodecCtx->width != srcFrame->width || CodecCtx->height != srcFrame->height || _srcScaleFormat != (AVPixelFormat)srcFrame->format)
//         {
//             sws_freeContext(_swsContext);
//             _swsContext = sws_getContext(srcFrame->width, srcFrame->height, (AVPixelFormat)srcFrame->format,
//                 CodecCtx->width, CodecCtx->height, CodecCtx->pix_fmt,
//                 SWS_FAST_BILINEAR, null, null, null);
//             _srcScaleFormat = (AVPixelFormat)srcFrame->format;
//         }
//         return _swsContext;
//     }

//     private SwsContext* GetSwsContext(AVFrame* srcFrame, AVFrame* dstFrame)
//     {
//         //если конвертер еще не создан
//         if (_swsContext == null)
//         {
//             _swsContext = sws_getCachedContext(_swsContext, srcFrame->width, srcFrame->height, (AVPixelFormat)srcFrame->format,
//                 dstFrame->width, dstFrame->height, (AVPixelFormat)dstFrame->format,
//                 SWS_FAST_BILINEAR, null, null, null);
//             _srcScaleFormat = (AVPixelFormat)srcFrame->format;
//         }

//         //если изменился формат или разрешение исходного разрешения от кодека
//         if (dstFrame->width != srcFrame->width || dstFrame->height != srcFrame->height || _srcScaleFormat != (AVPixelFormat)srcFrame->format)
//         {
//             sws_freeContext(_swsContext);
//             _swsContext = sws_getContext(srcFrame->width, srcFrame->height, (AVPixelFormat)srcFrame->format,
//                 dstFrame->width, dstFrame->height, (AVPixelFormat)dstFrame->format,
//                 SWS_FAST_BILINEAR, null, null, null);
//             _srcScaleFormat = (AVPixelFormat)srcFrame->format;
//         }
//         return _swsContext;
//     }
// }