using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BeetleX;

namespace NtStreamer.Rtsp.Messages;

public class RtspMessage : IWriteHandler
{
    protected internal string[] commandArray = [string.Empty];

    /// <summary> Gets the headers of the message </summary>
    /// <value>The headers.</value>
    public IDictionary<string, string?> Headers { get; } = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets the command sequence number.
    /// <remarks>If the header is not define or not a valid number it return 0</remarks>
    /// </summary>
    /// <value>The sequence number.</value>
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
        set
        {
            Headers[RtspHeaderNames.CSeq] = value.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary> Gets the session ID. </summary>
    /// <value>The session ID.</value>
    public virtual string? Session
    {
        get => !Headers.TryGetValue(RtspHeaderNames.Session, out string? value) ? null : value;
        set => Headers[RtspHeaderNames.Session] = value;
    }

    /// <summary> Gets or sets the command of the message (first line) </summary>
    /// <value>The command.</value>
    public string Command
    {
        get => commandArray is null ? string.Empty : string.Join(" ", commandArray);
        set => commandArray = value is null ? [string.Empty] : value.Split(' ', 3);
    }

    /// <summary>
    /// Gets or sets the creation time.
    /// </summary>
    /// <value>The creation time.</value>
    public DateTime Creation { get; } = DateTime.UtcNow;

    /// <summary> Gets or sets the body associate with the message. </summary>
    /// <value>Array of byte transmit with the message.</value>
    public string Body { get; set; } = string.Empty;

    public Action<IWriteHandler> Completed { get; set; }

    public void AddHeader(string header, string value)
    {
        Headers[header.Trim()] = value.Trim();
    }

    public void Write(Stream stream)
    {
        if (stream is null)
            throw new ArgumentNullException(nameof(stream));
        if (!stream.CanWrite)
            throw new ArgumentException("Stream CanWrite == false, can't send message to it", nameof(stream));

        var pipeStream = stream.ToPipeStream();

        // output header
        pipeStream.WriteLine(Command);
        foreach (var (key, value) in Headers)
        {
            pipeStream.WriteLine($"{key}: {value}");
        }

        // output body
        if (!string.IsNullOrWhiteSpace(Body))
        {
            pipeStream.WriteLine($"Content-Length: {Body.Length.ToString(CultureInfo.InvariantCulture)}");
            pipeStream.WriteLine("");
            pipeStream.Write(Body);
        }
        else
        {
            pipeStream.WriteLine("");
        }
    }

    public void WriteResp(StreamWriter stream)
    {
        if (stream is null)
            throw new ArgumentNullException(nameof(stream));
        if (!stream.BaseStream.CanWrite)
            throw new ArgumentException("Stream CanWrite == false, can't send message to it", nameof(stream));


        // output header
        stream.WriteLine(Command);
        foreach (var (key, value) in Headers)
        {
            stream.WriteLine($"{key}: {value}");
        }

        // output body
        if (!string.IsNullOrWhiteSpace(Body))
        {
            stream.WriteLine($"Content-Length: {Body.Length.ToString(CultureInfo.InvariantCulture)}");
            stream.WriteLine("");
            stream.Write(Body);
        }
        else
        {
            stream.WriteLine("");
        }
    }
}
