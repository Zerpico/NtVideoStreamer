using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Errors;
using NtStreamer.Client.Shared.Formatting;
using NtStreamer.SDK.Problems;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Shared.ViewModels;

/// <summary>Состояние списка файлов и выбранного элемента медиатеки.</summary>
public sealed partial class LibraryViewModel(ServerCatalog catalog) : ServerViewModelBase(catalog)
{
    private const int PageSize = 30;
    private CancellationToken _activeToken;
    private CancellationTokenSource? _filesRequest;
    private CancellationTokenSource? _uploadCancellation;
    private CancellationTokenSource? _thumbnailRequest;
    private int _filesRequestId;
    private int _thumbnailRequestId;
    private int _nextOffset;
    private string? _legacySearch;
    private IReadOnlyList<UploadFileResponse>? _legacyResults;

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<UploadFileResponse> Files { get; private set; } = [];
    [ObservableProperty] public partial int TotalCount { get; private set; }
    [ObservableProperty] public partial bool HasMore { get; private set; }
    [ObservableProperty] public partial bool IsLoadingFiles { get; private set; }
    [ObservableProperty] public partial UiError? FilesError { get; private set; }
    [ObservableProperty] public partial UploadFileResponse? SelectedFile { get; private set; }
    [ObservableProperty] public partial byte[]? SelectedThumbnail { get; private set; }
    [ObservableProperty] public partial bool IsLoadingThumbnail { get; private set; }
    [ObservableProperty] public partial bool IsUploading { get; private set; }
    [ObservableProperty] public partial double UploadProgress { get; private set; }
    [ObservableProperty] public partial bool IsDeleting { get; private set; }
    [ObservableProperty] public partial UiError? DeleteError { get; private set; }

    protected override Task OnActivatedAsync(ServerSession server, CancellationToken ct)
    {
        _activeToken = ct;
        Search = "";
        Files = [];
        TotalCount = 0;
        HasMore = false;
        FilesError = null;
        DeleteError = null;
        SelectedFile = null;
        SelectedThumbnail = null;
        _legacySearch = null;
        _legacyResults = null;
        _nextOffset = 0;
        Load(token => FetchPageAsync(server, "", 0, token), page => ApplyPage(page, append: false));
        return Task.CompletedTask;
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        _filesRequest?.Cancel();
        _filesRequest?.Dispose();
        _filesRequest = null;
        _uploadCancellation?.Cancel();
        _thumbnailRequest?.Cancel();
        _thumbnailRequest = null;
        _filesRequestId++;
        _thumbnailRequestId++;
        _activeToken = default;
        IsUploading = false;
        IsLoadingFiles = false;
        IsLoadingThumbnail = false;
        return default;
    }

