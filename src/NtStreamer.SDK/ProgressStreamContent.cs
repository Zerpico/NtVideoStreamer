using System.Buffers;
using System.Net;
using System.Net.Http.Headers;

namespace NtStreamer.SDK;

/// <summary>
/// <see cref="HttpContent"/> that streams a source stream to the request body and reports how much of
/// it has been sent (0..1). Used for uploads so large files do not have to be buffered in memory.
/// The source stream is owned by the caller and is not disposed here.
/// </summary>
internal sealed class ProgressStreamContent : HttpContent
{
    private const int BufferSize = 81920;
    private const double MinProgressDelta = 0.01;

    private readonly Stream _source;
    private readonly long _length;
    private readonly IProgress<double>? _progress;

    public ProgressStreamContent(Stream source, long length, IProgress<double>? progress)
    {
        _source = source;
        _length = length;
        _progress = progress;

        Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        if (length >= 0)
            Headers.ContentLength = length;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, CancellationToken.None);

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct) =>
        SerializeToStreamAsync(stream, ct);

    private async Task SerializeToStreamAsync(Stream stream, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        long total = 0;
        var lastReported = -1d;

        try
        {
            int read;
            while ((read = await _source.ReadAsync(buffer.AsMemory(0, BufferSize), ct).ConfigureAwait(false)) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);

                total += read;
                if (_length > 0)
                {
                    var fraction = Math.Clamp((double)total / _length, 0d, 1d);
                    // Не дёргаем UI на каждый 80-КБ блок: для файла в сотни мегабайт это тысячи
                    // обновлений прогресса, которые копятся в очереди рендера.
                    if (lastReported < 0 || fraction - lastReported >= MinProgressDelta || fraction >= 1d)
                    {
                        lastReported = fraction;
                        _progress?.Report(fraction);
                    }
                }
            }

            if (_length == 0)
                _progress?.Report(1d);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _length;
        return _length >= 0;
    }
}
