using System.Buffers;
using System.Diagnostics.Contracts;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace NtStreamer.Rtsp.Messages;

public abstract class RtspChunk : ICloneable
{
    /// <summary> Данные (тело) сообщения; по умолчанию пусто </summary>
    public virtual Memory<byte> Data { get; set; } = Memory<byte>.Empty;

    public abstract object Clone();
}

public partial class RtspMessage : RtspChunk
{
    // Regex для проверки версии RTSP в первой строке
#if NET8_0_OR_GREATER
    [GeneratedRegex(@"^RTSP/\d\.\d", RegexOptions.None, 10)]
    private static partial Regex RtspVersionTest();
#else
    private static readonly Regex _rtspVersionTest = new(@"^RTSP/\d\.\d", RegexOptions.Compiled, TimeSpan.FromMilliseconds(10));
    private static Regex RtspVersionTest() => _rtspVersionTest;
#endif

    /// <summary>Создаёт request/response нужного типа по первой строке сообщения</summary>
    /// <param name="aRequestLine">Первая строка (request line или status line)</param>
    /// <returns>Rtsp-сообщение соответствующего типа</returns>
    public static RtspMessage GetRtspMessage(string aRequestLine)
    {
        // We can't determine the message 
        if (string.IsNullOrEmpty(aRequestLine))
            return new RtspMessage();

        var requestParts = aRequestLine.Split(' ', 3);
        RtspMessage returnValue;
        if (requestParts.Length == 3)
        {
            // A request is : Method SP Request-URI SP RTSP-Version
            // A response is : RTSP-Version SP Status-Code SP Reason-Phrase
            // RTSP-Version = "RTSP" "/" 1*DIGIT "." 1*DIGIT
            if (RtspVersionTest().IsMatch(requestParts[2]))
            {
                returnValue = RtspRequestMessage.GetRtspRequest(RtspRequestMessage.ParseRequest(requestParts[0]));
            }
            else if (RtspVersionTest().IsMatch(requestParts[0]))
            {
                returnValue = new RtspResponseMessage();
            }
            else
            {
                returnValue = new RtspMessage();
            }
        }
        else
        {
            returnValue = new RtspMessage();
        }
        returnValue.Command = aRequestLine;
        return returnValue;
    }

    /// <summary>Создаёт экземпляр <see cref="RtspMessage"/></summary>
    public RtspMessage()
    {
    }

    protected internal string[] commandArray = [string.Empty];

    /// <summary> Время создания сообщения (UTC) </summary>
    public DateTime Creation { get; } = DateTime.UtcNow;

    /// <summary> Первая строка сообщения (request line или status line) </summary>
    public string Command
    {
        get => commandArray is null ? string.Empty : string.Join(" ", commandArray);
        set => commandArray = value is null ? [string.Empty] : value.Split(' ', 3);
    }

    /// <summary> Метод запроса: OPTIONS, DESCRIBE, SETUP, PLAY... </summary>
    [Obsolete("Please use RequestTyped in RtspRequest")]
    public string Method => commandArray is null ? string.Empty : commandArray[0];

