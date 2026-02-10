using Microsoft.Extensions.Logging;
using NtStreamer.Common;
using NtStreamer.Common.EventLoops;
using System.Net.Sockets;
using NtStreamer.Common.Buffers;
using MediaSource = NtStreamer.Common.MediaSource;
using NtStreamer.Codec.Format;
using NtStreamer.Codec.MediaDemuxer;

namespace NtStreamer.Sources.Generator;

public class TranscodeTask
{
    private readonly Uri _uri;
    private readonly ILogger? _logger;

    private Task? _task;
    private CancellationTokenSource _lifetime = new();
    private Demuxer? _context;
    private readonly UrlParser _urlParser;
    public TranscodeTask(string uri, ILogger? logger = null)
    {
        _uri = new Uri(uri);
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
        return _task = Task.Factory
             .StartNew(cancellation =>
                     ExecuteAsync((CancellationToken)cancellation!),
                 _lifetime.Token, cancellationToken)
             .Unwrap();
    }

    private async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(100, stoppingToken);
        var task = Interlocked.Exchange(ref _task, null);
        if (task == null)
            return;
        
        _context = Demuxer.Open(_urlParser.Path);
        int index = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            var packet = _context.GetNextPacket();
            if (packet == null)
                continue;
            unsafe
            {
                if (packet.Pointer != null && packet.Pointer->size > 0)
                    SplitFrame(new ReadOnlySpan<byte>(packet.Pointer->data, packet.Pointer->size), (c) =>
                    {
                        var f = c.nalType;
                        var d = c.data;

                        Console.WriteLine($"Get {index++:D4} frame, {f} type, {c.data.Length} bytes");
                    });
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

    unsafe void SplitFrame(ReadOnlySpan<byte> data, Action<(int nalType,byte[] data)> onSplitFrame)
    {
        int buffer_lenght = 0;
        int pbgn = 0;
        int pend = data.Length;
        int nalStart = 0;
        int frameType = 0;
        bool seiExist = false;

        while (pbgn < data.Length)
        {
            pbgn = FindNextNal(data, pbgn);
            if (pbgn == data.Length)
            {
                continue;
            }

            nalStart = pbgn;
            while (data[pbgn] == 0)
                ++pbgn; // skip all 0x00
            ++pbgn;     // skip 0x01
            frameType = data[pbgn];
            pend = FindNextNal(data, pbgn);

            fixed (byte* srcPtr = &data[nalStart])
                onSplitFrame.Invoke((frameType,new Span<byte>(srcPtr, pend - nalStart).ToArray()));

            pbgn = pend;
        }
    }

    private static int FindNextNal(ReadOnlySpan<byte> src, int startOffset)
    {
        int p = startOffset;
        int end = src.Length;

        /* Simply lookup "0x000001" pattern */
        while (p <= end - 3)
        {
            if (src[p] == 0x00)
            {
                if (src[p + 1] == 0x00)
                {
                    if (src[p + 2] == 0x01 || src[p + 2] == 0x00 && src[p + 3] == 0x01)
                    {
                        return p;
                    }
                    p += 3;
                }
                else
                {
                    p += 2;
                }
            }
            else
            {
                ++p;
            }
        }

        return end;
    }

    private static unsafe int FillBuffer(ReadOnlySpan<byte> src, int srcOffset, int srcLength, byte* destBuffer, int destBufferOffset)
    {
        fixed (byte* srcPtr = &src[srcOffset])
            Buffer.MemoryCopy(srcPtr, &destBuffer[destBufferOffset], srcLength, srcLength);

        destBufferOffset += srcLength;
        return destBufferOffset;
    }
}