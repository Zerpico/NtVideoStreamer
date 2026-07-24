using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Http.Mappers;

internal static class DtoMapper
{
    public static ChannelInfoResponse ToChannelInfo(SourceConfig source, IMediaChannel? channel)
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
                Fps = gsc.Fps
            },
            _ => throw new ArgumentException($"Unknown source type: {config.GetType().Name}")
        };
    }
}
