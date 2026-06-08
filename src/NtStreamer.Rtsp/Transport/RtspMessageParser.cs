using NtStreamer.Common;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Pipelines;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NtStreamer.Rtsp.Messages;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace NtStreamer.Rtsp.Transport;

public class RtspRtpParser : IDisposable
{
    private byte[] _buffer;
    private int _bufferLength = 0;
    private readonly object _lockObject = new object();
    private bool _expectRtp = false;
    private bool _disposed = false;

    public event Action<RtspRequestMessage> OnNewRtspMessage;
    public event Action<RtpMessage> OnNewRtpMessage;

    public RtspRtpParser(int initialBufferSize = 4096)
    {
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(initialBufferSize, 1024));
    }

    public void Parse(byte[] data, int offset, int size)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(RtspRtpParser));

        lock (_lockObject)
        {
            // Убедимся, что в буфере достаточно места
            EnsureCapacity(size);

            // Добавляем новые данные в буфер
            Buffer.BlockCopy(data, offset, _buffer, _bufferLength, size);
            _bufferLength += size;

            // Обрабатываем все полные сообщения в буфере
            while (ProcessBuffer()) { }
        }
    }

    private bool ProcessBuffer()
    {
        // Если ожидаем RTP, сначала проверяем на RTP
        if (_expectRtp && _bufferLength >= 12) // Минимальный размер RTP заголовка
        {
            if (IsRtpMessage())
            {
                return TryParseRtpMessage();
            }
            else
            {
                _expectRtp = false; // Это не RTP, переключаемся на RTSP
            }
        }

        // Пытаемся распарсить RTSP сообщение
        return TryParseRtspMessage();
    }

    private bool IsRtpMessage()
    {
        if (_bufferLength < 12) return false;

        byte firstByte = _buffer[0];
        byte version = (byte)((firstByte >> 6) & 0x03);

        // RTP version should be 2
        return version == 2;
    }

    private bool TryParseRtpMessage()
    {
        if (_bufferLength < 12) return false;

        byte firstByte = _buffer[0];
        byte secondByte = _buffer[1];

        // Парсим RTP заголовок
        byte version = (byte)((firstByte >> 6) & 0x03);
        bool padding = ((firstByte >> 5) & 0x01) == 1;
        bool extension = ((firstByte >> 4) & 0x01) == 1;
        byte csrcCount = (byte)(firstByte & 0x0F);
        bool marker = ((secondByte >> 7) & 0x01) == 1;
        byte payloadType = (byte)(secondByte & 0x7F);

        // Базовый размер заголовка: 12 байт + CSRC * 4
        int headerLength = 12 + (csrcCount * 4);

        // Проверяем расширение заголовка
        int extensionLength = 0;
        if (extension && _bufferLength >= headerLength + 4)
        {
            extensionLength = (BitConverter.ToUInt16(_buffer, headerLength + 2) + 1) * 4;
            headerLength += 4 + extensionLength;
        }

        // Проверяем padding
        int totalLength = headerLength;
        if (padding && _bufferLength > headerLength)
        {
            byte paddingSize = _buffer[_bufferLength - 1];
            totalLength += paddingSize;
        }

        // Проверяем, есть ли полный RTP пакет
        if (_bufferLength < totalLength)
            return false;

        // Извлекаем RTP пакет
        var rtpMessage = new RtpMessage
        {
            Version = version,
            Padding = padding,
            Extension = extension,
            CsrcCount = csrcCount,
            Marker = marker,
            PayloadType = payloadType,
            SequenceNumber = BitConverter.ToUInt16(_buffer, 2),
            Timestamp = BitConverter.ToUInt32(_buffer, 4),
            Ssrc = BitConverter.ToUInt32(_buffer, 8),
            Payload = new byte[totalLength - headerLength]
        };

        // Копируем полезную нагрузку
        if (rtpMessage.Payload.Length > 0)
        {
            Buffer.BlockCopy(_buffer, headerLength, rtpMessage.Payload, 0, rtpMessage.Payload.Length);
        }

        // Копируем CSRC если есть
        if (csrcCount > 0)
        {
            rtpMessage.Csrc = new uint[csrcCount];
            for (int i = 0; i < csrcCount; i++)
            {
                rtpMessage.Csrc[i] = BitConverter.ToUInt32(_buffer, 12 + i * 4);
            }
        }

        // Удаляем обработанные данные из буфера
        RemoveFromBuffer(totalLength);

        OnNewRtpMessage?.Invoke(rtpMessage);
        _expectRtp = true; // После RTP вероятно следующий тоже RTP
        return true;
    }

    private bool TryParseRtspMessage()
    {
        // Ищем конец заголовка - \r\n\r\n
        int headerEndIndex = FindHeaderEnd();
        if (headerEndIndex == -1)
            return false; // Полный заголовок еще не получен

        // Извлекаем заголовок
        string headerText = Encoding.UTF8.GetString(_buffer, 0, headerEndIndex);
        string[] headerLines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);

        if (headerLines.Length == 0)
            return false;

        // Создаем RTSP сообщение из первой строки
        var message = RtspMessage.GetRtspMessage(headerLines[0]);
        if (message == null)
        {
            // Не удалось распарсить первую строку, очищаем буфер
            RemoveFromBuffer(headerEndIndex + 4);
            return true;
        }

        // Парсим заголовки
        for (int i = 1; i < headerLines.Length; i++)
        {
            if (string.IsNullOrEmpty(headerLines[i]))
                continue;

            ParseHeaderLine(headerLines[i], message);
        }

        message.InitialiseDataFromContentLength();
        // Проверяем наличие тела сообщения (Content-Length)
        if (message.Data.Length > 0)
        {
            int totalMessageLength = headerEndIndex + 4 + message.Data.Length; // +4 для \r\n\r\n

            if (_bufferLength < totalMessageLength)
                return false; // Тело сообщения еще не полностью получено

            // Извлекаем тело сообщения
            message.Data = new Memory<byte>(_buffer, headerEndIndex + 4, message.Data.Length);

            // Удаляем обработанное сообщение из буфера
            RemoveFromBuffer(totalMessageLength);
        }
        else
        {
            // Сообщение без тела
            RemoveFromBuffer(headerEndIndex + 4);
        }

        OnNewRtspMessage?.Invoke(message as RtspRequestMessage);
        _expectRtp = false; // После RTSP сообщения ожидаем следующее RTSP

        // Если это SETUP команда, ожидаем RTP трафик
        if (message is RtspRequestMessage && message.Method == "SETUP")
        {
            _expectRtp = true;
        }

        return true;
    }

    private int FindHeaderEnd()
    {
        for (int i = 0; i < _bufferLength - 3; i++)
        {
            if (_buffer[i] == 0x0D && _buffer[i + 1] == 0x0A &&
                _buffer[i + 2] == 0x0D && _buffer[i + 3] == 0x0A)
            {
                return i;
            }
        }
        return -1;
    }

    private void ParseHeaderLine(string headerLine, RtspMessage message)
    {
        int colonIndex = headerLine.IndexOf(':');
        if (colonIndex > 0)
        {
            message.AddHeader(headerLine);
        }
    }

    private void EnsureCapacity(int additionalSize)
    {
        int requiredCapacity = _bufferLength + additionalSize;
        if (requiredCapacity > _buffer.Length)
        {
            int newCapacity = Math.Max(_buffer.Length * 2, requiredCapacity);
            byte[] newBuffer = ArrayPool<byte>.Shared.Rent(newCapacity);

            // Копируем данные в новый буфер
            Buffer.BlockCopy(_buffer, 0, newBuffer, 0, _bufferLength);

            // Возвращаем старый буфер в пул
            ArrayPool<byte>.Shared.Return(_buffer);

            _buffer = newBuffer;
        }
    }

    private void RemoveFromBuffer(int count)
    {
        if (count < _bufferLength)
        {
            Buffer.BlockCopy(_buffer, count, _buffer, 0, _bufferLength - count);
            _bufferLength -= count;
        }
        else
        {
            _bufferLength = 0;
        }
    }

    public void ClearBuffer()
    {
        lock (_lockObject)
        {
            _bufferLength = 0;
            _expectRtp = false;
        }
    }

    public void Reset()
    {
        ClearBuffer();
    }

    public void ExpectRtp(bool expectRtp)
    {
        _expectRtp = expectRtp;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            lock (_lockObject)
            {
                if (_buffer != null)
                {
                    ArrayPool<byte>.Shared.Return(_buffer);
                    _buffer = null;
                }
            }
            _disposed = true;
        }
    }
}

