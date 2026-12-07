using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Devices.MediaFoundation;

namespace NtStreamer.Devices;

public static class DevicesBuilderExtensions
{
    /// <summary>
    /// Устройства захвата текущей платформы: на Windows - Media Foundation. На остальных ОС
    /// бэкендов пока нет, сервис отдаёт пустой список.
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

        builder.Services.TryAddSingleton<ICaptureDeviceService, CaptureDeviceService>();
        return builder;
    }
}
