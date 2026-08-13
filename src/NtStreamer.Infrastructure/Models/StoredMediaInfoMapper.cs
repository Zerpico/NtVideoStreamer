using NtStreamer.Core.Models;

namespace NtStreamer.Infrastructure.Models;

public static class StoredMediaInfoMapper
{
    public static StoredMediaInfo ToStored(MediaFileInfo info) => new()
    {
        Format = info.Format,
        Bitrate = info.Bitrate,
        DurationMs = (long)info.Duration.TotalMilliseconds,
        Streams = info.Streams.Select(ToStoredStream).ToArray()
    };

    public static MediaFileInfo ToCore(StoredMediaInfo stored) => new()
    {
        Format = stored.Format,
        Bitrate = stored.Bitrate,
        Duration = TimeSpan.FromMilliseconds(stored.DurationMs),
        Streams = stored.Streams.Select(ToCoreStream).ToArray()
    };

    private static StoredMediaStreamInfo ToStoredStream(MediaStreamInfo stream) => stream switch
    {
        VideoStreamInfo video => new StoredVideoStreamInfo
        {
            BitRate = video.BitRate,
            Codec = video.Codec,
            DurationMs = (long)video.Duration.TotalMilliseconds,
            Fps = video.Fps,
            Width = video.Width,
            Height = video.Height
        },
        AudioStreamInfo audio => new StoredAudioStreamInfo
        {
            BitRate = audio.BitRate,
            Codec = audio.Codec,
            DurationMs = (long)audio.Duration.TotalMilliseconds,
            SampleRate = audio.SampleRate,
            Channels = audio.Channels
        },
        _ => new StoredMediaStreamInfo
        {
            BitRate = stream.BitRate,
            Codec = stream.Codec,
            DurationMs = (long)stream.Duration.TotalMilliseconds
        }
    };

    private static MediaStreamInfo ToCoreStream(StoredMediaStreamInfo stream) => stream switch
    {
        StoredVideoStreamInfo video => new VideoStreamInfo
        {
            BitRate = video.BitRate,
            Codec = video.Codec,
            Duration = TimeSpan.FromMilliseconds(video.DurationMs),
            Fps = video.Fps,
            Width = video.Width,
            Height = video.Height
        },
        StoredAudioStreamInfo audio => new AudioStreamInfo
        {
            BitRate = audio.BitRate,
            Codec = audio.Codec,
            Duration = TimeSpan.FromMilliseconds(audio.DurationMs),
            SampleRate = audio.SampleRate,
            Channels = audio.Channels
        },
        _ => new MediaStreamInfo
        {
            BitRate = stream.BitRate,
            Codec = stream.Codec,
            Duration = TimeSpan.FromMilliseconds(stream.DurationMs)
        }
    };
}
