using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.Http.Services;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Http.Mappers;

internal static class DtoMapper
{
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

    public static SourceConfigInfoResponse ToSourceConfigInfo(SourceConfig config)
    {
        return config switch
        {
            FileSourceConfig fsc => new FileSourceConfigInfoResponse
            {
                FilePath = fsc.FilePath,
                Loop = fsc.Loop
            },
            GeneratorSourceConfig gsc => new GeneratorSourceConfigInfoResponse
            {
                Width = gsc.Width,
                Height = gsc.Height,
                Fps = gsc.Fps,
                Pattern = Convert(gsc.Pattern)
            },
            _ => throw new ArgumentException($"Unknown source type: {config.GetType().Name}")
        };
    }

    private static SDK.Models.Requests.FrameGeneratorType Convert(Core.Models.FrameGeneratorType generatorType)
    {
        return generatorType switch
        {
            Core.Models.FrameGeneratorType.Box => SDK.Models.Requests.FrameGeneratorType.Box,
            Core.Models.FrameGeneratorType.TvTest => SDK.Models.Requests.FrameGeneratorType.TvTest,
            Core.Models.FrameGeneratorType.MovingBall => SDK.Models.Requests.FrameGeneratorType.MovingBall,
            _ => throw new NotImplementedException(),
        };
    }
}
