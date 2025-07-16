using BeetleX.EventArgs;
using Microsoft.Extensions.Logging;

namespace BeetleX
{
    public interface IServerHandler
    {
        IServer Server { get; set; }

        void Connecting(IServer server, EventArgs.ConnectingEventArgs e);

        void Connected(IServer server, EventArgs.ConnectedEventArgs e);

        void Log(IServer server, EventArgs.ServerLogEventArgs e);

        void Error(IServer server, EventArgs.ServerErrorEventArgs e);

        void SessionReceive(IServer server, SessionReceiveEventArgs e);

        void SessionPacketDecodeCompleted(IServer server, EventArgs.PacketDecodeCompletedEventArgs e);

        void Disconnect(IServer server, EventArgs.SessionEventArgs e);

        void SessionDetection(IServer server, SessionDetectionEventArgs e);

        void Opened(IServer server);

        //ILogger Logger { get; set; }
    }
}
