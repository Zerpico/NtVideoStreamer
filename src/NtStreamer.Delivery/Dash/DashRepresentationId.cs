namespace NtStreamer.Delivery.Dash;

internal enum DashRepresentationId
{
    Video,
    Audio
}

internal static class DashRepresentationIdExtensions
{
    public static string ToId(this DashRepresentationId id) => id switch
    {
        DashRepresentationId.Video => "video",
        DashRepresentationId.Audio => "audio",
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown DASH representation id.")
    };
}
