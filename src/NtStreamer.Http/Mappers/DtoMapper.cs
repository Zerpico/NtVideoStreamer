using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Delivery;
using NtStreamer.Http.Services;
using NtStreamer.Infrastructure.Models;
using NtStreamer.SDK.Models.Responses;
using TelemetryGpuEngine = NtStreamer.Telemetry.Gpu.GpuEngine;

namespace NtStreamer.Http.Mappers;

internal static class DtoMapper
{
    public static UploadFileResponse ToUploadFileInfo(StoredFileInfo stored, bool includeThumbnail = false)
    {
        return new UploadFileResponse
        {
            Id = stored.Id,
            Filename = stored.Filename,
            MimeType = stored.MimeType,
            Length = stored.Length,
            UploadDate = stored.UploadDate,
            MediaInfo = stored.MediaInfo == null ? null : ToMediaInfo(stored.MediaInfo),
            Thumbnail = includeThumbnail ? stored.Thumbnail : null
        };
    }

    /// <summary>
    /// Страница перечня файлов: те же <see cref="UploadFileResponse"/>, что и в v1-списке, плюс принятое
    /// сервером окно и признак «ещё есть». Превью в строки не кладётся - для него отдельный эндпоинт.
    /// </summary>
    public static StorageFilePageResponse ToStorageFilePage(StoredFilePage page, int limit, int offset, string? search = null)
    {
        List<UploadFileResponse> items = page.Items.Select(stored => ToUploadFileInfo(stored)).ToList();

        return new StorageFilePageResponse
        {
            Items = items,
            TotalCount = page.TotalCount,
            Limit = limit,
            Offset = offset,
            Search = search,
            HasMore = offset + items.Count < page.TotalCount
        };
    }

    public static MediaInfoResponse ToMediaInfo(StoredMediaInfo info)
    {
        return new MediaInfoResponse
        {
            Format = info.Format,
            Bitrate = info.Bitrate,
            DurationMs = info.DurationMs,
            Streams = info.Streams.Select(ToMediaStreamInfo).ToList()
        };
    }

    public static MediaStreamInfoResponse ToMediaStreamInfo(StoredMediaStreamInfo stream)
    {
        return stream switch
        {
            StoredVideoStreamInfo video => new VideoStreamInfoResponse
            {
                Codec = ToSdkCodecType(video.Codec),
                BitRate = video.BitRate,
                DurationMs = video.DurationMs,
                Width = video.Width,
                Height = video.Height,
                Fps = video.Fps
            },
            StoredAudioStreamInfo audio => new AudioStreamInfoResponse
            {
                Codec = ToSdkCodecType(audio.Codec),
                BitRate = audio.BitRate,
                DurationMs = audio.DurationMs,
                SampleRate = audio.SampleRate,
                Channels = audio.Channels
            },
            _ => new GenericStreamInfoResponse
            {
                Codec = ToSdkCodecType(stream.Codec),
                BitRate = stream.BitRate,
                DurationMs = stream.DurationMs
            }
        };
    }

    /// <summary>
    /// Описание самого канала. Способы подключения (ссылки/контейнеры) сюда не входят -
    /// это отдельный саб-ресурс /channels/{path}/playback
    /// </summary>
    /// <param name="legacySizes">Ответ уходит v1-клиенту: тот не прочитает дроби, и стороны сводятся
    /// к целым пикселям либо к «не задано».</param>
    public static ChannelInfoResponse ToChannelInfo(
        SourceConfig source, IMediaChannel? channel, bool legacySizes)
    {
        // Канал без треков - источник ещё подключается: включён, но не активен.
        if (channel == null || channel.Tracks.Count == 0)
        {
            return new ChannelInfoResponse
            {
                Path = source.Path,
                Enabled = source.Enabled,
                IsActive = false,
                Source = ToSourceConfigInfo(source, legacySizes)
            };
        }

        return new ChannelInfoResponse
        {
            Path = channel.Path,
            Enabled = source.Enabled,
            IsActive = true,
            Source = ToSourceConfigInfo(source, legacySizes),
            Tracks = channel.Tracks.Select(ToTrackInfo).ToList()
        };
    }

