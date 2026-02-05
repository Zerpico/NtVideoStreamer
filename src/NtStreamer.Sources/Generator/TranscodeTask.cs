using Microsoft.Extensions.Logging;
using NtStreamer.Common;
using NtStreamer.Common.EventLoops;
using System.Net.Sockets;
using NtStreamer.Common.Buffers;
using MediaSource = NtStreamer.Common.MediaSource;
using NtStreamer.Codec.Format;

namespace NtStreamer.Sources.Generator;

public class TranscodeTask
{
    private readonly Uri _uri;
    //private readonly string _videoCodec;
    //private readonly string? _audioCodec;
    private readonly ILogger? _logger;

    private Task? _task;
    private CancellationTokenSource _lifetime = new();
    private FormatContext? _context;
    private readonly UrlParser _urlParser;
    public TranscodeTask(string uri, /*string videoCodec, string? audioCodec = null,*/ ILogger? logger = null)
    {
        _uri = new Uri(uri);
        /* _videoCodec = videoCodec;
         _audioCodec = audioCodec;*/
        _logger = logger;

        _urlParser = new UrlParser(_uri)
        {
            Protocol = Define.PROTOCOL_FRAME,
            Type = "transcode",
            Vhost = Define.DEFAULT_VHOST,
        };
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        /*
        var source = MediaSource.GetOrCreate(urlParser.Path, urlParser.Vhost, urlParser.Protocol, urlParser.Type, () =>
        {
            return new FrameMediaSource(urlParser, EventLoopPool.Instance.GetNext());
        });

        if (source == null)
        {
            throw new ArgumentNullException("origin source is not exists: " + _uri);
        }

        source.SetOrigin();
        //source.SetAction(true);

        var frameSrc = (FrameMediaSource)source;
        var tracks = frameSrc.GetTrackInfo();
        */

        return _task = Task.Factory
             .StartNew(cancellation =>
                     ExecuteAsync((CancellationToken)cancellation!),
                 _lifetime.Token, cancellationToken)
             .Unwrap();

       // return _task;
    }

    private async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(100, stoppingToken);
        var task = Interlocked.Exchange(ref _task, null);
        if (task == null)
            return;
        _context = FormatContext.Open(_urlParser.Path);
        while (_context.TryReadNextPacket(out var packet))
        {
            unsafe
            {
            }
        }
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