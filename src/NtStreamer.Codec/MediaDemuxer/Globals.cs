using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NtStreamer.Codec.MediaDemuxer;

public static class Globals
{
    public static readonly Dictionary<string, string> DefaultVideoFormatOpt = new()
        {
            // General
            { "probesize",          (50 * (long)1024 * 1024).ToString() },      // (Bytes) Default 5MB | Higher for weird formats (such as .ts?) and 4K/Hevc
            { "analyzeduration",    (10 * (long)1000 * 1000).ToString() },      // (Microseconds) Default 5 seconds | Higher for network streams

            // HTTP
            { "reconnect",          "1" },                                       // auto reconnect after disconnect before EOF
            { "reconnect_streamed", "1" },                                       // auto reconnect streamed / non seekable streams (this can cause issues with HLS ts segments - disable this or http_persistent)
            { "reconnect_delay_max","7" },                                       // max reconnect delay in seconds after which to give up
            { "user_agent",         "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/92.0.4515.159 Safari/537.36" },

            // HLS
            { "http_persistent",    "0" },                                       // Disables keep alive for HLS - mainly when use reconnect_streamed and non-live HLS streams

            // RTSP
          //  { "rtsp_transport",     "tcp" },                                     // Seems UDP causing issues
        };
}

public enum MediaType
{
    Audio,
    Video,
    Subs
}

public enum InputType
{
    File = 0,
    UNC = 1,
    Web = 2,
}

public enum ColorSpace : int
{
    None = 0,
    BT601 = 1,
    BT709 = 2,
    BT2020 = 3
}
public enum ColorRange : int
{
    None = 0,
    Full = 1,
    Limited = 2
}