    /// <summary> Заголовки сообщения (регистронезависимые) </summary>
    public IDictionary<string, string?> Headers { get; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    /// <summary> Добавляет один заголовок из строки формата "Header: Value" </summary>
    /// <param name="line">Строка заголовка</param>
    /// <exception cref="ArgumentNullException"><paramref name="line"/> равен null</exception>
    public void AddHeader(string line)
    {
        if (line is null)
        {
            throw new ArgumentNullException(nameof(line));
        }

        //spliter
        string[] elements = line.Split(':', 2);
        if (elements.Length == 2)
        {
            Headers[elements[0].Trim()] = elements[1].TrimStart();
        }
        else
        {
            // _logger.Warn(CultureInfo.InvariantCulture, "Invalid Header received : -{0}-", line);
        }
    }

    /// <summary> CSeq; если заголовка нет или он не число - 0 </summary>
    public int CSeq
    {
        get
        {
            if (!(Headers.TryGetValue(RtspHeaderNames.CSeq, out string? returnStringValue) &&
                  int.TryParse(returnStringValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int returnValue)))
            {
                returnValue = 0;
            }

            return returnValue;
        }
        set => Headers[RtspHeaderNames.CSeq] = value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary> Id сессии (заголовок Session)  </summary>
    public virtual string? Session
    {
        get => !Headers.TryGetValue(RtspHeaderNames.Session, out string? value) ? null : value;
        set => Headers[RtspHeaderNames.Session] = value;
    }

    /// <summary>Выделяет <see cref="Data"/> по заголовку Content-Length.</summary>
    public void InitialiseDataFromContentLength()
    {
        if (!(Headers.ContainsKey("Content-Length")
              && int.TryParse(Headers["Content-Length"], NumberStyles.Integer, CultureInfo.InvariantCulture, out int dataLength)))
        {
            dataLength = 0;
        }
        Data = new byte[dataLength];
    }

    /// <summary>Приводит заголовок Content-Length в соответствие с <see cref="Data"/>.</summary>
    private void AdjustContentLength()
    {
        if (!Data.IsEmpty)
        {
            Headers["Content-Length"] = Data.Length.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            Headers.Remove("Content-Length");
        }
    }

    /// <summary>Отправляет сообщение в поток.</summary>
    /// <param name="stream">Поток для записи.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> равен null.</exception>
    /// <exception cref="ArgumentException"><paramref name="stream"/> нельзя писать.</exception>
    public void SendTo(Stream stream)
    {
        if (stream is null)
            throw new ArgumentNullException(nameof(stream));
        if (!stream.CanWrite)
        {
            throw new ArgumentException("Stream CanWrite == false, can't send message to it", nameof(stream));
        }
        Contract.EndContractBlock();

        AdjustContentLength();

        StringBuilder outputString = new();
        // output header
        outputString.Append(Command).Append("\r\n");
        foreach (var (key, value) in Headers)
        {
            outputString.Append(key).Append(": ").Append(value).Append("\r\n");
        }
        outputString.Append("\r\n");
        var output = outputString.ToString();
        var buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(output.Length));
        var size = Encoding.UTF8.GetBytes(output, 0, output.Length, buffer, 0);
        lock (stream)
        {
            stream.Write(buffer.AsSpan(0, size));

            // Output data
            if (!Data.IsEmpty)
                stream.Write(Data.Span);
        }
        ArrayPool<byte>.Shared.Return(buffer);
        stream.Flush();
    }

    public ReadOnlySpan<byte> GetResponseRaw()
    {
        AdjustContentLength();

        StringBuilder outputString = new();
        // output header
        outputString.Append(Command).Append("\r\n");
        foreach (var (key, value) in Headers)
        {
            outputString.Append(key).Append(": ").Append(value).Append("\r\n");
        }
        outputString.Append("\r\n");
        if (!Data.IsEmpty)
        {
            outputString.Append(Encoding.UTF8.GetString(Data.Span));
            outputString.Append("\r\n");
        }
        var output = outputString.ToString();
        return Encoding.UTF8.GetBytes(output);
    }

    /// <summary>Строковое представление сообщения для отладки.</summary>
    public override string ToString()
    {
        var stringBuilder = new StringBuilder();

        stringBuilder.Append("Command : ").AppendLine(Command);
        foreach (var (key, value) in Headers)
        {
            stringBuilder.Append("Header : ").Append(key).Append(": ").AppendLine(value);
        }

        if (!Data.IsEmpty)
        {
            stringBuilder.Append("Data :-").Append(Encoding.ASCII.GetString(Data.Span.ToArray())).Append('-').AppendLine();
        }

        return stringBuilder.ToString();
    }

    public override object Clone()
    {
        RtspMessage returnValue = GetRtspMessage(Command);

        foreach (var item in Headers)
        {
            returnValue.Headers.Add(item.Key, item.Value);
        }
        returnValue.Data = Data;
        return returnValue;
    }
}