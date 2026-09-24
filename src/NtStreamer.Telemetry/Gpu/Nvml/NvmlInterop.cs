using System.Runtime.InteropServices;

namespace NtStreamer.Telemetry.Gpu.Nvml;

/// <summary>Подмножество кодов возврата NVML, которое нас реально интересует.</summary>
internal enum NvmlReturn
{
    Success = 0,
    ErrorUninitialized = 1,
    ErrorInvalidArgument = 2,
    ErrorNotSupported = 3,
    ErrorNoPermission = 4,
    ErrorNotFound = 6,
    ErrorInsufficientSize = 7,
    ErrorDriverNotLoaded = 9,
    ErrorLibraryNotFound = 12,
    ErrorFunctionNotFound = 13,
}

[StructLayout(LayoutKind.Sequential)]
internal struct NvmlMemory
{
    public ulong Total;
    public ulong Free;
    public ulong Used;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NvmlUtilization
{
    public uint Gpu;
    public uint Memory;
}

/// <summary>
/// Делегаты функций NVML. Вызывающее соглашение <see cref="CallingConvention.Winapi"/>
/// соответствует __stdcall на Windows и cdecl на Unix, как и у самого NVML.
/// Строки передаём как IntPtr (буфер), чтобы не зависеть от маршалинга.
/// </summary>
internal static class NvmlInterop
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlInit();

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlShutdown();

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlDeviceGetCount(out uint count);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlDeviceGetHandleByIndex(uint index, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlDeviceGetHandleByPciBusId(
        [MarshalAs(UnmanagedType.LPStr)] string pciBusId, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlDeviceGetString(IntPtr device, IntPtr buffer, uint length);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlSystemGetString(IntPtr buffer, uint length);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlDeviceGetEncoderUtilization(
        IntPtr device, out uint utilization, out uint samplingPeriodUs);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate NvmlReturn NvmlDeviceGetDecoderUtilization(
        IntPtr device, out uint utilization, out uint samplingPeriodUs);
}
