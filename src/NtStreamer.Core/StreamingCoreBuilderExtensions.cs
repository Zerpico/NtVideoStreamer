using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace NtStreamer.Core;

/// <summary>
/// Регистрация <see cref="StreamingCore"/> в DI.
/// </summary>
public static class StreamingCoreBuilderExtensions
{
    /// <summary>
    /// Регистрирует <see cref="StreamingCore"/> как singleton и как IHostedService,
    /// чтобы он стартовал/останавливался вместе с приложением.
    ///
    /// Внутренние компоненты (<see cref="Media.MediaChannel"/>, подписчики, продьюсеры)
    /// не требуют DI — они создаются ядром сами.
    /// </summary>
    public static IHostApplicationBuilder UseStreamingCore(this IHostApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton<StreamingCore>();
        // IHostedService должен указывать на тот же singleton — иначе будет два инстанса.
        builder.Services.AddHostedService(sp => sp.GetRequiredService<StreamingCore>());
        return builder;
    }
}
