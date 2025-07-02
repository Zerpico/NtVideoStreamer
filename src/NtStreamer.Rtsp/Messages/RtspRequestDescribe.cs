namespace NtStreamer.Rtsp.Messages;

public class RtspRequestDescribe : RtspRequestMessage
{
    public RtspRequestDescribe()
    {
        Command = "DESCRIBE * RTSP/1.0";
    }
}