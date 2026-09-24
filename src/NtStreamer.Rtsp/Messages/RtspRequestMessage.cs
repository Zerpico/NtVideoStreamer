using System.Text;

namespace NtStreamer.Rtsp.Messages;

public class RtspRequestMessage : RtspMessage
{
    /// <summary>Тип RTSP-запроса.</summary>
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

    /// <summary>Создаёт экземпляр <see cref="RtspRequestMessage"/></summary>
    public RtspRequestMessage()
    {
        Command = "OPTIONS * RTSP/1.0";
    }

    /// <summary> Запрос в строковом виде (первое слово command line) </summary>
    public string Request => commandArray[0];

    /// <summary> Типизированный метод; нераспознанное = UNKNOWN </summary>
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

    // Wildcard REQUEST-URI: "OPTIONS * RTSP/1.0" (keep-alive/ping, RFC 2326 §6)
    public bool RequestUriIsWildcard =>
        commandArray.Length < 2 || string.Equals(commandArray[1], "*", StringComparison.InvariantCulture);

    // Не бросает: RTSP допускает "*" и относительные URI (резолвятся сессией по Content-Base).
    // Wildcard/неразбираемый URI даёт sentinel rtsp://0.0.0.0/, относительный возвращается как есть.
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

    /// <summary>Разбирает метод запроса в <see cref="RequestType"/></summary>
    /// <param name="stringRequest">Строка метода.</param>
    /// <returns>Типизированный метод; нераспознанное -> UNKNOWN</returns>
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

    /// <summary>Создаёт парный OK-ответ с тем же CSeq и Session</summary>
    /// <returns>Rtsp-ответ, соответствующий запросу</returns>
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
