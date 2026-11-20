using System.Buffers;
using System.Globalization;
using System.Text;
using NtStreamer.Rtsp.Messages;

namespace NtStreamer.Rtsp.Transport;

public class RtspRtpParser : IDisposable
{
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxBodyBytes = 64 * 1024;
    private const int MaxBufferedBytes = MaxHeaderBytes + MaxBodyBytes;

    private byte[] _buffer;
    private int _bufferLength = 0;
    private readonly object _lockObject = new object();
    private bool _disposed = false;

    /// <summary> Текстовое RTSP-сообщение разобрано целиком </summary>
    public event Action<RtspRequestMessage>? OnNewRtspMessage;

    // Interleaved-кадр (RFC 2326 §10.12): '$' | channel(1) | length(2 BE) | data.
    // Обычно RTCP receiver report для keep-alive/статистики. Второй аргумент - копия данных.
    public event Action<byte, byte[]>? OnInterleavedFrame;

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
            while (ProcessBuffer())
            { }
        }
    }

    private bool ProcessBuffer()
    {
        if (_bufferLength == 0)
            return false;

        // RTSP по TCP мультиплексирует в одной связи два вида данных:
        //   * текстовые RTSP-сообщения (OPTIONS/DESCRIBE/SETUP/...);
        //   * бинарные interleaved-кадры RTP/RTCP, начинающиеся с '$' (0x24) -
        //     RFC 2326 §10.12. Клиент шлёт сюда обычно RTCP receiver report.
        // Если не различать их по '$', RTCP читается как RTSP-текст (поиск \r\n\r\n
        // внутри бинарных данных) -> рассинхрон буфера и "битые" последующие OPTIONS.
        if (_buffer[0] == (byte)'$')
            return TryParseInterleavedFrame();

        return TryParseRtspMessage();
    }

    /// <summary>
    /// Разобрать interleaved-кадр: <c>'$' | channel(1) | length(2, big-endian) | data(length)</c>.
    /// Возвращает false, если кадр ещё не получен целиком (ждём дочитку из сокета).
    /// </summary>
    private bool TryParseInterleavedFrame()
    {
        // Заголовок кадра - 4 байта: '$', channel, и 2 байта длины.
        if (_bufferLength < 4)
            return false;

        byte channel = _buffer[1];
        int length = (_buffer[2] << 8) | _buffer[3]; // network byte order (big-endian)

        int total = 4 + length;
        if (_bufferLength < total)
            return false; // тело кадра ещё не пришло полностью

        // Копируем полезную нагрузку ДО RemoveFromBuffer (после него _buffer сдвинется).
        byte[] payload = length > 0 ? new byte[length] : Array.Empty<byte>();
        if (length > 0)
            Buffer.BlockCopy(_buffer, 4, payload, 0, length);

        RemoveFromBuffer(total);

        OnInterleavedFrame?.Invoke(channel, payload);
        return true;
    }

    private bool TryParseRtspMessage()
    {
        // Ищем конец заголовка - \r\n\r\n
        int headerEndIndex = FindHeaderEnd();
        if (headerEndIndex == -1)
        {
            if (_bufferLength > MaxHeaderBytes)
                throw new InvalidDataException($"RTSP header exceeds {MaxHeaderBytes} bytes.");

            return false; // Полный заголовок еще не получен
        }

        if (headerEndIndex > MaxHeaderBytes)
            throw new InvalidDataException($"RTSP header exceeds {MaxHeaderBytes} bytes.");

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

        // Content-Length проверяем до выделения памяти
        int bodyLength = GetContentLength(message);
        int totalMessageLength = headerEndIndex + 4 + bodyLength; // +4 для \r\n\r\n

        if (_bufferLength < totalMessageLength)
            return false; // Тело сообщения еще не полностью получено

        // Копируем тело ДО RemoveFromBuffer: сдвиг буфера перезаписал бы байты,
        // на которые иначе смотрел бы message.Data.
        message.Data = bodyLength > 0 ? new byte[bodyLength] : Memory<byte>.Empty;
        if (bodyLength > 0)
            _buffer.AsSpan(headerEndIndex + 4, bodyLength).CopyTo(message.Data.Span);

        RemoveFromBuffer(totalMessageLength);

        if (message is not RtspRequestMessage request)
            throw new InvalidDataException("RTSP request line could not be parsed.");

        OnNewRtspMessage?.Invoke(request);
        return true;
    }

    private static int GetContentLength(RtspMessage message)
    {
        if (!message.Headers.TryGetValue("Content-Length", out string? raw) || string.IsNullOrEmpty(raw))
            return 0;

        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int length) || length < 0)
            throw new InvalidDataException($"Invalid RTSP Content-Length '{raw}'.");

        if (length > MaxBodyBytes)
            throw new InvalidDataException($"RTSP body exceeds {MaxBodyBytes} bytes.");

        return length;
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
        if (requiredCapacity > MaxBufferedBytes)
            throw new InvalidDataException($"RTSP buffer exceeds {MaxBufferedBytes} bytes.");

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
        }
    }

    public void Reset()
    {
        ClearBuffer();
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
                }
            }
            _disposed = true;
        }
    }
}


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