    public async Task SearchFilesAsync(string? search, bool debounce = true)
    {
        if (Server is not { } server || !_activeToken.CanBeCanceled)
            return;

        var value = (search ?? "").Trim();
        _filesRequest?.Cancel();
        _filesRequest?.Dispose();
        _filesRequest = CancellationTokenSource.CreateLinkedTokenSource(_activeToken);
        var request = _filesRequest;
        var token = request.Token;
        var requestId = ++_filesRequestId;

        Search = value;
        Files = [];
        TotalCount = 0;
        HasMore = false;
        _nextOffset = 0;
        _legacySearch = null;
        _legacyResults = null;
        FilesError = null;
        IsLoadingFiles = true;

        if (SelectedFile is { } selected && !string.IsNullOrWhiteSpace(value) &&
            !selected.Filename.Contains(value, StringComparison.OrdinalIgnoreCase))
            SelectFile(null);

        try
        {
            if (debounce)
                await Task.Delay(400, token);
            var page = await FetchPageAsync(server, value, 0, token);
            if (requestId == _filesRequestId && !token.IsCancellationRequested)
                ApplyPage(page, append: false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (requestId == _filesRequestId)
                FilesError = UiError.FromException(exception);
        }
        finally
        {
            if (requestId == _filesRequestId)
                IsLoadingFiles = false;
        }
    }

    public async Task LoadMoreAsync()
    {
        if (Server is not { } server || !_activeToken.CanBeCanceled || !HasMore || IsLoadingFiles)
            return;

        var requestId = ++_filesRequestId;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_activeToken);
        var token = request.Token;
        IsLoadingFiles = true;
        FilesError = null;
        try
        {
            var page = await FetchPageAsync(server, Search, _nextOffset, token);
            if (requestId == _filesRequestId && !token.IsCancellationRequested)
                ApplyPage(page, append: true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (requestId == _filesRequestId)
                FilesError = UiError.FromException(exception);
        }
        finally
        {
            if (requestId == _filesRequestId)
                IsLoadingFiles = false;
        }
    }

    public void SelectFile(UploadFileResponse? file)
    {
        DeleteError = null;
        _thumbnailRequest?.Cancel();
        _thumbnailRequest = null;
        var requestId = ++_thumbnailRequestId;
        SelectedFile = file;
        SelectedThumbnail = file?.Thumbnail is { Length: > 0 } inline ? inline : null;
        IsLoadingThumbnail = file is not null && SelectedThumbnail is null;
        if (file is null || SelectedThumbnail is not null || Server is not { } server || !_activeToken.CanBeCanceled)
            return;

        var request = CancellationTokenSource.CreateLinkedTokenSource(_activeToken);
        _thumbnailRequest = request;
        _ = LoadThumbnailAsync(server, file.Id, requestId, request);
    }

    public string? PlaybackUrl(Guid fileId)
    {
        if (Server is not { } server)
            return null;
        return new Uri(ServerCatalog.NormalizeAddress(server.Info.Address), $"api/v1/storage/files/{fileId}/download?inline=true").AbsoluteUri;
    }

    public async Task<string?> ValidatePlaybackAsync(Guid fileId)
    {
        if (Server is not { } server || !_activeToken.CanBeCanceled)
            return "Сервер недоступен.";

        try
        {
            return await server.Client.Storage.CheckStorageFileDownloadAsync(fileId, _activeToken)
                ? null
                : "Файл отсутствует в хранилище или был удалён.";
        }
        catch (OperationCanceledException) when (_activeToken.IsCancellationRequested)
        {
            return "Проверка файла отменена.";
        }
        catch (Exception exception)
        {
            return $"Не удалось проверить доступность файла: {exception.Message}";
        }
    }

    public async Task UploadFilesAsync(IReadOnlyList<ChannelFileUpload> uploads)
    {
        if (uploads.Count == 0 || Server is not { } server || !_activeToken.CanBeCanceled)
            return;

        _uploadCancellation?.Cancel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_activeToken);
        _uploadCancellation = cancellation;
        var token = cancellation.Token;
        var failures = new List<string>();
        var uploadedCount = 0;
        IsUploading = true;
        UploadProgress = 0;
        FilesError = null;

        try
        {
            for (var index = 0; index < uploads.Count; index++)
            {
                var upload = uploads[index];
                try
                {
                    await using var stream = upload.OpenStream();
                    var current = index;
                    var progress = new Progress<double>(value => UploadProgress = Math.Clamp((current + value) / uploads.Count, 0, 1));
                    var result = await server.Client.Storage.UploadStorageFileAsync(upload.Filename, stream, upload.Length, progress, token);
                    SelectFile(result);
                    uploadedCount++;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    var error = UiError.FromException(exception);
                    failures.Add($"{upload.Filename}: {error.Message}");
                }
            }

            if (uploadedCount > 0)
            {
                Search = "";
                _uploadCancellation = null;
                IsUploading = false;
                await SearchFilesAsync("", debounce: false);
            }
            UploadProgress = uploadedCount == uploads.Count ? 1 : (double)uploadedCount / uploads.Count;
            if (token.IsCancellationRequested && !_activeToken.IsCancellationRequested)
            {
                FilesError = UiError.Text(
                    "Загрузка отменена",
                    uploadedCount > 0
                        ? "Загрузка отменена. Уже загруженные файлы сохранены."
                        : "Загрузка отменена.",
                    "upload_cancelled");
            }
            else if (failures.Count > 0)
            {
                FilesError = new UiError(
                    failures.Count == 1 ? "Не удалось загрузить файл" : "Не удалось загрузить файлы",
                    string.Join("\n", failures),
                    "upload_failed");
            }
        }
        catch (OperationCanceledException) when (_activeToken.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_uploadCancellation, cancellation))
                _uploadCancellation = null;
            IsUploading = false;
        }
    }

    public void CancelUpload() => _uploadCancellation?.Cancel();

    public async Task<bool> DeleteSelectedFileAsync()
    {
        if (Server is not { } server || SelectedFile is not { } file || !_activeToken.CanBeCanceled)
            return false;

        IsDeleting = true;
        DeleteError = null;
        try
        {
            if (!await server.Client.Storage.DeleteStorageFileAsync(file.Id, _activeToken))
            {
                DeleteError = new UiError(
                    "Файл не найден",
                    "Файл уже удалён или не найден.",
                    ApiProblemCodes.FileNotFound,
                    Status: 404);
                return false;
            }
            SelectFile(null);
            await SearchFilesAsync(Search, debounce: false);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            DeleteError = UiError.FromException(exception);
            return false;
        }
        finally
        {
            IsDeleting = false;
        }
    }

    private async Task LoadThumbnailAsync(ServerSession server, Guid fileId, int requestId, CancellationTokenSource request)
    {
        try
        {
            var thumbnail = await server.Client.Storage.GetStorageThumbnailAsync(fileId, request.Token);
            if (requestId == _thumbnailRequestId && SelectedFile?.Id == fileId)
                SelectedThumbnail = thumbnail is { Length: > 0 } ? thumbnail : null;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (requestId == _thumbnailRequestId && SelectedFile?.Id == fileId)
                SelectedThumbnail = null;
        }
        finally
        {
            if (requestId == _thumbnailRequestId)
                IsLoadingThumbnail = false;
            if (ReferenceEquals(_thumbnailRequest, request))
                _thumbnailRequest = null;
            request.Dispose();
        }
    }

    private async Task<FilePage> FetchPageAsync(ServerSession server, string search, int offset, CancellationToken token)
    {
        if (_legacyResults is not null && string.Equals(_legacySearch, search, StringComparison.Ordinal))
            return LocalPage(_legacyResults, offset);

        StorageFilePageResponse? page = string.IsNullOrWhiteSpace(search)
            ? await server.Client.Storage.GetStorageFilesPageAsync(PageSize, offset, token)
            : await server.Client.Storage.SearchStorageFilesPageAsync(search, PageSize, offset, token);
        if (page is not null)
            return new FilePage(page.Items, page.TotalCount, page.Offset + page.Items.Count, page.HasMore, null);

        // Fallback for servers that don't yet echo server-side search metadata.
        var all = await server.Client.Storage.GetStorageFilesAsync(token);
        var filtered = string.IsNullOrWhiteSpace(search)
            ? all
            : all.Where(file => file.Filename.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
        _legacySearch = search;
        _legacyResults = filtered;
        return LocalPage(filtered, offset);
    }

    private static FilePage LocalPage(IReadOnlyList<UploadFileResponse> all, int offset)
    {
        var items = all.Skip(offset).Take(PageSize).ToArray();
        var next = offset + items.Length;
        return new FilePage(items, all.Count, next, next < all.Count, all);
    }

    private void ApplyPage(FilePage page, bool append)
    {
        Files = append ? Files.Concat(page.Items).ToArray() : page.Items;
        TotalCount = page.TotalCount;
        _nextOffset = page.NextOffset;
        HasMore = page.HasMore;
        if (page.LegacyResults is not null)
        {
            _legacyResults = page.LegacyResults;
            _legacySearch = Search;
        }
        else if (!append)
        {
            _legacyResults = null;
            _legacySearch = null;
        }
    }

    private sealed record FilePage(IReadOnlyList<UploadFileResponse> Items, int TotalCount, int NextOffset,
        bool HasMore, IReadOnlyList<UploadFileResponse>? LegacyResults);
}
