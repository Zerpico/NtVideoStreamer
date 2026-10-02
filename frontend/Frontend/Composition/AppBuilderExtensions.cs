using System;
using Avalonia;
using Microsoft.Extensions.DependencyInjection;

namespace Frontend.Composition;

public static class AppBuilderExtensions
{
    /// <summary>
    /// Registers the services of a platform head project (navigation platform, server store, ...)
    /// in the app container, next to the shared services from <see cref="AppServices.AddFrontend"/>.
    /// </summary>
    public static AppBuilder UsePlatformServices(this AppBuilder builder, Action<IServiceCollection> configure) =>
        // Runs after the App instance is created and before OnFrameworkInitializationCompleted builds the container.
        builder.AfterSetup(b => ((App)b.Instance!).ConfigurePlatformServices = configure);
}
