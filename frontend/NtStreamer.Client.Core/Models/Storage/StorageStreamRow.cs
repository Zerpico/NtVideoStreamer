using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Storage;

/// <summary>Дорожка контейнера в детальной карточке файла хранилища.</summary>
public sealed record StorageStreamRow(
    MediaType MediaType,
    string Type,
    CodecType Codec,
    string Details,
    string Bitrate,
    string Duration);
