using System.Globalization;

namespace NtStreamer.Client.Shared.Formatting;

/// <summary>
/// Форматирование чисел для интерфейса: русские разделители независимо от культуры хоста
/// (в WASM глобализация может быть инвариантной).
/// </summary>
public static class Units
{
    private const char Nbsp = '\u00A0';

    private static readonly NumberFormatInfo Numbers = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = Nbsp.ToString(),
    };

    private static readonly string[] BitrateUnits = ["бит/с", "Кбит/с", "Мбит/с", "Гбит/с", "Тбит/с"];
    private static readonly string[] ByteUnits = ["Б", "КБ", "МБ", "ГБ", "ТБ"];

    public static string Number(long value) => value.ToString("#,0", Numbers);

    /// <summary>Частота дискретизации в герцах: «44,1 кГц».</summary>
    public static string SampleRate(int samplesPerSecond) =>
        $"{(samplesPerSecond / 1000d).ToString("0.##", Numbers)}{Nbsp}кГц";

    /// <summary>Битрейт в бит/с: «3,9 Мбит/с».</summary>
    public static string Bitrate(double bitsPerSecond) => Scaled(bitsPerSecond, 1000, BitrateUnits);

    /// <summary>Объём в байтах: «177 МБ», «31,8 ГБ».</summary>
    public static string Bytes(double bytes) => Scaled(bytes, 1024, ByteUnits);

    /// <summary>Доля от 0 до 100: «14 %».</summary>
    public static string Percent(double percent) => $"{Math.Round(Math.Clamp(percent, 0, 100)).ToString(Numbers)}{Nbsp}%";

    /// <summary>Длительность крупными единицами: «35 с», «44 мин», «3 ч 12 мин», «2 д 4 ч».</summary>
    public static string Duration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
            duration = TimeSpan.Zero;

        if (duration.TotalMinutes < 1)
            return $"{(int)duration.TotalSeconds}{Nbsp}с";
        if (duration.TotalHours < 1)
            return $"{duration.Minutes}{Nbsp}мин";
        if (duration.TotalDays < 1)
            return duration.Minutes == 0 ? $"{duration.Hours}{Nbsp}ч" : $"{duration.Hours}{Nbsp}ч {duration.Minutes}{Nbsp}мин";

        var days = (int)duration.TotalDays;
        return duration.Hours == 0 ? $"{days}{Nbsp}д" : $"{days}{Nbsp}д {duration.Hours}{Nbsp}ч";
    }

    public static string DurationSeconds(double seconds) => Duration(TimeSpan.FromSeconds(Math.Max(0, seconds)));

    /// <summary>Длительность в виде часов, минут и секунд: «00:01:23».</summary>
    public static string ClockDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
            duration = TimeSpan.Zero;

        return string.Create(CultureInfo.InvariantCulture,
            $"{(long)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}");
    }

    public static string ClockDuration(long milliseconds) =>
        ClockDuration(TimeSpan.FromMilliseconds(Math.Max(0, milliseconds)));

    /// <summary>Короткая точность для pipeline latency, отдельная от форматирования uptime.</summary>
    public static string Latency(TimeSpan duration) => duration.TotalMilliseconds < 1000
        ? $"{duration.TotalMilliseconds.ToString("0.##", Numbers)}{Nbsp}мс"
        : $"{duration.TotalSeconds.ToString("0.##", Numbers)}{Nbsp}с";

    /// <summary>Форма слова для числа: <c>Plural(5, "канал", "канала", "каналов")</c> → «каналов».</summary>
    public static string Plural(long count, string one, string few, string many)
    {
        var n = Math.Abs(count) % 100;
        if (n is >= 11 and <= 14)
            return many;

        return (n % 10) switch
        {
            1 => one,
            2 or 3 or 4 => few,
            _ => many,
        };
    }

    private static string Scaled(double value, double step, string[] units)
    {
        if (double.IsNaN(value) || value < 0)
            value = 0;

        var unit = 0;
        while (value >= step && unit < units.Length - 1)
        {
            value /= step;
            unit++;
        }

        var format = unit == 0 || value >= 10 ? "0" : "0.#";
        return $"{value.ToString(format, Numbers)}{Nbsp}{units[unit]}";
    }
}