    public static TrackInfoResponse ToTrackInfo(MediaTrack track)
    {
        return track switch
        {
            VideoTrack vt => new VideoTrackInfoResponse
            {
                Index = vt.Index,
                TrackId = vt.TrackId,
                MediaType = ToSdkMediaType(vt.MediaType),
                CodecType = ToSdkCodecType(vt.CodecType),
                SdpCodecName = vt.SdpCodecName,
                Width = vt.Width,
                Height = vt.Height,
                FrameRate = Math.Round(vt.FrameRate, 2)
            },
            AudioTrack at => new AudioTrackInfoResponse
            {
                Index = at.Index,
                TrackId = at.TrackId,
                MediaType = ToSdkMediaType(at.MediaType),
                CodecType = ToSdkCodecType(at.CodecType),
                SdpCodecName = at.SdpCodecName,
                SampleRate = at.SampleRate,
                Channels = at.Channels
            },
            _ => new GenericTrackInfoResponse
            {
                Index = track.Index,
                TrackId = track.TrackId,
                MediaType = ToSdkMediaType(track.MediaType),
                CodecType = ToSdkCodecType(track.CodecType),
                SdpCodecName = track.SdpCodecName
            }
        };
    }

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

    public static SDK.Models.SourceConfig ToSourceConfigInfo(SourceConfig config, bool legacySizes)
    {
        return config switch
        {
            FileSourceConfig fsc => new SDK.Models.FileSourceConfig
            {
                Path = fsc.Path,
                Enabled = fsc.Enabled,
                // Легаси-канал с прямым путём на диске приходит без идентификатора: в контракте пути
                // больше нет, и клиент покажет такой канал как «файл не выбран».
                StorageFileId = fsc.StorageFileId,
                Transcoding = fsc.Transcoding is null ? null : ToSdkTranscoding(fsc.Transcoding, legacySizes)
            },
            GeneratorSourceConfig gsc => new SDK.Models.GeneratorSourceConfig
            {
                Path = gsc.Path,
                Enabled = gsc.Enabled,
                Width = gsc.Width,
                Height = gsc.Height,
                Fps = gsc.Fps,
                Pattern = Convert(gsc.Pattern),
                VideoCodec = gsc.VideoCodec is { } videoCodec ? ToSdkCodecType(videoCodec) : null,
                Bitrate = gsc.Bitrate,
                MaxBitrate = gsc.MaxBitrate,
                Quality = gsc.Quality
            },
            DeviceSourceConfig dsc => new SDK.Models.DeviceSourceConfig
            {
                Path = dsc.Path,
                Enabled = dsc.Enabled,
                VideoDeviceId = dsc.VideoDeviceId,
                VideoMode = dsc.VideoMode is null ? null : DeviceDtoMapper.ToSdk(dsc.VideoMode),
                AudioDeviceId = dsc.AudioDeviceId,
                AudioMode = dsc.AudioMode is null ? null : DeviceDtoMapper.ToAudioCapability(dsc.AudioMode),
                Transcoding = dsc.Transcoding is null ? null : ToSdkTranscoding(dsc.Transcoding, legacySizes)
            },
            _ => throw new ArgumentException($"Unknown source type: {config.GetType().Name}")
        };
    }

    public static Core.Configuration.SourceConfig ToSourceConfig(SDK.Models.SourceConfig sdkConfig) => sdkConfig switch
    {
        SDK.Models.FileSourceConfig file => new FileSourceConfig
        {
            Path = file.Path,
            Enabled = file.Enabled,
            // Путь на диске сервера через API больше не задаётся: канал берёт файл из хранилища.
            // Запись приходит уже проверенной эндпоинтом (400 на пустой идентификатор), здесь - защита
            // от прямого вызова маппера в обход валидации.
            StorageFileId = file.StorageFileId ?? throw new ArgumentException(
                "Файл источника задаётся идентификатором медиахранилища: storageFileId обязателен."),
            Transcoding = file.Transcoding is null ? null : ToCoreTranscoding(file.Transcoding)
        },
        SDK.Models.GeneratorSourceConfig generator => new GeneratorSourceConfig
        {
            Path = generator.Path,
            Enabled = generator.Enabled,
            Width = generator.Width,
            Height = generator.Height,
            Fps = generator.Fps,
            Pattern = Convert(generator.Pattern),
            VideoCodec = ToCoreCodecType(generator.VideoCodec),
            Bitrate = generator.Bitrate,
            MaxBitrate = generator.MaxBitrate,
            Quality = generator.Quality
        },
        SDK.Models.DeviceSourceConfig device => new DeviceSourceConfig
        {
            Path = device.Path,
            Enabled = device.Enabled,
            VideoDeviceId = device.VideoDeviceId,
            VideoMode = device.VideoMode is null ? null : DeviceDtoMapper.ToCore(device.VideoMode),
            AudioDeviceId = device.AudioDeviceId,
            AudioMode = device.AudioMode is null ? null : DeviceDtoMapper.ToCore(device.AudioMode),
            Transcoding = device.Transcoding is null ? null : ToCoreTranscoding(device.Transcoding)
        },
        _ => throw new ArgumentException($"Unknown source type: {sdkConfig.GetType().Name}")
    };

