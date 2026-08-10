namespace NtStreamer.Codec.Demuxer;

internal static class MuxerConsts
{
    public static readonly Dictionary<string, string> VideoFormatOpt = new()
    {
        // General
        { "probesize",          (50 * (long)1024 * 1024).ToString() },
        { "analyzeduration",    (10 * (long)1000 * 1000).ToString() },

        // HTTP
        { "reconnect",          "1" }, // auto reconnect after disconnect before EOF
        { "reconnect_streamed", "1" }, // auto reconnect streamed / non seekable streams (this can cause issues with HLS ts segments - disable this or http_persistent)
        { "reconnect_delay_max","7" }, // max reconnect delay in seconds after which to give up
        { "user_agent",         "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/92.0.4515.159 Safari/537.36" },

        // HLS
        { "http_persistent",    "0" }, // Disables keep alive for HLS - mainly when use reconnect_streamed and non-live HLS streams

        // RTSP
        { "rtsp_transport",     "tcp" },
    };
}