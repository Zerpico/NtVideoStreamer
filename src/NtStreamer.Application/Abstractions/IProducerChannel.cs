using NtStreamer.Core.Abstractions;

namespace NtStreamer.Application.Abstractions;

/// <summary>
/// Producer-facing грань канала: нужна механике привязки продьюсера, но НЕ входит в узкий
/// IMediaChannel (view для протокол-адаптеров). Треки одноразовые
/// (<see cref="IPublishingChannel.InitializeTracks"/>), поэтому detach обязан снимать канал из реестра.
/// </summary>
public interface IProducerChannel : IMediaChannel, IPublishingChannel
{
}
