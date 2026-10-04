namespace NtStreamer.Client.Core.Models;

/// <summary>Дорожка контейнера в детальной карточке файла хранилища.</summary>
public sealed record StorageStreamRow(string Type, string Codec, string Details, string Bitrate, string Duration);