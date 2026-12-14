namespace NtStreamer.Rtmp.Protocol;

public static class RtmpStatusCodes
{
    public const string ConnectSuccess = "NetConnection.Connect.Success";
    public const string ConnectRejected = "NetConnection.Connect.Rejected";
    public const string PlayReset = "NetStream.Play.Reset";
    public const string PlayStart = "NetStream.Play.Start";
    public const string PlayStreamNotFound = "NetStream.Play.StreamNotFound";
    public const string PlayFailed = "NetStream.Play.Failed";
    public const string PublishBadName = "NetStream.Publish.BadName";
    public const string PauseFailed = "NetStream.Pause.Failed";
    public const string SeekFailed = "NetStream.Seek.Failed";
    public const string PlayStop = "NetStream.Play.Stop";
}
