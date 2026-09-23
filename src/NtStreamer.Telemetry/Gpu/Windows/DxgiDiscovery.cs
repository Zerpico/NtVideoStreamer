using System.Runtime.Versioning;
using NtStreamer.Telemetry.Gpu.Windows.Interop;
using Vortice.DXGI;

namespace NtStreamer.Telemetry.Gpu.Windows;

/// <summary>Описание одного DXGI-адаптера + живая ссылка для запроса памяти.</summary>
internal sealed record DxgiAdapter(
    int Index,
    ulong Luid,
    string Name,
    uint VendorId,
    uint DeviceId,
    ulong DedicatedVideoMemory,
    ulong DedicatedSystemMemory,
    ulong SharedSystemMemory,
    bool IsSoftware,
    IDXGIAdapter3 Handle);

/// <summary>Информация о памяти сегмента (Local/NonLocal) для текущего процесса.</summary>
internal readonly record struct VideoMemoryInfo(
    ulong Budget,
    ulong CurrentUsage,
    ulong AvailableForReservation,
    ulong CurrentReservation);

/// <summary>
/// Перечисление адаптеров через DXGI. Даёт корректный 64-битный объём VRAM
/// (в отличие от WMI) и бюджет видеопамяти через QueryVideoMemoryInfo.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class DxgiDiscovery : IDisposable
{
    private IDXGIFactory1? _factory;
    private readonly List<DxgiAdapter> _adapters = new();

    public IReadOnlyList<DxgiAdapter> Adapters => _adapters;

    /// <summary>
    /// Перечислить адаптеры. Повторный вызов переоткрывает фабрику: прежние хэндлы
    /// освобождаются (они могли протухнуть при обновлении драйвера или hot-plug).
    /// </summary>
    public void Discover()
    {
        Dispose();

        _factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();

        for (uint index = 0; ; index++)
        {
            var result = _factory.EnumAdapters1(index, out var adapter);
            if (result.Failure || adapter is null)
            {
                break;
            }

            var desc = adapter.Description1;
            var luid = LuidUtil.Pack((uint)desc.Luid.HighPart, desc.Luid.LowPart);
            var isSoftware = (desc.Flags & AdapterFlags.Software) != 0;

            IDXGIAdapter3 handle;
            try
            {
                handle = adapter.QueryInterface<IDXGIAdapter3>();
            }
            catch
            {
                // Старые драйверы/OC без бюджета памяти, но карту показать можем.
                adapter.Dispose();
                continue;
            }

            adapter.Dispose();

            _adapters.Add(new DxgiAdapter(
                (int)index,
                luid,
                desc.Description,
                desc.VendorId,
                desc.DeviceId,
                (ulong)desc.DedicatedVideoMemory.Value,
                (ulong)desc.DedicatedSystemMemory.Value,
                (ulong)desc.SharedSystemMemory.Value,
                isSoftware,
                handle));
        }
    }

    public bool TryQueryMemory(ulong luid, out VideoMemoryInfo local, out VideoMemoryInfo nonLocal)
    {
        local = default;
        nonLocal = default;

        var adapter = _adapters.FirstOrDefault(a => a.Luid == luid);
        if (adapter is null)
        {
            return false;
        }

        var localInfo = adapter.Handle.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local);
        local = new VideoMemoryInfo(
            localInfo.Budget, localInfo.CurrentUsage, localInfo.AvailableForReservation, localInfo.CurrentReservation);

        var nonLocalInfo = adapter.Handle.QueryVideoMemoryInfo(0, MemorySegmentGroup.NonLocal);
        nonLocal = new VideoMemoryInfo(
            nonLocalInfo.Budget, nonLocalInfo.CurrentUsage, nonLocalInfo.AvailableForReservation, nonLocalInfo.CurrentReservation);

        return true;
    }

    public void Dispose()
    {
        foreach (var adapter in _adapters)
        {
            adapter.Handle.Dispose();
        }

        _adapters.Clear();
        _factory?.Dispose();
        _factory = null;
    }
}
