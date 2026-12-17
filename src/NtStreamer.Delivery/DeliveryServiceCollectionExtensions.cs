using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Configuration;
using NtStreamer.Delivery.Common.Buffers;
using NtStreamer.Delivery.Dash;
using NtStreamer.Delivery.Hls;
using NtStreamer.Delivery.Mse;

namespace NtStreamer.Delivery;

public static class DeliveryServiceCollectionExtensions
{
    public static IHostApplicationBuilder AddDelivery(this IHostApplicationBuilder builder)
    {
        builder.Services.TryAddSingleton(sp =>
        {
            var configured = sp.GetRequiredService<IOptions<MuxerConfig>>().Value.MaxTotalSegmentBytes;
            var limit = configured > 0 ? configured : new MuxerConfig().MaxTotalSegmentBytes;
            return new SegmentMemoryBudget(limit);
        });
        builder.Services.TryAddSingleton<MseMuxerRegistry>();

        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IStreamDeliveryProvider, DashDeliveryProvider>());
        builder.Services.TryAddSingleton<DashStreamRegistry>();
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, DashCleanupService>());

        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IStreamDeliveryProvider, HlsDeliveryProvider>());
        builder.Services.TryAddSingleton<HlsStreamRegistry>();
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, HlsCleanupService>());
        return builder;
    }
}
