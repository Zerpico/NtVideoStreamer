using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Application.Realtime;

internal sealed class ChannelChangeBus : IChannelChangeBus
{
    private const int Capacity = 1024;
    private const int MaxBatch = 256;

    private readonly Channel<ChannelChange> _queue = Channel.CreateBounded<ChannelChange>(
        new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

    private readonly TimeSpan _window;
    private readonly ILogger<ChannelChangeBus> _logger;

    public ChannelChangeBus(IOptions<RealtimeConfig> config, ILogger<ChannelChangeBus> logger)
    {
        _window = TimeSpan.FromMilliseconds(Math.Max(0, config.Value.ChannelChangeDebounceMs));
        _logger = logger;
    }

    public void Publish(ChannelChange change)
    {
        // Изменение не должно блокировать операцию над каналом: при переполнении теряем старое.
        if (!_queue.Writer.TryWrite(change))
            _logger.LogWarning("Channel change queue is closed, dropping '{Path}'", change.Path);
    }

    public async IAsyncEnumerable<ChannelChange> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (await _queue.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (_window > TimeSpan.Zero)
                await Task.Delay(_window, cancellationToken).ConfigureAwait(false);

            var batch = new List<ChannelChange>(MaxBatch);
            while (batch.Count < MaxBatch && _queue.Reader.TryRead(out ChannelChange change))
                batch.Add(change);

            if (batch.Count == 0)
                continue;

            foreach (ChannelChange change in Coalesce(batch))
                yield return change;
        }
    }

    /// <summary>
    /// Склеивает серию операций над каналом в одно изменение с последним состоянием.
    /// Добавление и удаление внутри окна взаимно гасятся, переименование забирает старый путь.
    /// </summary>
    private static IReadOnlyList<ChannelChange> Coalesce(List<ChannelChange> batch)
    {
        var result = new List<ChannelChange?>(batch.Count);
        var positions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (ChannelChange change in batch)
        {
            if (change.PreviousPath is { } previous && positions.TryGetValue(previous, out int previousIndex))
            {
                result[previousIndex] = null;
                positions.Remove(previous);
            }

            if (!positions.TryGetValue(change.Path, out int index))
            {
                positions[change.Path] = result.Count;
                result.Add(change);
                continue;
            }

            if (result[index] is not { } existing)
            {
                result[index] = change;
                continue;
            }

            ChannelChange? merged = Merge(existing, change);
            if (merged is null)
            {
                result[index] = null;
                positions.Remove(change.Path);
            }
            else
            {
                result[index] = merged.Value;
            }
        }

        return result.OfType<ChannelChange>().ToList();
    }

    private static ChannelChange? Merge(ChannelChange existing, ChannelChange next)
    {
        // Канал появился и исчез в пределах окна: клиент не должен увидеть его вовсе.
        if (existing.Kind == ChannelChangeKind.Added && next.Kind == ChannelChangeKind.Removed)
            return null;

        // Добавление с последующей догрузкой треков остаётся добавлением с финальным снимком.
        if (existing.Kind == ChannelChangeKind.Added && next.Kind == ChannelChangeKind.Updated)
            return existing with { PreviousPath = next.PreviousPath ?? existing.PreviousPath };

        // Серия обновлений схлопывается в последнее; старый путь переименования не теряется.
        return next with { PreviousPath = next.PreviousPath ?? existing.PreviousPath };
    }
}
