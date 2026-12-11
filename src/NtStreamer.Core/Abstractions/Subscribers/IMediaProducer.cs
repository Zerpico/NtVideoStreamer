namespace NtStreamer.Core.Abstractions;

public interface IMediaProducer : IAsyncDisposable
{
    string Path { get; }

    /// <summary>
    /// Запуск публикации. Треки продьюсер объявляет сам (<see cref="IPublishingChannel.InitializeTracks"/>):
    /// сразу или позже, когда источник подключился.
    /// </summary>
    Task StartAsync(IPublishingChannel channel, CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}
