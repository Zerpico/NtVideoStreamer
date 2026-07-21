using System.Text.Json.Serialization;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;
using NtStreamer.Core.Models;

namespace NtStreamer.Http.Responses;

public sealed class ChannelInfo
{
    public string Path { get; init; } = "";
    public bool Enabled { get; init; }
    public bool IsActive { get; init; }
    public SourceConfigInfo? Source { get; init; }
    public IReadOnlyList<TrackInfo>? Tracks { get; init; }

    public static ChannelInfo FromState(SourceConfig source, IMediaChannel? channel)
    {
        if (channel == null)
        {
            return new ChannelInfo
            {
                Path = source.Path,
                Enabled = source.Enabled,
                IsActive = false,
                Source = SourceConfigInfo.FromConfig(source)
            };
        }

        return new ChannelInfo
        {
            Path = channel.Path,
            Enabled = source.Enabled,
            IsActive = true,
            Source = SourceConfigInfo.FromConfig(source),
            Tracks = channel.Tracks.Select(TrackInfo.FromTrack).ToList()
        };
    }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "trackType")]
[JsonDerivedType(typeof(VideoTrackInfo), typeDiscriminator: "video")]
[JsonDerivedType(typeof(AudioTrackInfo), typeDiscriminator: "audio")]
[JsonDerivedType(typeof(GenericTrackInfo), typeDiscriminator: "generic")]
public abstract class TrackInfo
{
    public int Index { get; init; }
    public string TrackId { get; init; } = "";
    public string CodecType { get; init; } = "";
    public string SdpCodecName { get; init; } = "";

    public static TrackInfo FromTrack(MediaTrack track)
    {
        return track switch
        {
            VideoTrack vt => new VideoTrackInfo
            {
                Index = vt.Index,
                TrackId = vt.TrackId,
                CodecType = vt.CodecType.ToString(),
                SdpCodecName = vt.SdpCodecName,
                Width = vt.Width,
                Height = vt.Height,
                FrameRate = vt.FrameRate
            },
            AudioTrack at => new AudioTrackInfo
            {
                Index = at.Index,
                TrackId = at.TrackId,
                CodecType = at.CodecType.ToString(),
                SdpCodecName = at.SdpCodecName,
                SampleRate = at.SampleRate,
                Channels = at.Channels
            },
            _ => new GenericTrackInfo
            {
                Index = track.Index,
                TrackId = track.TrackId,
                CodecType = track.CodecType.ToString(),
                SdpCodecName = track.SdpCodecName
            }
        };
    }
}

public sealed class VideoTrackInfo : TrackInfo
{
    public int Width { get; init; }
    public int Height { get; init; }
    public double FrameRate { get; init; }
}

public sealed class AudioTrackInfo : TrackInfo
{
    public int SampleRate { get; init; }
    public int Channels { get; init; }
}

public sealed class GenericTrackInfo : TrackInfo
{
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "sourceType")]
[JsonDerivedType(typeof(FileSourceConfigInfo), typeDiscriminator: "file")]
[JsonDerivedType(typeof(GeneratorSourceConfigInfo), typeDiscriminator: "generator")]
public abstract class SourceConfigInfo
{
    public string Path { get; init; } = "";
    public bool Enabled { get; init; }

    public static SourceConfigInfo FromConfig(SourceConfig config)
    {
        return config switch
        {
            FileSourceConfig fsc => new FileSourceConfigInfo
            {
                Path = fsc.Path,
                Enabled = fsc.Enabled,
                FilePath = fsc.FilePath,
                Loop = fsc.Loop
            },
            GeneratorSourceConfig gsc => new GeneratorSourceConfigInfo
            {
                Path = gsc.Path,
                Enabled = gsc.Enabled,
                Width = gsc.Width,
                Height = gsc.Height,
                Fps = gsc.Fps
            },
            _ => throw new ArgumentException($"Unknown source type: {config.GetType().Name}")
        };
    }
}

public sealed class FileSourceConfigInfo : SourceConfigInfo
{
    public string FilePath { get; init; } = "";
    public bool Loop { get; init; }
}

public sealed class GeneratorSourceConfigInfo : SourceConfigInfo
{
    public int Width { get; init; }
    public int Height { get; init; }
    public int Fps { get; init; }
}
