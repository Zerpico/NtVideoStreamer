using System.Globalization;

namespace NtStreamer.Rtsp.Messages;

public class RtspResponseMessage : RtspMessage
{
    public const int DefaultTimeout = 60;

    /// <summary>Создаёт экземпляр <see cref="RtspResponseMessage"/> с кодом 200 OK по умолчанию.</summary>
    public RtspResponseMessage()
    {
        // Initialise with a default result code.
        Command = "RTSP/1.0 200 OK";
    }

    private int _returnCode;

    /// <summary> При смене кода текстовая причина ставится дефолтной для этого кода </summary>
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

    /// <summary> Текстовая причина ответа (Reason-Phrase) </summary>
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

    // true, если код в диапазоне 1..399
    public bool IsOk => ReturnCode is > 0 and < 400;

    // Берётся из Session;timeout=..., по умолчанию 60 секунд
    public int Timeout
    {
        get
        {
            if (!Headers.TryGetValue(RtspHeaderNames.Session, out var sessionString) || sessionString == null)
                return DefaultTimeout;

            var parts = sessionString.Split(';');
            if (parts.Length < 2)
                return DefaultTimeout;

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

    // Исходный запрос, с которым связан ответ
    public RtspRequestMessage? OriginalRequest { get; set; }
}
