using System.Globalization;
using System.Runtime.InteropServices;

namespace NtStreamer.Telemetry.System;

/// <summary>
/// Загрузка CPU всей машины (все процессы), 0..100. Кросс-платформенно и без внешних пакетов:
/// Windows — GetSystemTimes, Linux — /proc/stat. Считается по дельте между замерами, поэтому
/// первый вызов лишь снимает базу и возвращает null.
/// </summary>
internal sealed class MachineCpuSampler
{
    private readonly bool _available;
    private ulong _lastIdle;
    private ulong _lastTotal;
    private bool _hasBaseline;

    public MachineCpuSampler()
    {
        _available = OperatingSystem.IsWindows() || OperatingSystem.IsLinux();
    }

    /// <summary>Снять очередной замер. null — база ещё не набрана либо источник недоступен.</summary>
    public double? Sample()
    {
        if (!_available || !TryReadCounters(out var idle, out var total))
        {
            return null;
        }

        if (!_hasBaseline)
        {
            _lastIdle = idle;
            _lastTotal = total;
            _hasBaseline = true;
            return null;
        }

        var idleDelta = idle - _lastIdle;
        var totalDelta = total - _lastTotal;
        _lastIdle = idle;
        _lastTotal = total;

        if (totalDelta == 0)
        {
            return null;
        }

        // Защита от переполнения/перезапуска счётчиков.
        if (idleDelta > totalDelta)
        {
            return null;
        }

        var busy = (totalDelta - idleDelta) / (double)totalDelta * 100.0;
        return Math.Clamp(busy, 0.0, 100.0);
    }

    private bool TryReadCounters(out ulong idle, out ulong total)
    {
        if (OperatingSystem.IsWindows())
        {
            return TryReadWindows(out idle, out total);
        }

        if (OperatingSystem.IsLinux())
        {
            return TryReadLinux(out idle, out total);
        }

        idle = 0;
        total = 0;
        return false;
    }

    /// <summary>
    /// Windows: kernel time включает idle, поэтому total = kernel + user, idle берётся из kernel.
    /// </summary>
    private static bool TryReadWindows(out ulong idle, out ulong total)
    {
        idle = 0;
        total = 0;

        if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
        {
            return false;
        }

        idle = ToUlong(idleTime);
        total = ToUlong(kernelTime) + ToUlong(userTime);
        return true;
    }

    private static bool TryReadLinux(out ulong idle, out ulong total)
    {
        idle = 0;
        total = 0;

        try
        {
            foreach (var line in File.ReadLines("/proc/stat"))
            {
                if (!line.StartsWith("cpu ", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!TryParseProcStatCpu(line, out idle, out total))
                {
                    return false;
                }

                return true;
            }
        }
        catch
        {
            // Нет /proc/stat — считаем источник недоступным.
        }

        return false;
    }

    /// <summary>
    /// Разобрать строку "cpu user nice system idle iowait irq softirq steal ...".
    /// idle = idle + iowait, total = сумма всех полей. Чистая функция — покрывается тестом.
    /// </summary>
    internal static bool TryParseProcStatCpu(string line, out ulong idle, out ulong total)
    {
        idle = 0;
        total = 0;

        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5 || !string.Equals(parts[0], "cpu", StringComparison.Ordinal))
        {
            return false;
        }

        var idleValue = 0UL;
        var totalValue = 0UL;

        // Поля 1..8: user, nice, system, idle, iowait, irq, softirq, steal.
        // guest/guest_nice (9,10) уже входят в user/nice — их не прибавляем, чтобы не задваивать.
        var lastField = Math.Min(parts.Length - 1, 8);
        for (var i = 1; i <= lastField; i++)
        {
            if (!ulong.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                // Нечисловое поле — пропускаем.
                continue;
            }

            totalValue += value;

            // Поля 4 (idle) и 5 (iowait) по индексу.
            if (i is 4 or 5)
            {
                idleValue += value;
            }
        }

        idle = idleValue;
        total = totalValue;
        return true;
    }

    private static ulong ToUlong(FILETIME time) =>
        ((ulong)time.dwHighDateTime << 32) | time.dwLowDateTime;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }
}
