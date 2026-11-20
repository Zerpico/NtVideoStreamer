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

    private static readonly object Gate = new();
    private static IntPtr _handle;
    private static bool _resolved;

    /// <summary> Путь/имя, по которому удалось загрузить библиотеку; null, если не нашли </summary>
    public static string? LoadedPath { get; private set; }

    public static bool TryResolve()
    {
        lock (Gate)
        {
            if (_handle != IntPtr.Zero)
                return true;

            // Одна попытка на процесс. На машине без NVIDIA-драйвера/библиотек повторять поиск бессмысленно
            if (_resolved)
                return false;

            _resolved = true;

            if (TryLoadLocked(out var loadedPath))
            {
                LoadedPath = loadedPath;
                return true;
            }

            return false;
        }
    }

    private static bool TryLoadLocked(out string loadedPath)
    {
        foreach (var name in CandidateNames)
        {
            if (NativeLibrary.TryLoad(name, out _handle))
            {
                loadedPath = name;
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
                    loadedPath = path;
                    return true;
                }
            }
        }

        loadedPath = string.Empty;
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
