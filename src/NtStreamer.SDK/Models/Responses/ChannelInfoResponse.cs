namespace NtStreamer.SDK.Models.Responses;

public sealed class ChannelInfoResponse
{
    public string Path { get; set; } = "";
    public bool Enabled { get; set; }
    public bool IsActive { get; set; }
    public SourceConfigInfoResponse? Source { get; set; }
    public IReadOnlyList<TrackInfoResponse>? Tracks { get; set; }

    /// <summary>
    /// Ссылки на поток по каждому поддерживаемому протоколу. Заполняются только
    /// у активного канала: у выключенного пути подключаться не к чему.
    /// </summary>
    public IReadOnlyList<StreamLinkResponse>? Links { get; set; }
}