//public class RtspMessage
//{
//    /// <summary> Request type </summary>
//    public enum RequestType
//    {
//        UNKNOWN,
//        DESCRIBE,
//        ANNOUNCE,
//        GET_PARAMETER,
//        OPTIONS,
//        PAUSE,
//        PLAY,
//        RECORD,
//        REDIRECT,
//        SETUP,
//        SET_PARAMETER,
//        TEARDOWN,
//    }

//    public virtual Memory<byte> Data { get; set; } = Memory<byte>.Empty;
//    public bool IsRequest { get; private set; }
//    public string Method { get; private set; } = ""; // OPTIONS, DESCRIBE, SETUP, etc.
//    public string Url { get; private set; } = "";
//    public string Version { get; private set; } = "RTSP/1.0";

//    // Для ответов
//    public int StatusCode { get; private set; }
//    public string ReasonPhrase { get; private set; } = "";

//    /// <summary>
//    /// Gets the request.
//    /// <remarks>The return value is typed with <see cref="Messages.RtspMessage.RequestType"/> if the value is not
//    /// recognise the value is sent. The string value can be got by <see cref="Request"/></remarks>
//    /// </summary>
//    /// <value>The request.</value>
//    public RequestType RequestTyped
//    {
//        get => ParseRequest(commandArray[0]);
//        set
//        {
//            if (Enum.IsDefined(typeof(Messages.RtspMessage.RequestType), value))
//                commandArray[0] = value.ToString();
//            else
//                commandArray[0] = nameof(Messages.RtspMessage.RequestType.UNKNOWN);
//        }
//    }

