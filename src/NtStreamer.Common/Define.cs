// ReSharper disable InconsistentNaming
namespace NtStreamer.Common;

public static class Define
{
    private const string PROTOCOL_FRAME = "frame";
    private const string PROTOCOL_RTSP = "rtsp";
    private const string PROTOCOL_RTMP = "rtmp";
    private const string PROTOCOL_HTTP_FLV = "http-flv";
    public const string PROTOCOL_HTTP_FMP4 = "http-fmp4";
    public const string PROTOCOL_HLS = "hls";
    public const string PROTOCOL_RTP = "rtp";
    public const string PROTOCOL_WEBRTC = "webrtc";
    public const string PROTOCOL_GB28181 = "gb28181";
    public const string PROTOCOL_EHOME2 = "ehome2";
    public const string PROTOCOL_EHOME4 = "ehome4";
    public const string PROTOCOL_EHOME5 = "ehome5";
    public const string PROTOCOL_JT1078 = "jt1078";
    public const string PROTOCOL_TS = "ts";
    public const string PROTOCOL_PS = "ps";
    public const string PROTOCOL_MP4 = "mp4";
    public const string PROTOCOL_SRT = "srt";
    public const string PROTOCOL_WEBSOCKET = "websocket";
     
    public const string DEFAULT_TYPE = "normal";
    public const string DEFAULT_VHOST = "vhost";
     
    public const string SERVER_NAME = "SimpleMediaServer";
}