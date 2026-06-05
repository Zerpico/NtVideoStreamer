using System;
using System.Threading;

namespace NtStreamer.Rtsp.Rtp;

/// <summary>
/// Состояние одного RTP-потока (одного трека одного подписчика):
///   * SSRC — стабильный для всей сессии;
///   * сквозной 16-битный sequence number (с авто-wrap'ом);
///   * базовый timestamp (стартовое значение, к которому добавляется относительный PTS пакета);
///   * счётчики пакетов/байт для RTCP SR (на будущее).
///
/// Всё, что меняется в рантайме (seq/счётчики), читается одним потоком —
/// воркером подписчика, — поэтому достаточно обычных полей.
/// SSRC/clock-rate задаются один раз в конструкторе.
/// </summary>
public sealed class RtpStreamState
{
    private ushort _sequence;
    private long _packets;
    private long _bytes;

    // PTS первого УВИДЕННОГО пакета (для нормализации относительно нуля).
    // Храним в TimeSpan.Ticks (1 тик = 100 нс) — единая единица для всего streaming-ядра.
    // long.MinValue = "ещё не инициализирован".
    private long _firstPtsTicks = long.MinValue;

    /// <summary>Случайный SSRC, фиксированный на время сессии.</summary>
    public uint Ssrc { get; }

    /// <summary>Clock rate (для видео RTP — 90000, для аудио — sample rate).</summary>
    public uint ClockRate { get; }

    /// <summary>Базовое значение RTP timestamp, чтобы клиент не видел "0" в первом пакете.</summary>
    public uint BaseTimestamp { get; }

    /// <summary>Кол-во отправленных RTP-пакетов.</summary>
    public long PacketsSent => Interlocked.Read(ref _packets);

    /// <summary>Кол-во отправленных RTP-байт (только payload + header).</summary>
    public long BytesSent => Interlocked.Read(ref _bytes);

    /// <summary>Последний выданный sequence number (для RTP-Info в ответе на PLAY).</summary>
    public ushort LastSequence => _sequence;

    public RtpStreamState(uint clockRate)
        : this(clockRate, GenerateRandomU32(), GenerateRandomU16(), GenerateRandomU32())
    {
    }

    public RtpStreamState(uint clockRate, uint ssrc, ushort initialSequence, uint baseTimestamp)
    {
        if (clockRate == 0)
            throw new ArgumentOutOfRangeException(nameof(clockRate), "ClockRate must be > 0");

        ClockRate = clockRate;
        Ssrc = ssrc;
        // Храним «следующий-минус-1», чтобы NextSequence сразу вернул initialSequence.
        _sequence = unchecked((ushort)(initialSequence - 1));
        BaseTimestamp = baseTimestamp;
    }

    /// <summary>Сгенерировать следующий sequence number (с автоматическим переполнением).</summary>
    public ushort NextSequence()
    {
        // Single-writer (только worker подписчика). Без локов.
        _sequence = unchecked((ushort)(_sequence + 1));
        return _sequence;
    }

    /// <summary>Зафиксировать отправку пакета — для статистики/RTCP.</summary>
    public void OnPacketSent(int bytes)
    {
        Interlocked.Increment(ref _packets);
        Interlocked.Add(ref _bytes, bytes);
    }

    /// <summary>
    /// Преобразовать «исходный» PTS (в универсальной единице — <see cref="TimeSpan"/>) в RTP timestamp.
    ///
    /// Алгоритм:
    ///   1. На первом пакете запомним PTS₀ — это «нулевая точка» потока.
    ///   2. Для каждого последующего: relative = (pts − PTS₀) в секундах.
    ///   3. RTP-TS = BaseTimestamp + relative * ClockRate  (mod 2³²).
    ///
    /// Это даёт корректные monotonic increments в clock-domain нужного клиенту:
    ///   * для видео H.264 с ClockRate=90000 один кадр @ 25 fps = 3600 тиков;
    ///   * для аудио AAC@48000 один сэмпл = 1 тик, кадр 1024 сэмплов = 1024 тика.
    /// </summary>
    public uint ToRtpTimestamp(TimeSpan pts)
    {
        long ptsTicks = pts.Ticks;

        // CompareExchange чтобы единственный writer (worker подписчика) корректно
        // инициализировал _firstPtsTicks без гонок (на случай будущей многопоточности).
        long first = Interlocked.CompareExchange(ref _firstPtsTicks, ptsTicks, long.MinValue);
        if (first == long.MinValue)
        {
            first = ptsTicks;
        }

        long relativeTicks = ptsTicks - first;
        if (relativeTicks < 0) relativeTicks = 0; // защита от случайного отката PTS

        // ticks → RTP units. Чтобы не переполнить long, делим/умножаем покомпонентно:
        //   whole_seconds * ClockRate + (remainder * ClockRate) / TicksPerSecond
        // remainder < TicksPerSecond (10^7), ClockRate <= 192000 → remainder*ClockRate < 2*10^12 (helo long).
        long wholeSeconds = relativeTicks / TimeSpan.TicksPerSecond;
        long remainder = relativeTicks % TimeSpan.TicksPerSecond;
        long rtpDelta = wholeSeconds * ClockRate
                      + (remainder * ClockRate) / TimeSpan.TicksPerSecond;

        return unchecked((uint)(BaseTimestamp + (uint)rtpDelta));
    }

    /// <summary>
    /// Сбросить накопленную "нулевую точку" PTS (например, после SEEK).
    /// </summary>
    public void ResetPtsOrigin()
    {
        Interlocked.Exchange(ref _firstPtsTicks, long.MinValue);
    }

    private static uint GenerateRandomU32()
    {
        Span<byte> b = stackalloc byte[4];
        System.Security.Cryptography.RandomNumberGenerator.Fill(b);
        return (uint)b[0] << 24 | (uint)b[1] << 16 | (uint)b[2] << 8 | b[3];
    }

    private static ushort GenerateRandomU16()
    {
        Span<byte> b = stackalloc byte[2];
        System.Security.Cryptography.RandomNumberGenerator.Fill(b);
        return (ushort)((b[0] << 8) | b[1]);
    }
}
