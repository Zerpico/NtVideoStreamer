using Microsoft.Extensions.Logging.Abstractions;
using NtStreamer.Application.Abstractions;
using NtStreamer.Application.Configuration;
using NtStreamer.Application.Realtime;
using NtStreamer.Application.Services;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Configuration;

namespace Core.Tests;

public class ChannelServiceSaveTests
{
    [Fact]
    public async Task FailedSaveDuringRename_LeavesRunningSourceAndConfigUntouched()
    {
        var source = new GeneratorSourceConfig { Path = "old", Enabled = true };
        var provider = new FailingProvider(new ServerConfig { Sources = [source] });
        var observer = new Observer();
        var service = new ChannelService(observer, null!, provider, observer, NullLogger<ChannelService>.Instance);

        await Assert.ThrowsAsync<IOException>(() => service.UpdateSourceAsync("old",
            new GeneratorSourceConfig { Path = "new", Enabled = true }, TestContext.Current.CancellationToken));

        Assert.Same(source, Assert.Single(provider.Current.Sources));
        Assert.Equal("new", Assert.Single(provider.Attempted!.Sources).Path);
        Assert.Empty(observer.Calls);
    }

    private sealed class FailingProvider(ServerConfig config) : IAppConfigurationProvider<ServerConfig>
    {
        public ServerConfig Current => config;
        public ServerConfig? Attempted { get; private set; }
        public Task SaveAsync(ServerConfig candidate, CancellationToken ct)
        {
            Attempted = candidate;
            throw new IOException("Save failed");
        }
    }

    private sealed class Observer : ISourceManager, IChannelChangeBus
    {
        public List<string> Calls { get; } = [];
        public Task<IMediaProducer?> AttachAsync(SourceConfig config, CancellationToken ct)
        {
            Calls.Add("attach");
            return Task.FromResult<IMediaProducer?>(null);
        }
        public Task<bool> DetachAsync(string path, CancellationToken ct)
        {
            Calls.Add("detach");
            return Task.FromResult(true);
        }
        public void Publish(ChannelChange change) => Calls.Add("publish");
        public IAsyncEnumerable<ChannelChange> ReadAllAsync(CancellationToken ct) => throw new NotSupportedException();
    }
}
