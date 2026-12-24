using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.SDK.Models.Responses;
using TelemetryGpuEngine = NtStreamer.Telemetry.Gpu.GpuEngine;

namespace NtStreamer.Http.Mappers;

/// <summary>Преобразования enum'ов Core → SDK и обратно.</summary>
internal static class EnumDtoMapper
{
    /// <summary>Core MediaType -> SDK MediaType (клиентский контракт).</summary>
    public static SDK.Models.MediaType ToSdkMediaType(MediaType mediaType) => mediaType switch
    {
        MediaType.Video => SDK.Models.MediaType.Video,
        MediaType.Audio => SDK.Models.MediaType.Audio,
        MediaType.Subtitle => SDK.Models.MediaType.Subtitle,
        _ => SDK.Models.MediaType.None,
    };

    /// <summary>
    /// Core MetricsStage -> SDK MetricsStage. Неизвестная (будущая) стадия -> Unknown,
    /// чтобы старый клиент не ломался на десериализации.
    /// </summary>
    public static SDK.Models.MetricsStage ToSdkMetricsStage(Core.Abstractions.Telemetry.MetricsStage stage) => stage switch
    {
        Core.Abstractions.Telemetry.MetricsStage.Source => SDK.Models.MetricsStage.Source,
        Core.Abstractions.Telemetry.MetricsStage.Decode => SDK.Models.MetricsStage.Decode,
        Core.Abstractions.Telemetry.MetricsStage.Encode => SDK.Models.MetricsStage.Encode,
        Core.Abstractions.Telemetry.MetricsStage.Channel => SDK.Models.MetricsStage.Channel,
        _ => SDK.Models.MetricsStage.Unknown,
    };

    /// <summary>
    /// Core CodecType (зеркало FFmpeg) -> SDK CodecType (клиентский набор).
    /// Незнакомый кодек -> Unknown.
    /// </summary>
    public static SDK.Models.CodecType ToSdkCodecType(CodecType codec) => codec switch
    {
        CodecType.H264 => SDK.Models.CodecType.H264,
        CodecType.HEVC => SDK.Models.CodecType.HEVC,
        CodecType.VVC => SDK.Models.CodecType.VVC,
        CodecType.VP8 => SDK.Models.CodecType.VP8,
        CodecType.VP9 => SDK.Models.CodecType.VP9,
        CodecType.AV1 => SDK.Models.CodecType.AV1,
        CodecType.MPEG1VIDEO => SDK.Models.CodecType.MPEG1VIDEO,
        CodecType.MPEG2VIDEO => SDK.Models.CodecType.MPEG2VIDEO,
        CodecType.MPEG4 => SDK.Models.CodecType.MPEG4,
        CodecType.MJPEG => SDK.Models.CodecType.MJPEG,
        CodecType.AAC => SDK.Models.CodecType.AAC,
        CodecType.MP3 => SDK.Models.CodecType.MP3,
        CodecType.MP2 => SDK.Models.CodecType.MP2,
        CodecType.OPUS => SDK.Models.CodecType.OPUS,
        CodecType.VORBIS => SDK.Models.CodecType.VORBIS,
        CodecType.FLAC => SDK.Models.CodecType.FLAC,
        CodecType.AC3 => SDK.Models.CodecType.AC3,
        CodecType.EAC3 => SDK.Models.CodecType.EAC3,
        CodecType.DTS => SDK.Models.CodecType.DTS,
        CodecType.PCM_ALAW => SDK.Models.CodecType.PCM_ALAW,
        CodecType.PCM_MULAW => SDK.Models.CodecType.PCM_MULAW,
        CodecType.PCM_S16LE => SDK.Models.CodecType.PCM_S16LE,
        CodecType.PCM_S16BE => SDK.Models.CodecType.PCM_S16BE,
        CodecType.PCM_U8 => SDK.Models.CodecType.PCM_U8,
        CodecType.PCM_S24LE => SDK.Models.CodecType.PCM_S24LE,
        CodecType.PCM_S32LE => SDK.Models.CodecType.PCM_S32LE,
        CodecType.PCM_F32LE => SDK.Models.CodecType.PCM_F32LE,
        CodecType.PCM_F64LE => SDK.Models.CodecType.PCM_F64LE,
        CodecType.ADPCM_G722 => SDK.Models.CodecType.ADPCM_G722,
        CodecType.ADPCM_G726 => SDK.Models.CodecType.ADPCM_G726,
        CodecType.ADPCM_G726LE => SDK.Models.CodecType.ADPCM_G726LE,
        CodecType.GSM => SDK.Models.CodecType.GSM,
        CodecType.MOV_TEXT => SDK.Models.CodecType.MOV_TEXT,
        CodecType.SUBRIP => SDK.Models.CodecType.SUBRIP,
        CodecType.WEBVTT => SDK.Models.CodecType.WEBVTT,
        CodecType.NONE => SDK.Models.CodecType.None,
        _ => SDK.Models.CodecType.Unknown,
    };

