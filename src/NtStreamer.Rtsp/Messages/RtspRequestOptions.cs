using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NtStreamer.Rtsp.Messages;

public class RtspRequestOptions : RtspRequestMessage
{
    public RtspRequestOptions()
    {
        Command = "OPTIONS * RTSP/1.0";
    }

    /// <summary>
    /// Gets the associate OK response with the request.
    /// </summary>
    /// <returns>
    /// an Rtsp response corresponding to request.
    /// </returns>
    public override RtspResponseMessage CreateResponse()
    {
        var response = base.CreateResponse();
        // Add generic supported operations.
        response.Headers.Add(RtspHeaderNames.Public, "OPTIONS,DESCRIBE,ANNOUNCE,SETUP,PLAY,PAUSE,TEARDOWN,GET_PARAMETER");

        return response;
    }
}
