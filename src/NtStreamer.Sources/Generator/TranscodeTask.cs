using Microsoft.Extensions.Logging;
using NtStreamer.Common;
using NtStreamer.Common.EventLoops;
using MediaSource = NtStreamer.Common.MediaSource;

namespace NtStreamer.Sources.Generator;

public class TranscodeTask
{
    private readonly Uri _uri;
    private readonly string _videoCodec;
    private readonly string? _audioCodec;
    private readonly ILogger? _logger;

    private Task? _task;
    private CancellationTokenSource _lifetime = new();
    public TranscodeTask(string uri, string videoCodec, string? audioCodec = null, ILogger? logger = null)
    {
        _uri = new Uri(uri);
        _videoCodec = videoCodec;
        _audioCodec = audioCodec;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var urlParser = new UrlParser(_uri)
        {
            Protocol = Define.PROTOCOL_FRAME,
            Type = "transcode",
            Vhost = Define.DEFAULT_VHOST,
        };

        var source = MediaSource.GetOrCreate(urlParser.Path, urlParser.Vhost, urlParser.Protocol, urlParser.Type, () =>
        {            
            return new FrameMediaSource(urlParser, EventLoopPool.Instance.GetNext());
        });

        if (source == null)
        {
            throw new ArgumentNullException("origin source is not exists: " + _uri);
        }

        _task = Task.Factory
            .StartNew(cancellation =>
                    ExecuteAsync((CancellationToken)cancellation!),
                _lifetime.Token,
                TaskCreationOptions.LongRunning)
            .Unwrap();

        return Task.CompletedTask;
    }

    private async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(300, stoppingToken);
        var task = Interlocked.Exchange(ref _task, null);
        if (task == null)
            return;
       // _server.Start();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var task = Interlocked.Exchange(ref _task, null);
        if (task == null)
            return;

        _logger?.LogWarning("RtspServer has stopped");

        await _lifetime.CancelAsync();
       // _server?.Dispose();
        await task;
        _lifetime.Dispose();
    }
}