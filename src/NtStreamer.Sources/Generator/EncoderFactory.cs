// using FFmpeg.AutoGen;
// using NtStreamer.Sources.FFmpegUtils;
// using NtStreamer.Sources.Generator;

// namespace NtStreamer.Sources.Generator;

// public static unsafe class EncoderFactory
// {
//     private static string[] HwCodecNames =>
//     [
//         //MJPEG
//         "mjpeg_qsv",    //MJPEG (Intel Quick Sync Video acceleration) (codec mjpeg)
//         "mjpeg_vaapi",  //MJPEG (VAAPI) (codec mjpeg)

//         //H264 HW encoders
//         "h264_amf",     //AMD AMF H.264 Encoder (codec h264)
//         "h264_mf",      //H264 via MediaFoundation (codec h264)
//         "h264_nvenc",   //NVIDIA NVENC H.264 encoder (codec h264)
//         "h264_qsv",     //H.264 / AVC / MPEG-4 AVC / MPEG-4 part 10 (Intel Quick Sync Video acceleration) (codec h264)
//         "h264_vaapi",    //H.264/AVC (VAAPI) (codec h264)

//         //H265 HW encoders
//         "hevc_amf",     //AMD AMF HEVC encoder (codec hevc)
//         "hevc_mf",      //HEVC via MediaFoundation (codec hevc)
//         "hevc_nvenc",   //NVIDIA NVENC hevc encoder (codec hevc)
//         "hevc_qsv",     //HEVC (Intel Quick Sync Video acceleration) (codec hevc)
//         "hevc_vaapi",   //H.265/HEVC (VAAPI) (codec hevc)

//         //VP9
//         "vp9_vaapi",    //VP9 (VAAPI) (codec vp9)
//         "vp9_qsv",      //VP9 video (Intel Quick Sync Video acceleration) (codec vp9)

//         //AV1
//         "av1_nvenc",    //NVIDIA NVENC av1 encoder (codec av1)
//         "av1_qsv",      //AV1 (Intel Quick Sync Video acceleration) (codec av1)
//         "av1_amf",      //AMD AMF AV1 encoder (codec av1)
//         "av1_vaapi",    //AV1 (VAAPI) (codec av1)
//     ];

//     private static Dictionary<string, (AVPixelFormat PixelFormat, AVHWDeviceType HwDeviceType)> HwFormatDevices = new()
//     {
//         //qsv
//         ["mjpeg_qsv"] = (AVPixelFormat.AV_PIX_FMT_QSV, AVHWDeviceType.AV_HWDEVICE_TYPE_QSV),
//         ["h264_qsv"] = (AVPixelFormat.AV_PIX_FMT_QSV, AVHWDeviceType.AV_HWDEVICE_TYPE_QSV),
//         ["hevc_qsv"] = (AVPixelFormat.AV_PIX_FMT_QSV, AVHWDeviceType.AV_HWDEVICE_TYPE_QSV),
//         ["vp9_qsv"] = (AVPixelFormat.AV_PIX_FMT_QSV, AVHWDeviceType.AV_HWDEVICE_TYPE_QSV),
//         ["av1_qsv"] = (AVPixelFormat.AV_PIX_FMT_QSV, AVHWDeviceType.AV_HWDEVICE_TYPE_QSV),
//         //nvenc
//         ["h264_nvenc"] = (AVPixelFormat.AV_PIX_FMT_QSV, AVHWDeviceType.AV_HWDEVICE_TYPE_QSV),
//         ["hevc_nvenc"] = (AVPixelFormat.AV_PIX_FMT_QSV, AVHWDeviceType.AV_HWDEVICE_TYPE_QSV),
//         ["av1_nvenc"] = (AVPixelFormat.AV_PIX_FMT_QSV, AVHWDeviceType.AV_HWDEVICE_TYPE_QSV),
//     };

//     private static bool IsHwCodec(string codecName) => HwCodecNames.Contains(codecName);

