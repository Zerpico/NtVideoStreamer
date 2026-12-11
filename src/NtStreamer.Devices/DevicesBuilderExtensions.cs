using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Devices.MediaFoundation;
using NtStreamer.Devices.Linux;

namespace NtStreamer.Devices;

public static class DevicesBuilderExtensions
{
    /// <summary>
    /// Media Foundation на Windows, V4L2 и ALSA на Linux.
    /// </summary>
    public static IHostApplicationBuilder UseCaptureDevices(this IHostApplicationBuilder builder)
    {
        if (OperatingSystem.IsWindows())
        {
            // DI освобождает зависимости в обратном порядке: сначала захваты, затем MFShutdown.
            builder.Services.TryAddSingleton<MediaFoundationRuntime>();
            builder.Services.TryAddEnumerable(
                ServiceDescriptor.Singleton<ICaptureDeviceBackend, MediaFoundationDeviceBackend>());
        }

        if (OperatingSystem.IsLinux())
        {
            if (Environment.Is64BitProcess)
                builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ICaptureDeviceBackend, V4l2Backend>());
            builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ICaptureDeviceBackend, AlsaBackend>());
        }

        builder.Services.TryAddSingleton<ICaptureDeviceService, CaptureDeviceService>();
        return builder;
    }
}