//    // Общие поля
//    public Dictionary<string, string> Headers { get; private set; } =
//        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

//    public string Body { get; set; } = "";

//    // Удобные свойства для часто используемых заголовков
//    public int CSeq => Headers.TryGetValue("CSeq", out string cseq) && int.TryParse(cseq, out int result) ? result : 0;
//    public string Session => Headers.TryGetValue("Session", out string session) ? session : "";
//    public string ContentType => Headers.TryGetValue("Content-Type", out string contentType) ? contentType : "";
//    public string Transport => Headers.TryGetValue("Transport", out string transport) ? transport : "";

//    private RtspMessage()
//    {
//    }

//    public static RtspMessage GetRtspMessage(string requestLine)
//    {
//        if (string.IsNullOrEmpty(requestLine))
//            return null;

//        string[] parts = requestLine.Split(' ');
//        var message = new RtspMessage();

//        if (parts.Length >= 3)
//        {
//            // Это запрос (METHOD URL VERSION)
//            message.IsRequest = true;
//            message.Method = parts[0];
//            message.Url = parts[1];
//            message.Version = parts[2];
//        }
//        else if (parts.Length >= 2 && parts[0].StartsWith("RTSP"))
//        {
//            // Это ответ (VERSION CODE REASON)
//            message.IsRequest = false;
//            message.Version = parts[0];

//            if (int.TryParse(parts[1], out int statusCode))
//            {
//                message.StatusCode = statusCode;
//            }
//            else
//            {
//                return null; // Некорректный код статуса
//            }

//            message.ReasonPhrase = parts.Length > 2 ? parts[2] : "";
//        }
//        else
//        {
//            return null; // Некорректный формат первой строки
//        }

//        return message;
//    }

//    /// <summary>
//    /// Initialises the length of the data byte array from content length header.
//    /// </summary>
//    public void InitialiseDataFromContentLength()
//    {
//        if (!(Headers.ContainsKey("Content-Length")
//              && int.TryParse(Headers["Content-Length"], NumberStyles.Integer, CultureInfo.InvariantCulture,
//                  out int dataLength)))
//        {
//            dataLength = 0;
//        }

//        Data = new byte[dataLength];
//    }

//    public void AddHeader(string name, string value)
//    {
//        if (string.IsNullOrEmpty(name))
//            return;

//        Headers[name] = value;
//    }

//    public override string ToString()
//    {
//        if (IsRequest)
//        {
//            return $"{Method} {Url} {Version} (CSeq: {CSeq})";
//        }
//        else
//        {
//            return $"{Version} {StatusCode} {ReasonPhrase} (CSeq: {CSeq})";
//        }
//    }
//}

/// <summary> Gets the associate OK response with the request </summary>
    /// <returns>an Rtsp response corresponding to request.</returns>
    //public virtual RtspResponseMessage CreateResponse()
    //{
    //    var returnValue = new RtspResponseMessage
    //    {
    //        ReturnCode = 200,
    //        CSeq = CSeq,
    //    };
    //    if (Headers.TryGetValue(RtspHeaderNames.Session, out var value))
    //    {
    //        returnValue.Headers[RtspHeaderNames.Session] = value;
    //    }

    //    return returnValue;
        
    //}

public class RtpMessage
{
    public byte Version { get; set; } // 2 bits
    public bool Padding { get; set; } // 1 bit
    public bool Extension { get; set; } // 1 bit
    public byte CsrcCount { get; set; } // 4 bits
    public bool Marker { get; set; } // 1 bit
    public byte PayloadType { get; set; } // 7 bits
    public ushort SequenceNumber { get; set; } // 16 bits
    public uint Timestamp { get; set; } // 32 bits
    public uint Ssrc { get; set; } // 32 bits
    public uint[] Csrc { get; set; } = Array.Empty<uint>(); // 0-15 items, 32 bits each
    public byte[] Payload { get; set; } = Array.Empty<byte>();

    public bool IsAudio => PayloadType >= 0 && PayloadType <= 23;
    public bool IsVideo => PayloadType >= 24 && PayloadType <= 34;

    public override string ToString()
    {
        return $"RTP: Seq={SequenceNumber}, TS={Timestamp}, Type={PayloadType}, Marker={Marker}";
    }
}