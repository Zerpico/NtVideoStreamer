using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models;

/// <summary>Внешняя ссылка воспроизведения канала (RTSP и т.п.), собранная из точек входа сервера.</summary>
public sealed record ChannelLink(StreamTransport Transport, string Label, string Url);