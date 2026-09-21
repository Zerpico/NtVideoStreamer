using FluentAssertions;
using NtStreamer.Telemetry.Diagnostics;

namespace NtStreamer.Core.Tests;

/// <summary>
/// Поведение расчёта битрейта в скользящем окне. Знаменатель — фактически прошедшее время
/// (now − первый пакет в окне), ограниченное снизу защитным минимумом (доля окна), чтобы пачка
/// пакетов на старте (GOP-кэш) не давала ложный всплеск. Битрейт считается сразу, но корректно.
/// «now» передаётся в GetBitrate явно (та же шкала, что и у пакетов) — детерминированно и тестируемо.
/// </summary>
public class BitrateCalculatorTests
{
    // Шкала тиков = 1 тик на секунду для наглядности: битрейт = bytes*8 / seconds.
    private const double TicksPerSecond = 1.0;

    private static BitrateCalculator Create(double windowSeconds = 10, double alpha = 1.0) =>
        new(windowSeconds, ewmaAlpha: alpha, ticksPerSecond: TicksPerSecond);

    [Fact]
    public void BurstAtStart_DoesNotInflate()
    {
        // Окно 10с → защитный минимум знаменателя = 10 * 0.1 = 1с.
        // Пачка: 100 пакетов по 1000 байт в один момент (t=0). Всего 100_000 байт, now=0.
        var calc = Create(windowSeconds: 10, alpha: 1.0);
        for (int i = 0; i < 100; i++)
            calc.RecordPacket(timestampTicks: 0, bytes: 1000);

        // now=0 → elapsed=0 поднимется до минимума 1с. Битрейт = 100_000*8 / 1 = 800_000,
        // а НЕ огромное значение от деления на ~0.
        var bitrate = calc.GetBitrate(nowTicks: 0);
        bitrate.Should().BeApproximately(800_000, 1_000,
            "на старте делим на защитный минимум, а не на микроинтервал");
    }

    [Fact]
    public void SteadyStream_ComputesRealisticBitrate()
    {
        // Ровный поток: 1 пакет/сек по 1000 байт, окно 10с, без сглаживания (alpha=1).
        var calc = Create(windowSeconds: 10, alpha: 1.0);
        for (int t = 0; t <= 10; t++)
            calc.RecordPacket(timestampTicks: t, bytes: 1000);

        // В окне 11 пакетов = 11_000 байт, прошедшее время = now(10) − первый(0) = 10с.
        // Битрейт = 11_000*8 / 10 = 8_800 бит/с.
        var bitrate = calc.GetBitrate(nowTicks: 10);
        bitrate.Should().BeApproximately(8_800, 1, "реалистичный битрейт ровного потока");
    }

    [Fact]
    public void ComputesImmediately_NoWarmupZero()
    {
        // Битрейт должен считаться сразу (не 0), даже с малым числом пакетов.
        var calc = Create(windowSeconds: 10, alpha: 1.0);
        calc.RecordPacket(timestampTicks: 0, bytes: 5000);
        calc.RecordPacket(timestampTicks: 1, bytes: 5000);

        calc.GetBitrate(nowTicks: 1).Should().BeGreaterThan(0, "нет фазы прогрева с возвратом 0");
    }

    [Fact]
    public void OldPackets_DropOutOfWindow()
    {
        var calc = Create(windowSeconds: 5, alpha: 1.0);

        // Старый гигантский пакет далеко за окном + свежие в окне.
        calc.RecordPacket(timestampTicks: 0, bytes: 1_000_000); // выпадет из окна к now=20
        for (int t = 18; t <= 20; t++)
            calc.RecordPacket(timestampTicks: t, bytes: 1000);

        // now=20, окно 5с → cutoff=15, старый пакет (t=0) выброшен. Остаётся 3*1000 = 3000 байт.
        var bitrate = calc.GetBitrate(nowTicks: 20);
        bitrate.Should().BeLessThan(20_000, "пакеты старше окна выброшены и не завышают битрейт");
    }
}
