using System.Globalization;
using System.Text.RegularExpressions;

namespace NtStreamer.Telemetry.Gpu.Windows.Interop;

/// <summary>
/// Утилиты для LUID адаптера. DXGI отдаёт LUID как {HighPart, LowPart},
/// а PDH печатает его в именах инстансов как "luid_0x{High}_0x{Low}_phys_N".
/// </summary>
internal static class LuidUtil
{
    private static readonly Regex MemoryInstanceRegex = new(
        @"^luid_0x([0-9a-fA-F]+)_0x([0-9a-fA-F]+)_phys_(\d+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex EngineInstanceRegex = new(
        @"^pid_(\d+)_luid_0x([0-9a-fA-F]+)_0x([0-9a-fA-F]+)_phys_(\d+)_eng_(\d+)_engtype_(.+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Упаковать LUID в 64-битное значение: высокие 4 байта это HighPart, низкие это LowPart.</summary>
    public static ulong Pack(uint high, uint low) => ((ulong)high << 32) | low;

    /// <summary>Разобрать имя инстанса памяти "luid_0xhigh_0xlow_phys_N".</summary>
    public static bool TryParseMemoryInstance(string instance, out ulong luid)
    {
        luid = 0;
        var match = MemoryInstanceRegex.Match(instance);
        if (!match.Success)
        {
            return false;
        }

        luid = Pack(ParseHex(match.Groups[1].Value), ParseHex(match.Groups[2].Value));
        return true;
    }

    /// <summary>
    /// Разобрать имя инстанса движка
    /// "pid_N_luid_0xhigh_0xlow_phys_N_eng_N_engtype_Xxx".
    /// </summary>
    public static bool TryParseEngineInstance(
        string instance,
        out ulong luid,
        out int engineIndex,
        out string engineType)
    {
        luid = 0;
        engineIndex = 0;
        engineType = string.Empty;

        var match = EngineInstanceRegex.Match(instance);
        if (!match.Success)
        {
            return false;
        }

        luid = Pack(ParseHex(match.Groups[2].Value), ParseHex(match.Groups[3].Value));
        engineIndex = int.Parse(match.Groups[5].Value, CultureInfo.InvariantCulture);
        engineType = match.Groups[6].Value;
        return true;
    }

    private static uint ParseHex(string hex) => uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
