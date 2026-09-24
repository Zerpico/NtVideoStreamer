using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NtStreamer.Telemetry.Gpu.Windows.Interop;

/// <summary>
/// Минимальный P/Invoke к pdh.dll. Используем английские имена счётчиков
/// (PdhAddEnglishCounterW), чтобы работать на локализованной Windows.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class PdhInterop
{
    internal const uint ERROR_SUCCESS = 0x00000000;
    internal const uint PDH_MORE_DATA = 0x800007D2;

    internal const uint PDH_FMT_DOUBLE = 0x00000200;

    internal const uint PDH_CSTATUS_VALID_DATA = 0x00000000;
    internal const uint PDH_CSTATUS_NEW_DATA = 0x00000001;

    /// <summary>PDH_FMT_COUNTERVALUE: статус + union (нам нужен double).</summary>
    [StructLayout(LayoutKind.Explicit)]
    internal struct PdhFmtCounterValue
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    /// <summary>PDH_FMT_COUNTERVALUE_ITEM_W: имя инстанса + значение.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PdhFmtCounterValueItem
    {
        public IntPtr Name;
        public PdhFmtCounterValue Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
    internal static extern uint PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
    internal static extern uint PdhAddEnglishCounter(IntPtr query, string counterPath, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    internal static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
    internal static extern uint PdhGetFormattedCounterArray(
        IntPtr counter,
        uint format,
        ref uint bufferSize,
        ref uint itemCount,
        IntPtr buffer);

    [DllImport("pdh.dll")]
    internal static extern uint PdhCloseQuery(IntPtr query);
}
