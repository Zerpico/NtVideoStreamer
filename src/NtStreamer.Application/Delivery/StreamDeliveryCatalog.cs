using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Codecs;
using NtStreamer.Core.Abstractions.Delivery;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Delivery;

/// <inheritdoc />
internal sealed class StreamDeliveryCatalog : IStreamDeliveryCatalog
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
            // Треки, которые этот способ реально доставит для данного канала.
            var deliverable = channel.Tracks
                .Where(t => t.MediaType is MediaType.Video or MediaType.Audio)
                .Where(provider.CanDeliver)
                .ToList();

            if (deliverable.Count == 0)
                continue; // способ не покрывает ни один трек канала — не предлагаем его

            var tracks = deliverable
                .Select(t => new DeliveryTrack(t.Index, t.MediaType, t.CodecType))
                .ToArray();

            options.Add(new DeliveryOption(
                provider.Id, provider.Transport, provider.Container,
                provider.BuildPath(channel.Path), tracks));
        }

        return options;
    }

    public IMseMuxerFactory? ResolveMuxer(StreamContainer container) =>
        _providers.OfType<IMseMuxerFactory>()
                  .FirstOrDefault(m => m.Container == container);

    public DeliveryClassification Classify(
        IMediaChannel channel, StreamContainer container, TrackSelection? selection = null)
    {
        var factory = ResolveMuxer(container);
        if (factory is null)
            return new DeliveryClassification(null, false, Array.Empty<CodecType>(), Array.Empty<int>());

        var deliverable = new List<int>();
        var unsupported = new List<CodecType>();

        foreach (var track in channel.Tracks)
        {
            if (track.MediaType is not (MediaType.Video or MediaType.Audio))
                continue;

            // Явно выбранный набор сужает кандидатов; без выбора — все медиа-треки.
            if (selection is not null && !selection.Contains(track.Index))
                continue;

            if (factory.CanDeliver(track))
            {
                deliverable.Add(track.Index);
            }
            else if (!unsupported.Contains(track.CodecType))
            {
                unsupported.Add(track.CodecType);
            }
        }

        deliverable.Sort();
        return new DeliveryClassification(factory, deliverable.Count > 0, unsupported, deliverable);
    }
}