    private static SDK.Models.FrameGeneratorType Convert(Core.Configuration.FrameGeneratorType generatorType)
    {
        return generatorType switch
        {
            Core.Configuration.FrameGeneratorType.Box => SDK.Models.FrameGeneratorType.Box,
            Core.Configuration.FrameGeneratorType.TvTest => SDK.Models.FrameGeneratorType.TvTest,
            Core.Configuration.FrameGeneratorType.MovingBall => SDK.Models.FrameGeneratorType.MovingBall,
            Core.Configuration.FrameGeneratorType.Checkerboard => SDK.Models.FrameGeneratorType.Checkerboard,
            Core.Configuration.FrameGeneratorType.ScrollingBars => SDK.Models.FrameGeneratorType.ScrollingBars,
            _ => throw new NotImplementedException(),
        };
    }

    private static Core.Configuration.FrameGeneratorType Convert(SDK.Models.FrameGeneratorType sdkGeneratorType)
    {
        return sdkGeneratorType switch
        {
            SDK.Models.FrameGeneratorType.Box => Core.Configuration.FrameGeneratorType.Box,
            SDK.Models.FrameGeneratorType.TvTest => Core.Configuration.FrameGeneratorType.TvTest,
            SDK.Models.FrameGeneratorType.MovingBall => Core.Configuration.FrameGeneratorType.MovingBall,
            SDK.Models.FrameGeneratorType.Checkerboard => Core.Configuration.FrameGeneratorType.Checkerboard,
            SDK.Models.FrameGeneratorType.ScrollingBars => Core.Configuration.FrameGeneratorType.ScrollingBars,
            _ => throw new NotImplementedException(),
        };
    }

    private static SDK.Models.TranscodingConfig? ToSdkTranscoding(TranscodingConfig tc, bool legacySizes)
    {
        return new SDK.Models.TranscodingConfig
        {
            Video = tc.Video is null ? null : new SDK.Models.VideoTranscodeConfig
            {
                Codec = ToSdkCodecType(tc.Video.Codec),
                Width = legacySizes ? LegacySide(tc.Video.Width) : tc.Video.Width,
                Height = legacySizes ? LegacySide(tc.Video.Height) : tc.Video.Height,
                Bitrate = tc.Video.Bitrate,
                MaxBitrate = tc.Video.MaxBitrate,
                Quality = tc.Video.Quality
            },
            Audio = tc.Audio is null ? null : new SDK.Models.AudioTranscodeConfig
            {
                Codec = ToSdkCodecType(tc.Audio.Codec),
                SampleRate = SDK.Models.SampleRate.TryCreate(tc.Audio.SampleRate.Hz, out var sdkRate) ? sdkRate : default,
                Channels = tc.Audio.Channels,
                Bitrate = tc.Audio.Bitrate
            }
        };
    }

    /// <summary>
    /// Значение, которое прочитает клиент без дробей: пиксели - чётные целые, всё остальное - «не задано».
    /// Долю и пропорцию старый клиент не поймёт, а испортить весь список может один канал.
    /// </summary>
    private static double? LegacySide(double? value)
    {
        if (SDK.Models.TranscodeCatalog.Unit(value) != SDK.Models.SizeUnit.Pixels)
            return null;

        double pixels = Math.Min(value!.Value, SDK.Models.TranscodeCatalog.MaxSize);
        return Math.Floor(pixels / 2.0) * 2.0;
    }

    private static TranscodingConfig? ToCoreTranscoding(SDK.Models.TranscodingConfig tc)
    {
        return new TranscodingConfig
        {
            Video = tc.Video is null ? null : new VideoTranscodeConfig
            {
                Codec = ToCoreCodecType(tc.Video.Codec) ?? CodecType.H264,
                Width = tc.Video.Width,
                Height = tc.Video.Height,
                Bitrate = tc.Video.Bitrate,
                MaxBitrate = tc.Video.MaxBitrate,
                Quality = tc.Video.Quality
            },
            Audio = tc.Audio is null ? null : new AudioTranscodeConfig
            {
                Codec = ToCoreCodecType(tc.Audio.Codec) ?? CodecType.AAC,
                SampleRate = SampleRate.TryCreate(tc.Audio.SampleRate.Hz, out var coreRate) ? coreRate : default,
                Channels = tc.Audio.Channels,
                Bitrate = tc.Audio.Bitrate
            }
        };
    }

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
        _ => OsType.unknown
    };
}
