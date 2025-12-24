using System.Reflection;

namespace NtStreamer.App.Helpers;

internal class ProgramInfo
{
    public static string Name
    {
        get
        {
            var entryAssembly = Assembly.GetEntryAssembly() ?? throw new InvalidOperationException("Невозможно получить сборку приложения."); ;
            return entryAssembly.GetName()?.Name ?? string.Empty;
        }
    }

    public static string Version
    {
        get
        {
            var entryAssembly = Assembly.GetEntryAssembly() ?? throw new InvalidOperationException("Невозможно получить сборку приложения."); ;
            var informationalVersion = entryAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            return informationalVersion != null
                ? informationalVersion.InformationalVersion
                : System.Diagnostics.FileVersionInfo.GetVersionInfo(entryAssembly.Location).ProductVersion!;
        }
    }

    public static DateTime BuildTimestamp
    {
        get
        {
            try
            {
                Assembly entryAssembly = Assembly.GetEntryAssembly()!;
                FileInfo fi = new FileInfo(entryAssembly.Location);
                return fi.CreationTime;
            }
            catch (Exception)
            {
                return DateTime.Now;
            }
        }
    }
}

