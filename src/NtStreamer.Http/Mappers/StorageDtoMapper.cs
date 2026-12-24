using NtStreamer.Infrastructure.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Http.Mappers;

internal static class StorageDtoMapper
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
                Codec = EnumDtoMapper.ToSdkCodecType(video.Codec),
                BitRate = video.BitRate,
                DurationMs = video.DurationMs,
                Width = video.Width,
                Height = video.Height,
                Fps = video.Fps
            },
            StoredAudioStreamInfo audio => new AudioStreamInfoResponse
            {
                Codec = EnumDtoMapper.ToSdkCodecType(audio.Codec),
                BitRate = audio.BitRate,
                DurationMs = audio.DurationMs,
                SampleRate = audio.SampleRate,
                Channels = audio.Channels
            },
            _ => new GenericStreamInfoResponse
            {
                Codec = EnumDtoMapper.ToSdkCodecType(stream.Codec),
                BitRate = stream.BitRate,
                DurationMs = stream.DurationMs
            }
        };
    }
}
