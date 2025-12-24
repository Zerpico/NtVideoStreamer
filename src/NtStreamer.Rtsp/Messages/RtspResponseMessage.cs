using System.Globalization;

namespace NtStreamer.Rtsp.Messages;

public class RtspResponseMessage : RtspMessage
{
    public const int DefaultTimeout = 60;

    /// <summary>
    /// Initializes a new instance of the <see cref="RtspResponse"/> class.
    /// </summary>
    public RtspResponseMessage()
    {
        // Initialise with a default result code.
        Command = "RTSP/1.0 200 OK";
    }

    private int _returnCode;

    /// <summary>
    /// Gets or sets the return code of the response.
    /// </summary>
    /// <value>The return code.</value>
    /// <remarks>On change the error message is set to the default one associate with the code</remarks>
    public int ReturnCode
    {
        get
        {
            if (_returnCode == 0 && commandArray.Length >= 2)
            {
                int.TryParse(commandArray[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _returnCode);
            }

            return _returnCode;
        }
        set
        {
            if (ReturnCode != value)
            {
                _returnCode = value;
                // make sure we have the room
                if (commandArray.Length < 3)
                {
                    Array.Resize(ref commandArray, 3);
                }

                commandArray[1] = value.ToString(CultureInfo.InvariantCulture);
                commandArray[2] = RtspCommandNames.GetDefaultError(value);
            }
        }
    }

    /// <summary>
    /// Gets or sets the error/return message.
    /// </summary>
    /// <value>The return message.</value>
    public string ReturnMessage
    {
        get => commandArray.Length < 3 ? string.Empty : commandArray[2];
        set
        {
            // Make sure we have the room
            if (commandArray.Length < 3)
            {
                Array.Resize(ref commandArray, 3);
            }

            commandArray[2] = value;
        }
    }

    /// <summary>
    /// Gets a value indicating whether this instance correspond to an OK response.
    /// </summary>
    /// <value><see langword="true"/> if this instance is OK; otherwise, <see langword="false"/>.</value>
    public bool IsOk => ReturnCode is > 0 and < 400;

    /// <summary>
    /// Gets the timeout in second.
    /// <remarks>The default timeout is 60.</remarks>
    /// </summary>
    /// <value>The timeout.</value>
    public int Timeout
    {
        get
        {
            if (!Headers.TryGetValue(RtspHeaderNames.Session, out var sessionString) || sessionString == null)
                return DefaultTimeout;

            var parts = sessionString.Split(';');
            if (parts.Length < 2) return DefaultTimeout;

            var subParts = parts[1].Split('=');
            if (subParts.Length < 2 || !string.Equals(subParts[0], "TIMEOUT", StringComparison.InvariantCultureIgnoreCase))
            {
                return DefaultTimeout;
            }

            return !int.TryParse(subParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture,
                out var returnValue)
                ? DefaultTimeout
                : returnValue;
        }
        set
        {
            if (!Headers.TryGetValue(RtspHeaderNames.Session, out var sessionString) || sessionString == null)
            {
                return;
            }

            if (value != DefaultTimeout)
            {
                Headers[RtspHeaderNames.Session] =
                    sessionString.Split(';')[0] + ";timeout=" + value.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                //remove timeout part
                Headers[RtspHeaderNames.Session] = sessionString.Split(';')[0];
            }
        }
    }

    /// <summary>
    /// Gets the session ID.
    /// </summary>
    /// <value>The session ID.</value>
    public override string? Session
    {
        get
        {
            if (!Headers.TryGetValue(RtspHeaderNames.Session, out var sessionString) || sessionString is null)
                return null;

            return sessionString.Split(';')[0];
        }
        set
        {
            if (Timeout != DefaultTimeout)
            {
                Headers[RtspHeaderNames.Session] = $"{value};timeout={Timeout.ToString(CultureInfo.InvariantCulture)}";
            }
            else
            {
                Headers[RtspHeaderNames.Session] = value;
            }
        }
    }

    /// <summary>
    /// Gets or sets the original request associate with the response.
    /// </summary>
    /// <value>The original request.</value>
    public RtspRequestMessage? OriginalRequest { get; set; }
}
