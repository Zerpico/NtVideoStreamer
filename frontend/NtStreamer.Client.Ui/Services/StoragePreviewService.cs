using Avalonia.Media;
using Avalonia.Media.Imaging;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.Client.Ui.Models;
using NtStreamer.SDK;

namespace NtStreamer.Client.Ui.Services;

/// <summary>
/// достаёт и кэширует миниатюры файлов хранилища: одна картинка на выбор, LRU на пару кадров.
/// Владеет <see cref="SelectedFilePreview"/>, который шагам остаётся только привязать к разметке.
/// </summary>
public sealed class StoragePreviewService : IDisposable
{
    /// <summary>Серверная миниатюра ровно 320 px (<c>DemuxerMediaInfoBuilder.ThumbnailWidth</c>).</summary>
    private const int DecodeWidth = 320;

    /// <summary>Столько кадров держим: столько, сколько успели посмотреть подряд.</summary>
    private const int CacheSize = 2;

    private readonly INtStreamerClient _client;
    private readonly IUiDispatcher _ui;
    private readonly Dictionary<Guid, IImage> _images = [];
    private readonly Queue<Guid> _order = new();
    private CancellationTokenSource? _request;
    private int _version;
    private bool _disposed;

    public StoragePreviewService(INtStreamerClient client, IUiDispatcher ui)
    {
        _client = client;
        _ui = ui;
    }

    public SelectedFilePreview Preview { get; } = new();

    /// <summary>Показывает превью файла: из кэша, из ответа загрузки или одним запросом к серверу.</summary>
    public void Show(StorageFileItem? item, CancellationToken ct)
    {
        var version = ++_version;

        // Прошлый запрос некому показывать: без отмены он вернётся и перекроет новый выбор.
        CancelRequest();

        if (item is null)
        {
            Preview.Clear();
            return;
        }

        if (_images.TryGetValue(item.Id, out IImage? cached))
        {
            Preview.Show(cached);
            return;
        }

        // Свежая загрузка уже принесла JPEG в ответе - сервера спрашивать не нужно.
        if (item.File.Thumbnail is { Length: > 0 } seed)
        {
            IImage? decoded = TryDecode(seed);
            if (decoded is not null)
            {
                Cache(item.Id, decoded);
                Preview.Show(decoded);
                return;
            }
        }

        Preview.BeginLoad();

        var request = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _request = request;
        _ = FetchAsync(item.Id, version, request.Token);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ++_version;
        CancelRequest();

        // Снимаем картинку с экрана: иначе Release ниже пропустит именно её,
        // и пиксели Skia останутся жить до конца сессии.
        Preview.Clear();

        // Кадры держат пиксели за пределами кучи: после закрытого мастера их некому показать.
        foreach (IImage image in _images.Values)
        {
            Release(image);
        }

        _images.Clear();
        _order.Clear();
    }

    private async Task FetchAsync(Guid id, int version, CancellationToken ct)
    {
        byte[]? jpeg = null;
        string? failure = null;

        try
        {
            jpeg = await _client.GetStorageThumbnailAsync(id, ct);
        }
        catch (OperationCanceledException)
        {
            return; // выбор сменился или мастер закрылся - показывать некому
        }
        catch (Exception e)
        {
            failure = e.Message;
        }

        try
        {
            await _ui.InvokeAsync(() =>
            {
                if (_disposed || version != _version)
                {
                    return;
                }

                if (jpeg is { Length: > 0 })
                {
                    IImage? image = TryDecode(jpeg);
                    if (image is not null)
                    {
                        Cache(id, image);
                        Preview.Show(image);
                        return;
                    }
                }

                // 404 - штатный ответ эндпоинта: у файла просто нет превью-кадра.
                Preview.MarkUnavailable(failure);
            });
        }
        catch (ObjectDisposedException)
        {
            // Шаг закрылся, пока картинка шла: диспетчер её уже не примет.
        }
    }

    /// <summary>Испорченный кадр - это «нет превью», а не падение шага.</summary>
    private static IImage? TryDecode(byte[] jpeg)
    {
        try
        {
            using MemoryStream stream = new(jpeg, false);
            return Bitmap.DecodeToWidth(stream, DecodeWidth, BitmapInterpolationMode.LowQuality);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Возвращает к предыдущему выбору мгновенно: картинка ещё не успела улететь из кэша.</summary>
    private void Cache(Guid id, IImage image)
    {
        if (_images.TryGetValue(id, out IImage? previous))
        {
            _images[id] = image;
            Release(previous);
            return;
        }

        _images[id] = image;
        _order.Enqueue(id);

        while (_order.Count > CacheSize)
        {
            Guid oldest = _order.Dequeue();
            if (_images.Remove(oldest, out IImage? evicted))
            {
                Release(evicted);
            }
        }
    }

    /// <summary>"Bitmap" держит пиксели за пределами кучи, поэтому кадр отдаётся явно.</summary>
    private void Release(IImage image)
    {
        // На экране - не освобождаем: привязка ещё смотрит в этот объект.
        if (ReferenceEquals(image, Preview.Source))
        {
            return;
        }

        (image as IDisposable)?.Dispose();
    }

    private void CancelRequest()
    {
        CancellationTokenSource? request = _request;
        _request = null;

        if (request is null)
        {
            return;
        }

        request.Cancel();
        request.Dispose();
    }
}
