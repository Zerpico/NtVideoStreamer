using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Http.Services;
using NtStreamer.Infrastructure.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Http.Mappers;

internal static class DtoMapper
{
    public static UploadFileResponse ToUploadFileInfo(StoredFileInfo stored)
    {
        return new UploadFileResponse
        {
            Id = stored.Id,
            Filename = stored.Filename,
            MimeType = stored.MimeType,
            Length = stored.Length,
            UploadDate = stored.UploadDate,
            MediaInfo = stored.MediaInfo == null ? null : ToMediaInfo(stored.MediaInfo)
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
                Codec = video.Codec,
                BitRate = video.BitRate,
                DurationMs = video.DurationMs,
                Width = video.Width,
                Height = video.Height,
                Fps = video.Fps
            },
            StoredAudioStreamInfo audio => new AudioStreamInfoResponse
            {
                Codec = audio.Codec,
                BitRate = audio.BitRate,
                DurationMs = audio.DurationMs,
                SampleRate = audio.SampleRate,
                Channels = audio.Channels
            },
            _ => new GenericStreamInfoResponse
            {
                Codec = stream.Codec,
                BitRate = stream.BitRate,
                DurationMs = stream.DurationMs
            }
        };
    }

    public static ChannelInfoResponse ToChannelInfo(SourceConfig source, IMediaChannel? channel, StreamLinkFactory links)
    {
        if (channel == null)
        {
            return new ChannelInfoResponse
            {
                Path = source.Path,
                Enabled = source.Enabled,
                IsActive = false,
                Source = ToSourceConfigInfo(source)
            };
        }

        return new ChannelInfoResponse
        {
            Path = channel.Path,
            Enabled = source.Enabled,
            IsActive = true,
            Source = ToSourceConfigInfo(source),
            Tracks = channel.Tracks.Select(ToTrackInfo).ToList(),
            // Только у активного канала: у выключенного пути реестр не отдаёт канал,
            // и подключение по такой ссылке всё равно оборвалось бы.
            Links = links.CreateLinks(channel.Path)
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
                CodecType = vt.CodecType.ToString(),
                SdpCodecName = vt.SdpCodecName,
                Width = vt.Width,
                Height = vt.Height,
                FrameRate = vt.FrameRate
            },
            AudioTrack at => new AudioTrackInfoResponse
            {
                Index = at.Index,
                TrackId = at.TrackId,
                CodecType = at.CodecType.ToString(),
                SdpCodecName = at.SdpCodecName,
                SampleRate = at.SampleRate,
                Channels = at.Channels
            },
            _ => new GenericTrackInfoResponse
            {
                Index = track.Index,
                TrackId = track.TrackId,
                CodecType = track.CodecType.ToString(),
                SdpCodecName = track.SdpCodecName
            }
        };
    }

    public static SDK.Models.SourceConfig ToSourceConfigInfo(SourceConfig config)
    {
        return config switch
        {
            FileSourceConfig fsc => new SDK.Models.FileSourceConfig
            {
                Path = fsc.Path,
                Enabled = fsc.Enabled,
                FilePath = fsc.FilePath,
                StorageFileId = fsc.StorageFileId,
                Loop = fsc.Loop,
                Transcoding = fsc.Transcoding is null ? null : ToSdkTranscoding(fsc.Transcoding)
            },
            GeneratorSourceConfig gsc => new SDK.Models.GeneratorSourceConfig
            {
                Path = gsc.Path,
                Enabled = gsc.Enabled,
                Width = gsc.Width,
                Height = gsc.Height,
                Fps = gsc.Fps,
                Pattern = Convert(gsc.Pattern),
                VideoCodec = gsc.VideoCodec?.ToString()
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
            FilePath = file.FilePath,
            StorageFileId = file.StorageFileId,
            Loop = file.Loop,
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
            VideoCodec = ParseCodecType(generator.VideoCodec)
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

    private static SDK.Models.TranscodingConfig? ToSdkTranscoding(TranscodingConfig tc)
    {
        return new SDK.Models.TranscodingConfig
        {
            Video = tc.Video is null ? null : new SDK.Models.VideoTranscodeConfig
            {
                Codec = tc.Video.Codec.ToString(),
                Width = tc.Video.Width,
                Height = tc.Video.Height,
                Bitrate = tc.Video.Bitrate
            },
            Audio = tc.Audio is null ? null : new SDK.Models.AudioTranscodeConfig
            {
                Codec = tc.Audio.Codec.ToString(),
                SampleRate = tc.Audio.SampleRate,
                Channels = tc.Audio.Channels,
                Bitrate = tc.Audio.Bitrate
            }
        };
    }

    private static TranscodingConfig? ToCoreTranscoding(SDK.Models.TranscodingConfig tc)
    {
        return new TranscodingConfig
        {
            Video = tc.Video is null ? null : new VideoTranscodeConfig
            {
                Codec = ParseCodecType(tc.Video.Codec) ?? CodecType.H264,
                Width = tc.Video.Width,
                Height = tc.Video.Height,
                Bitrate = tc.Video.Bitrate
            },
            Audio = tc.Audio is null ? null : new AudioTranscodeConfig
            {
                Codec = ParseCodecType(tc.Audio.Codec) ?? CodecType.AAC,
                SampleRate = tc.Audio.SampleRate,
                Channels = tc.Audio.Channels,
                Bitrate = tc.Audio.Bitrate
            }
        };
    }

    private static CodecType? ParseCodecType(string? codecString)
    {
        if (string.IsNullOrWhiteSpace(codecString))
            return null;

        if (Enum.TryParse<CodecType>(codecString, ignoreCase: true, out var codec))
            return codec;

        return null;
    }
}
