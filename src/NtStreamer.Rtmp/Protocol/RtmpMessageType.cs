namespace NtStreamer.Rtmp.Protocol;

public static class RtmpMessageType
{
    public const byte SetChunkSize = 1;
    public const byte Abort = 2;
    public const byte Acknowledgement = 3;
    public const byte UserControl = 4;
    public const byte WindowAckSize = 5;
    public const byte SetPeerBandwidth = 6;
    public const byte Audio = 8;
    public const byte Video = 9;
    public const byte FlexStream = 15;
    public const byte FlexObject = 16;
    public const byte FlexMessage = 17;
    public const byte Data = 18;
    public const byte SharedObject = 19;
    public const byte Invoke = 20;
    public const byte Aggregate = 22;
}
