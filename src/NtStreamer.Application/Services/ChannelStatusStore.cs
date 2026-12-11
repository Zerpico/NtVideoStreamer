using System.Collections.Concurrent;
using NtStreamer.Application.Realtime;
using NtStreamer.Core.Models;

namespace NtStreamer.Application.Services;

internal sealed class ChannelStatusStore(IChannelChangeBus changes)
{
    // Каждому запуску свой объект: позднее сообщение старого продьюсера не меняет новый статус.
    internal sealed class Run(Action changed)
    {
        private volatile ChannelStatus _status = ChannelStatus.Starting;
        public ChannelStatus Status => _status;
        public void Report(ChannelStatus status)
        {
            if (Interlocked.Exchange(ref _status, status) != status) changed();
        }
    }

    private readonly ConcurrentDictionary<string, Run> _runs = new(StringComparer.OrdinalIgnoreCase);
    public Run Begin(string path)
    {
        var run = new Run(() => changes.Publish(new ChannelChange(path, ChannelChangeKind.Updated)));
        _runs[path] = run;
        changes.Publish(new ChannelChange(path, ChannelChangeKind.Updated));
        return run;
    }
    public Run? Find(string path) => _runs.GetValueOrDefault(path);
    public void Forget(string path) => _runs.TryRemove(path, out _);
}
