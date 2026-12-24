using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Http.Mappers;

internal static class SourceConfigDtoMapper
{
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
                VideoCodec = gsc.VideoCodec is { } videoCodec ? EnumDtoMapper.ToSdkCodecType(videoCodec) : null,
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

    public static SourceConfig ToSourceConfig(SDK.Models.SourceConfig sdkConfig) => sdkConfig switch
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
            VideoCodec = EnumDtoMapper.ToCoreCodecType(generator.VideoCodec),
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
                Codec = EnumDtoMapper.ToSdkCodecType(tc.Video.Codec),
                Width = legacySizes ? LegacySide(tc.Video.Width) : tc.Video.Width,
                Height = legacySizes ? LegacySide(tc.Video.Height) : tc.Video.Height,
                Bitrate = tc.Video.Bitrate,
                MaxBitrate = tc.Video.MaxBitrate,
                Quality = tc.Video.Quality
            },
            Audio = tc.Audio is null ? null : new SDK.Models.AudioTranscodeConfig
            {
                Codec = EnumDtoMapper.ToSdkCodecType(tc.Audio.Codec),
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
                Codec = EnumDtoMapper.ToCoreCodecType(tc.Video.Codec) ?? CodecType.H264,
                Width = tc.Video.Width,
                Height = tc.Video.Height,
                Bitrate = tc.Video.Bitrate,
                MaxBitrate = tc.Video.MaxBitrate,
                Quality = tc.Video.Quality
            },
            Audio = tc.Audio is null ? null : new AudioTranscodeConfig
            {
                Codec = EnumDtoMapper.ToCoreCodecType(tc.Audio.Codec) ?? CodecType.AAC,
                SampleRate = SampleRate.TryCreate(tc.Audio.SampleRate.Hz, out var coreRate) ? coreRate : default,
                Channels = tc.Audio.Channels,
                Bitrate = tc.Audio.Bitrate
            }
        };
    }
}