//     public static Encoder CreateVideoEncoder(VideoEncoderSettings config)
//     {
//         AVCodec* codec;
//         if (!string.IsNullOrEmpty(config.CodecName))
//         {
//             codec = ffmpeg.avcodec_find_encoder_by_name(config.CodecName);
//         }
//         else
//         {
//             var codecId = config.CodecType == CodecType.NONE ? CodecType.H264 : config.CodecType;
//             if (codecId == CodecType.NONE)
//                 throw new InvalidOperationException("The media container doesn't support video!");

//             codec = ffmpeg.avcodec_find_encoder((AVCodecID)codecId);
//         }

//         if (codec == null)
//             throw new InvalidOperationException("Cannot find the requested video codec");

//         if (codec->type != AVMediaType.AVMEDIA_TYPE_VIDEO)
//             throw new InvalidOperationException($"The {codec->id} encoder doesn't support video!");

//         var codecContext = ffmpeg.avcodec_alloc_context3(codec);
//         if (codecContext == null)
//             throw new InvalidOperationException("Cannot allocate AVCodecContext");

//         codecContext->codec_type = AVMediaType.AVMEDIA_TYPE_VIDEO;
//         codecContext->codec_id = codec->id;
//         codecContext->width = config.VideoWidth;
//         codecContext->height = config.VideoHeight;
//         codecContext->pix_fmt = !IsHwCodec(config.CodecName) ? (AVPixelFormat)config.VideoFormat : HwFormatDevices[config.CodecName].PixelFormat;
//         codecContext->bit_rate = config.Bitrate;
//         codecContext->framerate = config.GetFramerateRational();
//         codecContext->time_base = config.GetTimeBase();
//         codecContext->gop_size = config.KeyframeRate;

//         var dict = new FFDictionary(config.CodecOptions);

//         if (config.CRF.HasValue && config.CodecType.IsMatch(CodecType.H264, CodecType.HEVC, CodecType.VP9, CodecType.VP8))
//         {
//             dict["crf"] = config.CRF.Value.ToString();
//         }

//         if (config.QP.HasValue && config.CodecType.IsMatch(CodecType.VVC))
//         {
//             dict["qp"] = config.QP.Value.ToString();
//         }

//         if (config.CodecType.IsMatch(CodecType.H264, CodecType.HEVC, CodecType.VVC))
//         {
//             dict["preset"] = config.EncoderPreset.GetDescription();
//         }

//         codecContext->flags &= ~ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;

//         // This is only for HW Encoders
//         if (IsHwCodec(config.CodecName))
//         {
//             AVBufferRef* hwDeviceCtx = null;
//             ffmpeg.av_hwdevice_ctx_create(&hwDeviceCtx, HwFormatDevices[config.CodecName].HwDeviceType, null, null, 0).ThrowIfError("Failed to open HwDevice encoder.");

//             AVBufferRef* hwFramesRef = ffmpeg.av_hwframe_ctx_alloc(hwDeviceCtx);
//             if (hwFramesRef == null)
//                 throw new FFmpegException("Failed to allocate AVHWFramesContext");

//             AVHWFramesContext* framesCtx;
//             framesCtx = (AVHWFramesContext*)(hwFramesRef->data);
//             framesCtx->format = HwFormatDevices[config.CodecName].PixelFormat;
//             framesCtx->sw_format = AVPixelFormat.AV_PIX_FMT_YUV420P;
//             framesCtx->width = config.VideoWidth;
//             framesCtx->height = config.VideoHeight;

//             ffmpeg.av_hwframe_ctx_init(hwFramesRef).ThrowIfError("Failed to finalize AVHWFramesContext");

//             codecContext->hw_frames_ctx = ffmpeg.av_buffer_ref(hwFramesRef);
//         }

//         var ptr = dict.Pointer;
//         ffmpeg.avcodec_open2(codecContext, codec, &ptr).ThrowIfError("Failed to open video encoder.");
//         dict.Update(ptr);

//         return new Encoder(codecContext);
//     }
// }
