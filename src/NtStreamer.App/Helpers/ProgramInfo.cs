using System.Reflection;

namespace NtStreamer.App.Helpers;

internal class ProgramInfo
{
    public static string Name
    {
        get
        {
            Assembly entryAssembly = Assembly.GetEntryAssembly()!;
            return entryAssembly.GetName().Name;
        }
    }

    public static string Version
    {
        get
        {
            Assembly entryAssembly = Assembly.GetEntryAssembly()!;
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
            Assembly entryAssembly = Assembly.GetEntryAssembly()!;
            FileInfo fi = new FileInfo(entryAssembly.Location);
            try
            {
                return fi.CreationTime;
            }
            catch (Exception ex)
            {
                throw ex;
            }
            finally
            {
                fi = null;
            }
        }
    }
}

