namespace NtStreamer.Core.Abstractions;

public interface IProducerRegistry
{
    Task<IMediaChannel> AttachProducerAsync(IMediaProducer producer, CancellationToken ct);
    Task DetachProducerAsync(IMediaProducer producer, CancellationToken ct);
}