    /// <summary>SDK CodecType (клиентский набор) -> Core CodecType. None и Unknown -> null (кодек не выбран).</summary>
    public static CodecType? ToCoreCodecType(SDK.Models.CodecType? codec) => codec switch
    {
        SDK.Models.CodecType.H264 => CodecType.H264,
        SDK.Models.CodecType.HEVC => CodecType.HEVC,
        SDK.Models.CodecType.VVC => CodecType.VVC,
        SDK.Models.CodecType.VP8 => CodecType.VP8,
        SDK.Models.CodecType.VP9 => CodecType.VP9,
        SDK.Models.CodecType.AV1 => CodecType.AV1,
        SDK.Models.CodecType.MPEG1VIDEO => CodecType.MPEG1VIDEO,
        SDK.Models.CodecType.MPEG2VIDEO => CodecType.MPEG2VIDEO,
        SDK.Models.CodecType.MPEG4 => CodecType.MPEG4,
        SDK.Models.CodecType.MJPEG => CodecType.MJPEG,
        SDK.Models.CodecType.AAC => CodecType.AAC,
        SDK.Models.CodecType.MP3 => CodecType.MP3,
        SDK.Models.CodecType.MP2 => CodecType.MP2,
        SDK.Models.CodecType.OPUS => CodecType.OPUS,
        SDK.Models.CodecType.VORBIS => CodecType.VORBIS,
        SDK.Models.CodecType.FLAC => CodecType.FLAC,
        SDK.Models.CodecType.AC3 => CodecType.AC3,
        SDK.Models.CodecType.EAC3 => CodecType.EAC3,
        SDK.Models.CodecType.DTS => CodecType.DTS,
        SDK.Models.CodecType.PCM_ALAW => CodecType.PCM_ALAW,
        SDK.Models.CodecType.PCM_MULAW => CodecType.PCM_MULAW,
        SDK.Models.CodecType.PCM_S16LE => CodecType.PCM_S16LE,
        SDK.Models.CodecType.PCM_S16BE => CodecType.PCM_S16BE,
        SDK.Models.CodecType.PCM_U8 => CodecType.PCM_U8,
        SDK.Models.CodecType.PCM_S24LE => CodecType.PCM_S24LE,
        SDK.Models.CodecType.PCM_S32LE => CodecType.PCM_S32LE,
        SDK.Models.CodecType.PCM_F32LE => CodecType.PCM_F32LE,
        SDK.Models.CodecType.PCM_F64LE => CodecType.PCM_F64LE,
        SDK.Models.CodecType.ADPCM_G722 => CodecType.ADPCM_G722,
        SDK.Models.CodecType.ADPCM_G726 => CodecType.ADPCM_G726,
        SDK.Models.CodecType.ADPCM_G726LE => CodecType.ADPCM_G726LE,
        SDK.Models.CodecType.GSM => CodecType.GSM,
        SDK.Models.CodecType.MOV_TEXT => CodecType.MOV_TEXT,
        SDK.Models.CodecType.SUBRIP => CodecType.SUBRIP,
        SDK.Models.CodecType.WEBVTT => CodecType.WEBVTT,
        _ => null,
    };

    /// <summary>Core StreamContainer -> SDK StreamContainer.</summary>
    public static SDK.Models.StreamContainer? ToSdkStreamContainer(StreamContainer? container) => container switch
    {
        StreamContainer.Fmp4 => SDK.Models.StreamContainer.Fmp4,
        StreamContainer.Webm => SDK.Models.StreamContainer.Webm,
        _ => null,
    };

    /// <summary>Core StreamTransport -> SDK StreamTransport.</summary>
    public static SDK.Models.StreamTransport ToSdkStreamTransport(StreamTransport transport) => transport switch
    {
        StreamTransport.Ws => SDK.Models.StreamTransport.Ws,
        StreamTransport.Rtsp => SDK.Models.StreamTransport.Rtsp,
        StreamTransport.Http => SDK.Models.StreamTransport.Http,
        StreamTransport.Rtmp => SDK.Models.StreamTransport.Rtmp,
        StreamTransport.Webrtc => SDK.Models.StreamTransport.Webrtc,
        _ => SDK.Models.StreamTransport.Unknown,
    };

    /// <summary>Core GpuEngine -> SDK GpuEngine (клиентский контракт). Незнакомый движок -> general.</summary>
    public static SDK.Models.Responses.GpuEngine ToSdkGpuEngine(TelemetryGpuEngine engine) => engine switch
    {
        TelemetryGpuEngine.General => SDK.Models.Responses.GpuEngine.general,
        TelemetryGpuEngine.Encode => SDK.Models.Responses.GpuEngine.encode,
        TelemetryGpuEngine.Decode => SDK.Models.Responses.GpuEngine.decode,
        TelemetryGpuEngine.Copy => SDK.Models.Responses.GpuEngine.copy,
        TelemetryGpuEngine.Compute => SDK.Models.Responses.GpuEngine.compute,
        TelemetryGpuEngine.VideoProcessing => SDK.Models.Responses.GpuEngine.video_processing,
        _ => SDK.Models.Responses.GpuEngine.general,
    };

    public static OsType ToOsType(this Core.Models.Telemetry.OperatingSystem system) => system switch
    {
        Core.Models.Telemetry.OperatingSystem.windows => OsType.windows,
        Core.Models.Telemetry.OperatingSystem.linux => OsType.linux,
        Core.Models.Telemetry.OperatingSystem.macos => OsType.macos,
        Core.Models.Telemetry.OperatingSystem.freebsd => OsType.freebsd,
        _ => OsType.unknown,
    };
}
