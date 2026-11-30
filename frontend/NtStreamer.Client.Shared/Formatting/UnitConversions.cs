namespace NtStreamer.Client.Shared.Formatting;

/// <summary>Named numeric conversions for values crossing API/UI unit boundaries.</summary>
public static class UnitConversions
{
    public static int KilobitsPerSecondToBitsPerSecond(int kilobitsPerSecond) =>
        checked(kilobitsPerSecond * 1000);

    public static int BitsPerSecondToKilobitsPerSecond(int bitsPerSecond) => bitsPerSecond / 1000;

    /// <summary>Decimal MB, used for graph data where the visible unit is MB.</summary>
    public static double BytesToMegabytes(double bytes) => bytes / 1_000_000d;

    public static double BytesPerSecondToBitsPerSecond(double bytesPerSecond) => bytesPerSecond * 8d;

    /// <summary>Bytes/s to decimal Mbit/s.</summary>
    public static double BytesPerSecondToMegabitsPerSecond(double bytesPerSecond) =>
        BytesPerSecondToBitsPerSecond(bytesPerSecond) / 1_000_000d;

    public static double FractionToPercent(double fraction) => fraction * 100;

    public static double PercentageOf(double value, double total) =>
        total > 0 ? value * 100 / total : 0;
}
