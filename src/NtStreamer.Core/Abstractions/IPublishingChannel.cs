using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

public interface IPublishingChannel
{
    void Publish(PooledMediaPacket packet);
}
