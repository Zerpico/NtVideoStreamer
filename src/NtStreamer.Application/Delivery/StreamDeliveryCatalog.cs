using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Delivery;

/// <inheritdoc />
public sealed class StreamDeliveryCatalog : IStreamDeliveryCatalog
{
    private readonly IReadOnlyList<IStreamDeliveryProvider> _providers;

    /// <summary>
    /// Все провайдеры доставки одной коллекцией. MSE-муксеры — их подмножество
    /// (<see cref="IMseMuxerFactory"/> наследует <see cref="IStreamDeliveryProvider"/>),
    /// поэтому отдельная регистрация/зависимость для них не нужна.
    /// </summary>
    public StreamDeliveryCatalog(IEnumerable<IStreamDeliveryProvider> providers)
        => _providers = providers.ToArray();

    public IReadOnlyList<DeliveryOption> GetOptionsFor(IMediaChannel channel)
    {
        var options = new List<DeliveryOption>(_providers.Count);

        foreach (var provider in _providers)
        {
            // Кодеки, которые этот способ реально доставит для данного канала.
            var codecs = channel.Tracks
                .Where(t => t.MediaType is MediaType.Video or MediaType.Audio)
                .Where(provider.CanDeliver)
                .Select(t => t.CodecType.ToString())
                .Distinct()
                .ToArray();

            if (codecs.Length == 0)
                continue; // способ не покрывает ни один трек канала — не предлагаем его

            options.Add(new DeliveryOption(
                provider.Id, provider.Transport, provider.Container,
                provider.BuildPath(channel.Path), codecs));
        }

        return options;
    }

    public IMseMuxerFactory? ResolveMuxer(string container) =>
        _providers.OfType<IMseMuxerFactory>()
                  .FirstOrDefault(m => string.Equals(m.Container, container, StringComparison.OrdinalIgnoreCase));

    public DeliveryClassification Classify(IMediaChannel channel, string container)
    {
        var factory = ResolveMuxer(container);
        if (factory is null)
            return new DeliveryClassification(null, false, Array.Empty<string>());

        bool hasDeliverable = false;
        var unsupported = new List<string>();

        foreach (var track in channel.Tracks)
        {
            if (track.MediaType is not (MediaType.Video or MediaType.Audio))
                continue;

            if (factory.CanDeliver(track))
            {
                hasDeliverable = true;
            }
            else
            {
                var name = track.CodecType.ToString();
                if (!unsupported.Contains(name))
                    unsupported.Add(name);
            }
        }

        return new DeliveryClassification(factory, hasDeliverable, unsupported);
    }
}
