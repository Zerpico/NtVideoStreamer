using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NtStreamer.Rtsp.Messages;

public class RtspRequestSetup : RtspRequestMessage
{
    public RtspRequestSetup()
    {
        Command = "SETUP * RTSP/1.0";
    }

    /// <summary> Gets the transports associate with the request. </summary>
    /// <value>The transport.</value>
    public RtspTransport[] GetTransports()
    {
        if (!Headers.TryGetValue(RtspHeaderNames.Transport, out string? transportString) || transportString is null)
        {
            return [new()];
        }

        return transportString.Split(',').Select(RtspTransport.Parse).ToArray();
    }

    public void AddTransport(RtspTransport newTransport)
    {
        var actualTransport = string.Empty;
        if (Headers.TryGetValue(RtspHeaderNames.Transport, out string? value))
        {
            actualTransport = value + ",";
        }
        Headers[RtspHeaderNames.Transport] = actualTransport + newTransport;
    }
}