using System.Text;

namespace NtStreamer.Rtsp.Messages;

public class RtspRequestMessage : RtspMessage
{
    /// <summary> Request type </summary>
    public enum RequestType
    {
        UNKNOWN,
        DESCRIBE,
        ANNOUNCE,
        GET_PARAMETER,
        OPTIONS,
        PAUSE,
        PLAY,
        RECORD,
        REDIRECT,
        SETUP,
        SET_PARAMETER,
        TEARDOWN,
    }

    /// <summary> Initializes a new instance of the <see cref="RtspRequestMessage"/> class. </summary>
    public RtspRequestMessage()
    {
        Command = "OPTIONS * RTSP/1.0";
    }

    /// <summary> Gets the request. </summary>
    /// <value>The request in string format.</value>
    public string Request => commandArray[0];

    /// <summary>
    /// Gets the request.
    /// <remarks>The return value is typed with <see cref="RtspRequestMessage.RequestType"/> if the value is not
    /// recognise the value is sent. The string value can be got by <see cref="Request"/></remarks>
    /// </summary>
    /// <value>The request.</value>
    public RequestType RequestTyped
    {
        get => ParseRequest(commandArray[0]);
        set
        {
            if (Enum.IsDefined(typeof(RequestType), value))
                commandArray[0] = value.ToString();
            else
                commandArray[0] = nameof(RequestType.UNKNOWN);
        }
    }

    private Uri? _rtspUri;

    /// <summary>
    /// Wildcard REQUEST-URI (<c>OPTIONS * RTSP/1.0</c> — keep-alive/ping, RFC 2326 §6).
    /// </summary>
    public bool RequestUriIsWildcard =>
        commandArray.Length < 2 || string.Equals(commandArray[1], "*", StringComparison.InvariantCulture);

    /// <summary> Gets the Rtsp asked URI. </summary>
    /// <value>The Rtsp asked URI.</value>
    /// <remarks>
    /// Never throws: RTSP allows <c>*</c> and relative REQUEST-URIs (resolved against the last
    /// Content-Base by the session). A wildcard or unparsable URI yields an absolute sentinel
    /// (<c>rtsp://0.0.0.0/</c>) so callers can log/print it; a relative reference is returned as a
    /// relative <see cref="Uri"/>.
    /// </remarks>
    public Uri RtspUri
    {
        get
        {
            if (RequestUriIsWildcard)
                return WildcardUri;

            if (_rtspUri == null)
            {
                if (!Uri.TryCreate(commandArray[1], UriKind.RelativeOrAbsolute, out _rtspUri!) ||
                    !_rtspUri.IsAbsoluteUri && string.IsNullOrEmpty(_rtspUri.OriginalString))
                {
                    _rtspUri = WildcardUri;
                }
            }
            return _rtspUri;
        }
        set
        {
            _rtspUri = value;
            if (commandArray.Length < 2)
            {
                Array.Resize(ref commandArray, 3);
            }
            commandArray[1] = value != null ? value.ToString() : "*";
        }
    }

    private static readonly Uri WildcardUri = new("rtsp://0.0.0.0/");

    //public static RtspRequestMessage CreateRtspRequestMessage(PipeStream stream)
    //{
    //    var request = ParseMethod(stream.ReadLine());

    //    // read headers
    //    string line;
    //    while ((line = stream.ReadLine()) != null)
    //    {
    //        if (string.IsNullOrWhiteSpace(line))
    //        {
    //            break; // Конец заголовков
    //        }

    //        string[] headerParts = line.Split(new[] { ':' }, 2);
    //        if (headerParts.Length == 2)
    //        {
    //            request.AddHeader(headerParts[0], headerParts[1]);
    //        }
    //    }

    //    // read body
    //    StringBuilder builder = new();
    //    while ((line = stream.ReadLine()) != null)
    //    {
    //        builder.AppendLine(line);
    //    }

    //    request.Body = builder.ToString();

    //    return request;
    //}

    private static RtspRequestMessage ParseMethod(string requestLine)
    {
        //parse first line in header
        var requestParts = requestLine.Split(' ', 3);
        if (requestParts.Length != 3)
            return new RtspRequestMessage();

        var request = GetRtspRequest(ParseRequest(requestParts[0]));
        request.Command = requestLine;
        return request;
    }

    /// <summary> Parses the request command </summary>
    /// <param name="aStringRequest">A string request command.</param>
    /// <returns>The typed request.</returns>
    internal static RequestType ParseRequest(string stringRequest)
    {
        if (!Enum.TryParse(stringRequest, ignoreCase: true, out RequestType returnValue))
            returnValue = RequestType.UNKNOWN;
        return returnValue;
    }

    internal static RtspRequestMessage GetRtspRequest(RequestType requestType)
    {
        return requestType switch
        {
            RequestType.OPTIONS => new RtspRequestOptions(),
            RequestType.DESCRIBE => new RtspRequestDescribe(),
            RequestType.SETUP => new RtspRequestSetup(),
            // RequestType.PLAY => new RtspRequestPlay(),
            // RequestType.PAUSE => new RtspRequestPause(),
            // RequestType.TEARDOWN => new RtspRequestTeardown(),
            // RequestType.GET_PARAMETER => new RtspRequestGetParameter(),
            // RequestType.ANNOUNCE => new RtspRequestAnnounce(),
            // RequestType.RECORD => new RtspRequestRecord(),
            /*
            RequestType.REDIRECT => new RtspRequestRedirect(),
            RequestType.SET_PARAMETER => new RtspRequestSetParameter(),
            */
            _ => new RtspRequestMessage(),
        };
    }

    /// <summary> Gets the associate OK response with the request </summary>
    /// <returns>an Rtsp response corresponding to request.</returns>
    public virtual RtspResponseMessage CreateResponse()
    {
        var returnValue = new RtspResponseMessage
        {
            ReturnCode = 200,
            CSeq = CSeq,
        };
        if (Headers.TryGetValue(RtspHeaderNames.Session, out var value))
        {
            returnValue.Headers[RtspHeaderNames.Session] = value;
        }

        return returnValue;
    }
}
