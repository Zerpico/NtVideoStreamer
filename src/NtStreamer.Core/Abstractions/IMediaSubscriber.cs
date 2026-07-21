using System;
using System.Collections.Generic;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions;

public interface IMediaSubscriber : IDisposable
{
    string SubscriberId { get; }
    IReadOnlyCollection<int> SubscribedTrackIndices { get; }
    void Deliver(PooledMediaPacket packet);
    void DeliverSnapshot(PooledMediaPacket[] snapshot);
}
