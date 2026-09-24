using System.Runtime.InteropServices;

namespace NtStreamer.Telemetry.Gpu.Nvml;

/// <summary>
/// Аккуратная загрузка NVML без жёсткой зависимости. Пробуем набор имён и типовых
/// каталогов; если библиотека не найдена, бэкенд просто отключён, без исключений.
/// </summary>
internal static class NvmlLibrary
{
    private static readonly string[] CandidateNames =
    {
        "nvml.dll",            // Windows (ставится с драйвером)
        "libnvidia-ml.so.1",   // Linux
        "libnvidia-ml.so",
    };

    private static readonly string[] CandidateDirectories =
    {
        "/usr/lib/x86_64-linux-gnu",
        "/usr/lib/aarch64-linux-gnu",
        "/usr/lib64",
        "/usr/lib",
        "/usr/local/lib",
        "/usr/lib/wsl/lib",    // WSL
    };

    private static IntPtr _handle;
    private static bool _resolved;

    /// <summary> Путь/имя, по которому удалось загрузить библиотеку; null, если не нашли< /summary>
    public static string? LoadedPath { get; private set; }

    public static bool TryResolve()
    {
        if (_resolved)
        {
            return _handle != IntPtr.Zero;
        }

        _resolved = true;

        foreach (var name in CandidateNames)
        {
            if (NativeLibrary.TryLoad(name, out _handle))
            {
                LoadedPath = name;
                return true;
            }
        }

        foreach (var directory in CandidateDirectories)
        {
            foreach (var name in CandidateNames)
            {
                var path = Path.Combine(directory, name);
                if (File.Exists(path) && NativeLibrary.TryLoad(path, out _handle))
                {
                    LoadedPath = path;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Получить делегат на экспорт или null, если функции/библиотеки нет.</summary>
    public static T? GetExport<T>(string name) where T : Delegate
    {
        if (!TryResolve() || !NativeLibrary.TryGetExport(_handle, name, out var address))
        {
            return null;
        }

        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }
}
