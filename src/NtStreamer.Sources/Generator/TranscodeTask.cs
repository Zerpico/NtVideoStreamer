using Microsoft.Extensions.Logging;
using NtStreamer.Common;
using NtStreamer.Sources.MediaFile;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using MediaSource = NtStreamer.Common.MediaSource;

namespace NtStreamer.Sources.Generator;

internal class TranscodeTask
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

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var originSource = MediaSource.Get(_uri.ToString(), "vhost");
        if (originSource == null)
        {
            throw new ArgumentNullException("origin source is not exists: " + _uri);
        }

        //var source = await originSource.GetOrCreateAsync("frame", "transcode", create: () =>
        //{

        //});

        _task = Task.Factory
            .StartNew(cancellation =>
                    ExecuteAsync((CancellationToken)cancellation!),
                _lifetime.Token,
                TaskCreationOptions.LongRunning)
            .Unwrap();

        return;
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

        _logger.LogWarning("RtspServer has stopped");

        await _lifetime.CancelAsync();
       // _server?.Dispose();
        await task;
        _lifetime.Dispose();
    }
}