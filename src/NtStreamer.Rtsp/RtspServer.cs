using BeetleX;
using BeetleX.EventArgs;

namespace NtStreamer.Rtsp;

public class RtspServer : ServerHandlerBase
{
    public override void SessionReceive(IServer server, SessionReceiveEventArgs e)
    {
        var pipeStream = e.Stream.ToPipeStream();
        var value = pipeStream.ReadToEnd();
        pipeStream.Write(value);
        pipeStream.Flush();
        base.SessionReceive(server, e);
    }
}
