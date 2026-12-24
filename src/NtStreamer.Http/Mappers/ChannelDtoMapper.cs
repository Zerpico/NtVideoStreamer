using NtStreamer.Core.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Http.Mappers;

internal static class ChannelDtoMapper
{
    /// <summary>
    /// Описание самого канала. Способы подключения (ссылки/контейнеры) сюда не входят -
    /// это отдельный саб-ресурс /channels/{path}/playback
    /// </summary>
    /// <param name="legacySizes">Ответ уходит v1-клиенту: тот не прочитает дроби, и стороны сводятся
    /// к целым пикселям либо к «не задано».</param>
    public static ChannelInfoResponse ToChannelInfo(
        NtStreamer.Application.Abstractions.ChannelState state, bool legacySizes)
    {
        var (source, channel, status) = state;
        return new ChannelInfoResponse
        {
            Path = source.Path,
            Enabled = source.Enabled,
            Status = new((SDK.Models.Responses.ChannelPhase)status.Phase,
                status.Problem is { } p ? new(p.Code, p.Message) : null, status.NextAttemptAt),
            Source = SourceConfigDtoMapper.ToSourceConfigInfo(source, legacySizes),
            Tracks = channel?.Tracks.Select(ToTrackInfo).ToList()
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
                MediaType = EnumDtoMapper.ToSdkMediaType(vt.MediaType),
                CodecType = EnumDtoMapper.ToSdkCodecType(vt.CodecType),
                SdpCodecName = vt.SdpCodecName,
                Width = vt.Width,
                Height = vt.Height,
                FrameRate = Math.Round(vt.FrameRate, 2)
            },
            AudioTrack at => new AudioTrackInfoResponse
            {
                Index = at.Index,
                TrackId = at.TrackId,
                MediaType = EnumDtoMapper.ToSdkMediaType(at.MediaType),
                CodecType = EnumDtoMapper.ToSdkCodecType(at.CodecType),
                SdpCodecName = at.SdpCodecName,
                SampleRate = at.SampleRate,
                Channels = at.Channels
            },
            _ => new GenericTrackInfoResponse
            {
                Index = track.Index,
                TrackId = track.TrackId,
                MediaType = EnumDtoMapper.ToSdkMediaType(track.MediaType),
                CodecType = EnumDtoMapper.ToSdkCodecType(track.CodecType),
                SdpCodecName = track.SdpCodecName
            }
        };
    }
}
