using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Shared.Errors;
using NtStreamer.Client.Shared.Formatting;
using NtStreamer.Client.Shared.Servers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Shared.ViewModels;

public enum ChannelSourceKind
{
    Generator,
    File,
    Device
}

public enum EncoderRateMode
{
    Automatic,
    Quality,
    ConstantBitrate
}

public enum VideoSizeMode
{
    Scale,
    Fixed
}

public sealed record ChannelFileUpload(string Filename, long Length, Func<Stream> OpenStream);

/// <summary>Мастер создания и редактирования источника канала.</summary>
public sealed partial class ChannelEditorViewModel(ServerCatalog catalog) : ServerViewModelBase(catalog)
{
    private CancellationToken _activationToken;
    private CancellationTokenSource? _fileRequest;
    private CancellationTokenSource? _uploadCancellation;
    private CancellationTokenSource? _thumbnailRequest;
    private CancellationTokenSource? _snapshotRequest;
    private IReadOnlyList<UploadFileResponse> _legacySearchFiles = [];
    private int _fileRequestId;
    private int _thumbnailRequestId;
    private int _nextOffset;
    private List<FilterConfig> _preservedFilters = [];

    // Конфиг редактируемого канала-устройства: его режимы подставляются, когда загрузятся камера и микрофон.
    private DeviceSourceConfig? _editedDevice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(IsNew), nameof(Steps), nameof(CurrentStepTitle), nameof(IsLastStep), nameof(ShowSourceChoice), nameof(ShowGenerator), nameof(ShowFilePicker), nameof(ShowTranscoding), nameof(ShowDevice))]
    public partial string? EditingPath { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Steps), nameof(CurrentStepTitle), nameof(IsLastStep), nameof(ShowGenerator), nameof(ShowFilePicker), nameof(ShowTranscoding), nameof(ShowDevice))]
    public partial ChannelSourceKind? SourceKind { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentStepTitle), nameof(IsLastStep), nameof(ShowSourceChoice), nameof(ShowGenerator), nameof(ShowFilePicker), nameof(ShowTranscoding), nameof(ShowDevice))]
    public partial int CurrentStep { get; set; }

    [ObservableProperty] public partial string ChannelPath { get; set; } = "";
    [ObservableProperty] public partial bool Enabled { get; set; } = true;
    [ObservableProperty] public partial UiError? ValidationError { get; private set; }
    [ObservableProperty] public partial bool IsSaving { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFilePicker), nameof(ShowTranscoding))]
    public partial UploadFileResponse? File { get; private set; }
    [ObservableProperty] public partial byte[]? FileThumbnail { get; private set; }
    [ObservableProperty] public partial bool IsLoadingThumbnail { get; private set; }

    [ObservableProperty] public partial string FileSearch { get; set; } = "";
    [ObservableProperty] public partial IReadOnlyList<UploadFileResponse> StorageFiles { get; private set; } = [];
    [ObservableProperty] public partial int StorageTotal { get; private set; }
    [ObservableProperty] public partial bool HasMoreFiles { get; private set; }
    [ObservableProperty] public partial bool IsLoadingFiles { get; private set; }
    [ObservableProperty] public partial bool IsUploading { get; private set; }
    [ObservableProperty] public partial double UploadProgress { get; private set; }
    [ObservableProperty] public partial UiError? FileError { get; private set; }

    [ObservableProperty] public partial int GeneratorWidth { get; set; } = 640;
    [ObservableProperty] public partial int GeneratorHeight { get; set; } = 480;
    [ObservableProperty] public partial int GeneratorFps { get; set; } = 25;
    [ObservableProperty] public partial FrameGeneratorType GeneratorPattern { get; set; } = FrameGeneratorType.Box;
    [ObservableProperty] public partial CodecType GeneratorCodec { get; set; } = CodecType.H264;
    [ObservableProperty] public partial EncoderRateMode GeneratorRateMode { get; set; }
    [ObservableProperty] public partial int GeneratorQuality { get; set; } = 55;
    [ObservableProperty] public partial int GeneratorBitrateKbps { get; set; } = 4000;

    [ObservableProperty] public partial bool TranscodingEnabled { get; set; }
    [ObservableProperty] public partial bool TranscodeVideo { get; set; }
    [ObservableProperty] public partial bool TranscodeAudio { get; set; }
    [ObservableProperty] public partial CodecType VideoCodec { get; set; } = CodecType.H264;
    [ObservableProperty] public partial VideoSizeMode VideoSizeMode { get; set; } = VideoSizeMode.Scale;
    [ObservableProperty] public partial int VideoScalePercent { get; set; } = 100;
    [ObservableProperty] public partial int? VideoFixedWidth { get; set; }
    [ObservableProperty] public partial int? VideoFixedHeight { get; set; }
    [ObservableProperty] public partial EncoderRateMode VideoRateMode { get; set; }
    [ObservableProperty] public partial int VideoQuality { get; set; } = 55;
    [ObservableProperty] public partial int VideoBitrateKbps { get; set; } = 4000;
    [ObservableProperty] public partial CodecType AudioCodec { get; set; } = CodecType.AAC;
    [ObservableProperty] public partial SampleRate AudioSampleRate { get; set; } = SampleRate.Hz48000;
    [ObservableProperty] public partial int AudioChannels { get; set; } = 2;
    [ObservableProperty] public partial int AudioBitrateKbps { get; set; } = 128;

    [ObservableProperty] public partial IReadOnlyList<CaptureDeviceResponse> Cameras { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<CaptureDeviceResponse> Microphones { get; private set; } = [];
    [ObservableProperty] public partial UiError? DeviceError { get; private set; }
    [ObservableProperty] public partial byte[]? CameraSnapshot { get; private set; }
    [ObservableProperty] public partial bool IsLoadingSnapshot { get; private set; }
    [ObservableProperty] public partial string? SnapshotError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CameraCodecs), nameof(CameraTranscodeCodecs))]
    public partial IReadOnlyList<VideoCapabilityResponse> CameraModes { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MicrophoneChannels))]
    public partial IReadOnlyList<AudioCapabilityResponse> MicrophoneModes { get; private set; } = [];

    /// <summary>Камера; режимы подгружаются при выборе.</summary>
    [ObservableProperty] public partial string? VideoDeviceId { get; set; }

    /// <summary>Микрофон; пусто - без звука.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMicrophone))]
    public partial string? AudioDeviceId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeviceCodec), nameof(DeviceSize), nameof(DeviceFps), nameof(DeviceSizes), nameof(DeviceFpsList), nameof(DeviceNeedsTranscode))]
    public partial DeviceVideoChoice? DeviceVideo { get; private set; }

    public bool IsEditing => !string.IsNullOrWhiteSpace(EditingPath);
    public bool IsNew => !IsEditing;
    public bool ShowSourceChoice => IsNew && CurrentStep == 0;
    public bool ShowGenerator => SourceKind == ChannelSourceKind.Generator && (IsEditing || CurrentStep == 1);
    public bool ShowFilePicker => SourceKind == ChannelSourceKind.File && (IsEditing ? CurrentStep == 0 : CurrentStep == 1);
    public bool ShowTranscoding => SourceKind == ChannelSourceKind.File && CurrentStep == (IsEditing ? 1 : 2);
    public bool ShowDevice => SourceKind == ChannelSourceKind.Device && (IsEditing || CurrentStep == 1);
    public bool IsLastStep => CurrentStep >= Steps.Count - 1;
    public string CurrentStepTitle => Steps.Count == 0 ? "" : Steps[Math.Clamp(CurrentStep, 0, Steps.Count - 1)];
    public IReadOnlyList<string> Steps => IsEditing
        ? SourceKind switch
        {
            ChannelSourceKind.File => [ChannelText.SourceType(SourceKind), "Перекодирование"],
            ChannelSourceKind.Device => [ChannelText.SourceType(SourceKind)],
            _ => ["Параметры генератора"]
        }
        : SourceKind switch
        {
            ChannelSourceKind.Generator => ["Источник", ChannelText.SourceType(SourceKind)],
            ChannelSourceKind.File => ["Источник", ChannelText.SourceType(SourceKind), "Перекодирование"],
            ChannelSourceKind.Device => ["Источник", ChannelText.SourceType(SourceKind)],
            _ => ["Источник"]
        };

    public IReadOnlyList<CodecType> CameraCodecs => DeviceVideoModes.CameraCodecs(CameraModes);
    public IReadOnlyList<CodecType> CameraTranscodeCodecs => DeviceVideoModes.TranscodeCodecs(CameraModes);
    public IReadOnlyList<(int Width, int Height)> DeviceSizes =>
        DeviceVideo is { } choice ? DeviceVideoModes.Sizes(CameraModes, choice.Codec) : [];
    public IReadOnlyList<double> DeviceFpsList =>
        DeviceVideo is { } choice ? DeviceVideoModes.Fps(CameraModes, choice.Codec, choice.Width, choice.Height) : [];
    public bool DeviceNeedsTranscode =>
        DeviceVideo is { } choice && !DeviceVideoModes.IsCameraCodec(CameraModes, choice.Codec);
    public bool HasMicrophone => !string.IsNullOrEmpty(AudioDeviceId);

    /// <summary>Каналы звука: не больше, чем у микрофона, и не больше, чем делает сервер.</summary>
    public IReadOnlyList<int> MicrophoneChannels =>
        [.. Enumerable.Range(1, Math.Clamp(MicrophoneModes.Select(mode => mode.Channels).DefaultIfEmpty(TranscodeCatalog.MaxChannels).Max(), 1, TranscodeCatalog.MaxChannels))];

    public CodecType DeviceCodec
    {
        get => DeviceVideo?.Codec ?? TranscodeCatalog.VideoCodecs[0];
        set
        {
            if (DeviceVideo is { } choice)
                DeviceVideo = DeviceVideoModes.WithCodec(CameraModes, choice, value);
        }
    }

    /// <summary>Разрешение строкой <c>1280x720</c> - значение пункта списка.</summary>
    public string DeviceSize
    {
        get => DeviceVideo is { } choice ? SizeKey(choice.Width, choice.Height) : "";
        set
        {
            if (DeviceVideo is { } choice && value.Split('x') is [var width, var height]
                && int.TryParse(width, out var w) && int.TryParse(height, out var h))
                DeviceVideo = DeviceVideoModes.WithSize(CameraModes, choice, w, h);
        }
    }

    public double DeviceFps
    {
        get => DeviceVideo?.Fps ?? 0;
        set
        {
            if (DeviceVideo is { } choice)
                DeviceVideo = choice with { Fps = value };
        }
    }

    public static string SizeKey(int width, int height) => $"{width}x{height}";

    public static IReadOnlyList<FrameGeneratorType> Patterns { get; } = Enum.GetValues<FrameGeneratorType>();
    public static IReadOnlyList<CodecType> GeneratorCodecs { get; } =
        [CodecType.H264, CodecType.HEVC, CodecType.VVC, CodecType.VP8, CodecType.VP9, CodecType.MPEG2VIDEO, CodecType.MPEG4, CodecType.MJPEG];
    public static IReadOnlyList<CodecType> VideoCodecs { get; } = TranscodeCatalog.VideoCodecs;
    public static IReadOnlyList<CodecType> AudioCodecs { get; } = TranscodeCatalog.AudioCodecs;
    public IReadOnlyList<SampleRate> SampleRates => TranscodeCatalog.SampleRatesFor(AudioCodec);

    public int AudioSampleRateHz
    {
        get => AudioSampleRate.Hz;
        set
        {
            if (SampleRate.TryCreate(value, out var rate) && SampleRates.Contains(rate))
                AudioSampleRate = rate;
        }
    }
    public static IReadOnlyList<int> ScalePresets { get; } = [10, 25, 50, 75, 90, 100, 150, 200];

    partial void OnAudioCodecChanged(CodecType value)
    {
        AudioSampleRate = NormalizeSampleRate(AudioSampleRate);
        OnPropertyChanged(nameof(SampleRates));
    }

    partial void OnAudioSampleRateChanged(SampleRate value) => OnPropertyChanged(nameof(AudioSampleRateHz));

    private SampleRate NormalizeSampleRate(SampleRate rate)
    {
        var rates = SampleRates;
        return rates.Count == 0 || rates.Contains(rate) ? rate
            : rates.Contains(SampleRate.Hz48000) ? SampleRate.Hz48000 : rates[0];
    }

    partial void OnVideoDeviceIdChanged(string? value)
    {
        CameraModes = [];
        DeviceVideo = null;
        DeviceError = null;
        _snapshotRequest?.Cancel();
        _snapshotRequest = null;
        CameraSnapshot = null;
        SnapshotError = null;
        IsLoadingSnapshot = false;
        if (value is null || Server is not { } server)
            return;

        if (string.IsNullOrWhiteSpace(ChannelPath) && Cameras.FirstOrDefault(camera => camera.Id == value) is { } camera)
            ChannelPath = SuggestPath(camera.Name);

        if (_activationToken.CanBeCanceled)
        {
            _snapshotRequest = CancellationTokenSource.CreateLinkedTokenSource(_activationToken);
            _ = LoadSnapshotAsync(server, value, _snapshotRequest);
        }

        Load(token => server.Client.Devices.GetDeviceAsync(value, token), device =>
        {
            if (VideoDeviceId != value)
                return;
            if (device is null)
            {
                DeviceError = UiError.Text("Камера не подключена", "Камера не подключена к серверу. Подключите её или выберите другую.", "device_unavailable");
                return;
            }

            CameraModes = [.. device.Capabilities.OfType<VideoCapabilityResponse>()];
            DeviceVideo = _editedDevice?.VideoDeviceId == value
                ? DeviceVideoModes.FromConfig(CameraModes, _editedDevice)
                : DeviceVideoModes.Best(CameraModes);
        });
    }

    // Не через Load: снимок идёт до нескольких секунд и не должен блокировать форму, а его ошибка - не ошибка страницы.
    private async Task LoadSnapshotAsync(ServerSession server, string deviceId, CancellationTokenSource request)
    {
        IsLoadingSnapshot = true;
        try
        {
            var snapshot = await server.Client.Devices.GetDeviceSnapshotAsync(deviceId, request.Token);
            if (ReferenceEquals(_snapshotRequest, request))
            {
                CameraSnapshot = snapshot is { Length: > 0 } ? snapshot : null;
                SnapshotError = CameraSnapshot is null ? "Камера не отдала кадр." : null;
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(_snapshotRequest, request))
                SnapshotError = exception.Message;
        }
        finally
        {
            if (ReferenceEquals(_snapshotRequest, request))
            {
                IsLoadingSnapshot = false;
                _snapshotRequest = null;
            }
            request.Dispose();
        }
    }

    partial void OnAudioDeviceIdChanged(string? value)
    {
        MicrophoneModes = [];
        if (string.IsNullOrEmpty(value) || Server is not { } server)
            return;

        Load(token => server.Client.Devices.GetDeviceAsync(value, token), device =>
        {
            if (AudioDeviceId != value)
                return;
            if (device is null)
            {
                DeviceError = UiError.Text("Микрофон не подключён", "Микрофон не подключён к серверу. Подключите его или выберите другой.", "device_unavailable");
                return;
            }

            MicrophoneModes = [.. device.Capabilities.OfType<AudioCapabilityResponse>()];
            if (_editedDevice?.AudioDeviceId == value)
            {
                AudioChannels = Math.Min(AudioChannels, MicrophoneChannels[^1]);
                return;
            }

            // Родные каналы и частота микрофона, если кодек её принимает: без пересэмплирования.
            AudioChannels = MicrophoneChannels[^1];
            SampleRate native = MicrophoneModes.Select(mode => mode.SampleRate)
                .Where(rate => SampleRates.Contains(rate))
                .DefaultIfEmpty()
                .Max();
            if (!native.IsEmpty)
                AudioSampleRate = native;
        });
    }

    private void LoadDevices()
    {
        if (Server is not { } server || Cameras.Count > 0)
            return;

        Load(token => server.Client.Devices.GetDevicesAsync(token), devices =>
        {
            Cameras = [.. devices.Where(device => device.Type == CaptureDeviceType.Video)];
            Microphones = [.. devices.Where(device => device.Type == CaptureDeviceType.Audio)];
            if (VideoDeviceId is null && Cameras.Count > 0)
                VideoDeviceId = Cameras[0].Id;
            else if (VideoDeviceId is null)
                DeviceError = UiError.Text("Камеры не найдены", "К серверу не подключено ни одной камеры.", "device_unavailable");
        });
    }

    partial void OnEditingPathChanged(string? value)
    {
        ArgumentChanged();
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(IsNew));
    }

    partial void OnSourceKindChanged(ChannelSourceKind? value)
    {
        ValidationError = null;
        CurrentStep = IsEditing ? 0 : value is null ? 0 : 1;
        if (value == ChannelSourceKind.Device)
            LoadDevices();
    }

    protected override Task OnActivatedAsync(ServerSession server, CancellationToken ct)
    {
        _activationToken = ct;
        ResetDraft();

        if (!IsEditing)
            return Task.CompletedTask;

        var originalPath = EditingPath!;
        Load(async token =>
        {
            var channel = await server.Client.Channels.GetChannelAsync(originalPath, token)
                ?? throw new InvalidOperationException($"Канал «{originalPath}» не найден.");
            if (channel.Source is not (GeneratorSourceConfig or FileSourceConfig or DeviceSourceConfig))
                throw new InvalidOperationException("Тип источника этого канала не поддерживается.");
            return channel;
        }, channel =>
        {

            ChannelPath = channel.Path;
            Enabled = channel.Enabled;
            switch (channel.Source)
            {
                case GeneratorSourceConfig generator:
                    SourceKind = ChannelSourceKind.Generator;
                    GeneratorWidth = generator.Width;
                    GeneratorHeight = generator.Height;
                    GeneratorFps = generator.Fps;
                    GeneratorPattern = generator.Pattern;
                    GeneratorCodec = generator.VideoCodec ?? CodecType.H264;
                    LoadGeneratorRate(generator);
                    break;
                case FileSourceConfig fileSource:
                    SourceKind = ChannelSourceKind.File;
                    LoadTranscoding(fileSource.Transcoding);
                    if (fileSource.StorageFileId is { } fileId)
                    {
                        Load(token => server.Client.Storage.GetStorageFileAsync(fileId, token), file =>
                        {
                            if (file is not null)
                                SelectFile(file);
                            else
                                FileError = UiError.Text("Файл не найден", "Файл источника больше не найден в медиатеке. Выберите другой.", "file_not_found");
                        });
                    }
                    else
                    {
                        FileError = UiError.Text("Файл не выбран", "Старый источник не связан с медиатекой. Выберите файл из хранилища.", "file_required");
                    }
                    break;
                case DeviceSourceConfig device:
                    _editedDevice = device;
                    LoadTranscoding(device.Transcoding);
                    VideoDeviceId = device.VideoDeviceId;
                    AudioDeviceId = device.AudioDeviceId;
                    SourceKind = ChannelSourceKind.Device;
                    break;
            }
        });

        return Task.CompletedTask;
    }

    protected override ValueTask OnDeactivatedAsync()
    {
        _fileRequest?.Cancel();
        _fileRequest?.Dispose();
        _fileRequest = null;
        _uploadCancellation?.Cancel();
        _thumbnailRequest?.Cancel();
        _thumbnailRequest = null;
        _snapshotRequest?.Cancel();
        _snapshotRequest = null;
        _fileRequestId++;
        _activationToken = default;
        File = null;
        FileThumbnail = null;
        IsLoadingThumbnail = false;
        IsLoadingFiles = false;
        IsUploading = false;
        StorageTotal = 0;
        HasMoreFiles = false;
        StorageFiles = [];
        FileError = null;
        ValidationError = null;
        _legacySearchFiles = [];
        _nextOffset = 0;
        return default;
    }

    public void SelectSource(ChannelSourceKind kind)
    {
        if (IsEditing)
            return;
        SourceKind = kind;
        ValidationError = null;
    }

    public void SelectFile(UploadFileResponse file)
    {
        _thumbnailRequest?.Cancel();
        _thumbnailRequest = null;
        var requestId = ++_thumbnailRequestId;
        File = file;
        FileError = null;
        ValidationError = null;
        if (string.IsNullOrWhiteSpace(ChannelPath))
            ChannelPath = SuggestPath(file.Filename);

        FileThumbnail = file.Thumbnail is { Length: > 0 } uploadedThumbnail ? uploadedThumbnail : null;
        IsLoadingThumbnail = FileThumbnail is null;
        if (FileThumbnail is null && _activationToken.CanBeCanceled)
        {
            var request = CancellationTokenSource.CreateLinkedTokenSource(_activationToken);
            _thumbnailRequest = request;
            _ = LoadThumbnailAsync(file.Id, requestId, request);
        }
    }

    private async Task LoadThumbnailAsync(Guid fileId, int requestId, CancellationTokenSource request)
    {
        try
        {
            var thumbnail = await Server!.Client.Storage.GetStorageThumbnailAsync(fileId, request.Token);
            if (requestId == _thumbnailRequestId && File?.Id == fileId)
                FileThumbnail = thumbnail is { Length: > 0 } ? thumbnail : null;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            // Missing preview and server errors are both represented by the same calm placeholder.
            if (requestId == _thumbnailRequestId && File?.Id == fileId)
                FileThumbnail = null;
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

    public async Task SearchFilesAsync(string? search, bool append = false)
    {
        if (Server is not { } server || !_activationToken.CanBeCanceled)
            return;

        var value = (search ?? "").Trim();
        if (append && !HasMoreFiles)
            return;

        _fileRequest?.Cancel();
        _fileRequest?.Dispose();
        _fileRequest = CancellationTokenSource.CreateLinkedTokenSource(_activationToken);
        var token = _fileRequest.Token;
        var requestId = ++_fileRequestId;
        var offset = append ? _nextOffset : 0;

        if (!append)
        {
            FileSearch = value;
            StorageFiles = [];
            StorageTotal = 0;
            _nextOffset = 0;
            HasMoreFiles = false;
            _legacySearchFiles = [];
        }

        IsLoadingFiles = true;
        FileError = null;
        try
        {
            if (!append)
                await Task.Delay(250, token);

            const int pageSize = 30;
            StorageFilePageResponse? page = string.IsNullOrWhiteSpace(value)
                ? await server.Client.Storage.GetStorageFilesPageAsync(pageSize, offset, token)
                : await server.Client.Storage.SearchStorageFilesPageAsync(value, pageSize, offset, token);

            IReadOnlyList<UploadFileResponse> items;
            int total;
            int nextOffset;
            bool hasMore;
            if (page is not null)
            {
                items = page.Items;
                total = page.TotalCount;
                nextOffset = page.Offset + page.Items.Count;
                hasMore = page.HasMore;
            }
            else
            {
                // Старый сервер не имеет v2-поиска и страниц: загружаем полный список только в этом fallback.
                if (_legacySearchFiles.Count == 0)
                {
                    var all = await server.Client.Storage.GetStorageFilesAsync(token);
                    _legacySearchFiles = string.IsNullOrWhiteSpace(value)
                        ? all
                        : all.Where(x => x.Filename.Contains(value, StringComparison.OrdinalIgnoreCase)).ToArray();
                }
                var allItems = _legacySearchFiles;
                items = allItems.Skip(offset).Take(pageSize).ToArray();
                total = allItems.Count;
                nextOffset = offset + items.Count;
                hasMore = nextOffset < total;
            }

            if (requestId != _fileRequestId || token.IsCancellationRequested)
                return;

            StorageFiles = append ? StorageFiles.Concat(items).ToArray() : items;
            StorageTotal = total;
            _nextOffset = nextOffset;
            HasMoreFiles = hasMore;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (requestId == _fileRequestId)
                FileError = UiError.FromException(exception);
        }
        finally
        {
            if (requestId == _fileRequestId)
                IsLoadingFiles = false;
        }
    }

    public async Task UploadFilesAsync(IReadOnlyList<ChannelFileUpload> uploads)
    {
        if (uploads.Count == 0 || Server is not { } server || !_activationToken.CanBeCanceled)
            return;

        _uploadCancellation?.Cancel();
        using var uploadCancellation = CancellationTokenSource.CreateLinkedTokenSource(_activationToken);
        _uploadCancellation = uploadCancellation;
        var uploadToken = uploadCancellation.Token;
        IsUploading = true;
        UploadProgress = 0;
        FileError = null;
        var errors = new List<string>();
        var completed = 0;
        var cancelledByUser = false;
        try
        {
            for (var index = 0; index < uploads.Count; index++)
            {
                var upload = uploads[index];
                try
                {
                    await using var content = upload.OpenStream();
                    var fileIndex = index;
                    var progress = new Progress<double>(value =>
                        UploadProgress = Math.Clamp((fileIndex + value) / uploads.Count, 0, 1));
                    var uploaded = await server.Client.Storage.UploadStorageFileAsync(upload.Filename, content, upload.Length, progress, uploadToken);
                    SelectFile(uploaded);
                    completed++;
                }
                catch (OperationCanceledException) when (uploadToken.IsCancellationRequested)
                {
                    cancelledByUser = !_activationToken.IsCancellationRequested;
                    break;
                }
                catch (Exception exception)
                {
                    var error = UiError.FromException(exception);
                    errors.Add($"{upload.Filename}: {error.Message}");
                }
            }

            UploadProgress = 1;
            if (completed > 0)
            {
                if (ReferenceEquals(_uploadCancellation, uploadCancellation))
                    _uploadCancellation = null;
                IsUploading = false;
                await SearchFilesAsync(FileSearch);
            }

            if (cancelledByUser)
            {
                FileError = UiError.Text(
                    "Загрузка отменена",
                    completed > 0 ? "Загрузка отменена. Уже загруженные файлы сохранены." : "Загрузка отменена.",
                    "upload_cancelled");
            }
            else if (errors.Count > 0)
            {
                FileError = new UiError(
                    errors.Count == 1 ? "Не удалось загрузить файл" : "Не удалось загрузить файлы",
                    string.Join("\n", errors),
                    "upload_failed");
            }
            else
            {
                FileError = null;
            }
        }
        catch (OperationCanceledException) when (_activationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            FileError = UiError.FromException(exception);
        }
        finally
        {
            if (ReferenceEquals(_uploadCancellation, uploadCancellation))
                _uploadCancellation = null;
            IsUploading = false;
        }
    }

    public void CancelUpload() => _uploadCancellation?.Cancel();

    public bool NextStep()
    {
        var error = ValidateStep(CurrentStep);
        if (error is not null)
        {
            var field = ValidatePath() == error ? "path" : null;
            ValidationError = UiError.Validation(error, field);
            return false;
        }

        ValidationError = null;
        CurrentStep = Math.Min(CurrentStep + 1, Steps.Count - 1);
        return true;
    }

    public void PreviousStep()
    {
        ValidationError = null;
        CurrentStep = Math.Max(0, CurrentStep - 1);
    }

    public async Task<ChannelInfoResponse?> SaveAsync()
    {
        var error = ValidateAll();
        if (error is not null)
        {
            var field = ValidatePath() == error ? "path" : null;
            ValidationError = UiError.Validation(error, field);
            return null;
        }

        if (Server is not { } server)
            return null;

        ValidationError = null;
        IsSaving = true;
        try
        {
            var config = BuildConfig();
            if (IsEditing)
                return await server.Client.Channels.UpdateSourceAsync(EditingPath!, config, _activationToken)
                    ?? throw new InvalidOperationException($"Канал «{EditingPath}» не найден.");
            return await server.Client.Channels.AddSourceAsync(config, _activationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ValidationError = UiError.FromException(exception);
            return null;
        }
        finally
        {
            IsSaving = false;
        }
    }

    private string? ValidateStep(int step)
    {
        var pathError = ValidatePath();
        if (pathError is not null)
            return pathError;
        if (ShowSourceChoice)
        {
            if (SourceKind is null)
                return "Выберите тип источника.";
        }
        if (ShowGenerator)
            return ValidateGenerator();
        if (ShowFilePicker)
            return File is null ? "Выберите или загрузите файл." : null;
        if (ShowTranscoding)
            return ValidateTranscoding();
        if (ShowDevice)
            return ValidateDevice();
        return null;
    }

    private string? ValidateAll()
    {
        var pathError = ValidatePath();
        if (pathError is not null)
            return pathError;
        if (SourceKind is null)
            return "Выберите тип источника.";
        return SourceKind switch
        {
            ChannelSourceKind.Generator => ValidateGenerator(),
            ChannelSourceKind.Device => ValidateDevice(),
            _ => File is null ? "Выберите или загрузите файл." : ValidateTranscoding()
        };
    }

    private string? ValidateDevice()
    {
        if (DeviceVideo is not { } choice || DeviceVideoModes.Capture(CameraModes, choice) is null)
            return "Выберите камеру и её режим.";
        if (DeviceNeedsTranscode && VideoRateMode == EncoderRateMode.Quality && VideoQuality is < 0 or > 100)
            return "Качество видео должно быть от 0 до 100.";
        if (DeviceNeedsTranscode && VideoRateMode == EncoderRateMode.ConstantBitrate && VideoBitrateKbps is < 1 or > 100_000)
            return "Битрейт видео должен быть от 1 до 100000 Кбит/с.";
        if (HasMicrophone && AudioBitrateKbps is < 1 or > 1000)
            return "Битрейт аудио должен быть от 1 до 1000 Кбит/с.";
        return null;
    }

    private string? ValidatePath()
    {
        if (IsEditing)
            return null;
        var path = ChannelPath.Trim();
        if (path.Length == 0)
            return "Укажите имя канала.";
        if (path.Length > 64)
            return "Имя канала не должно превышать 64 символа.";
        if (path.Any(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c)))
            return "Имя не должно содержать разделители пути или недопустимые символы.";
        if (path.All(c => c == '.') || path.Equals("new", StringComparison.OrdinalIgnoreCase) || path.Equals("edit", StringComparison.OrdinalIgnoreCase))
            return "Это имя зарезервировано. Выберите другое.";
        return null;
    }

    private string? ValidateGenerator()
    {
        if (GeneratorWidth is < 16 or > 7680 || GeneratorHeight is < 16 or > 7680)
            return "Размер генератора должен быть от 16 до 7680 пикселей.";
        if (GeneratorWidth % 2 != 0 || GeneratorHeight % 2 != 0)
            return "Ширина и высота должны быть чётными.";
        if (GeneratorFps is < 1 or > 120)
            return "Частота кадров должна быть от 1 до 120 FPS.";
        if (GeneratorRateMode == EncoderRateMode.Quality && GeneratorQuality is < 0 or > 100)
            return "Качество должно быть от 0 до 100.";
        if (GeneratorRateMode == EncoderRateMode.ConstantBitrate && GeneratorBitrateKbps is < 1 or > 100_000)
            return "Битрейт должен быть от 1 до 100000 Кбит/с.";
        return null;
    }

    private string? ValidateTranscoding()
    {
        if (!TranscodingEnabled)
            return null;
        if (!TranscodeVideo && !TranscodeAudio && _preservedFilters.Count == 0)
            return "Включите перекодирование видео или аудио либо выключите перекодирование.";
        if (TranscodeVideo && VideoSizeMode == VideoSizeMode.Scale && VideoScalePercent is < TranscodeCatalog.MinPercent or > TranscodeCatalog.MaxPercent)
            return $"Масштаб должен быть от {TranscodeCatalog.MinPercent}% до {TranscodeCatalog.MaxPercent}%.";
        if (TranscodeVideo && VideoSizeMode == VideoSizeMode.Fixed)
        {
            var widthError = ValidateFixedDimension(VideoFixedWidth, "Ширина");
            if (widthError is not null)
                return widthError;
            var heightError = ValidateFixedDimension(VideoFixedHeight, "Высота");
            if (heightError is not null)
                return heightError;
        }
        if (TranscodeVideo && VideoRateMode == EncoderRateMode.Quality && VideoQuality is < 0 or > 100)
            return "Качество видео должно быть от 0 до 100.";
        if (TranscodeVideo && VideoRateMode == EncoderRateMode.ConstantBitrate && VideoBitrateKbps is < 1 or > 100_000)
            return "Битрейт видео должен быть от 1 до 100000 Кбит/с.";
        if (TranscodeAudio && AudioBitrateKbps is < 1 or > 1000)
            return "Битрейт аудио должен быть от 1 до 1000 Кбит/с.";
        if (TranscodeAudio && AudioChannels is not (1 or 2))
            return "Для аудио доступны моно или стерео.";
        return null;
    }

    private static string? ValidateFixedDimension(int? value, string label)
    {
        if (value is null)
            return null;
        if (value < 2)
            return $"{label}: укажите не меньше 2 пикселей или оставьте поле пустым для пропорции.";
        if (value > TranscodeCatalog.MaxSize)
            return $"{label}: максимальный размер — {TranscodeCatalog.MaxSize} пикселей.";
        return null;
    }

    private SourceConfig BuildConfig()
    {
        var path = IsEditing ? EditingPath! : ChannelPath.Trim();
        if (SourceKind == ChannelSourceKind.Generator)
        {
            var (bitrate, maxBitrate, quality) = GeneratorRate();
            return new GeneratorSourceConfig
            {
                Path = path,
                Enabled = Enabled,
                Width = GeneratorWidth,
                Height = GeneratorHeight,
                Fps = GeneratorFps,
                Pattern = GeneratorPattern,
                VideoCodec = GeneratorCodec,
                Bitrate = bitrate,
                MaxBitrate = maxBitrate,
                Quality = quality
            };
        }

        if (SourceKind == ChannelSourceKind.Device)
        {
            var choice = DeviceVideo!.Value;
            return new DeviceSourceConfig
            {
                Path = path,
                Enabled = Enabled,
                VideoDeviceId = VideoDeviceId!,
                VideoMode = DeviceVideoModes.Capture(CameraModes, choice),
                AudioDeviceId = HasMicrophone ? AudioDeviceId : null,
                AudioMode = HasMicrophone && string.Equals(AudioDeviceId, _editedDevice?.AudioDeviceId, StringComparison.OrdinalIgnoreCase)
                    ? _editedDevice?.AudioMode : null,
                Transcoding = DeviceNeedsTranscode || HasMicrophone
                    ? new TranscodingConfig
                    {
                        // Размер кадра - как у камеры.
                        Video = DeviceNeedsTranscode ? BuildVideo(choice.Codec, null, null) : null,
                        Audio = HasMicrophone ? BuildAudio() : null,
                        Filters = [.. _preservedFilters.Select(filter => filter.Clone())]
                    }
                    : null
            };
        }

        return new FileSourceConfig
        {
            Path = path,
            Enabled = Enabled,
            StorageFileId = File!.Id,
            Transcoding = BuildTranscoding()
        };
    }

    private TranscodingConfig? BuildTranscoding()
    {
        if (!TranscodingEnabled)
            return null;
        var (width, height) = VideoSize();
        return new TranscodingConfig
        {
            Video = TranscodeVideo ? BuildVideo(VideoCodec, width, height) : null,
            Audio = TranscodeAudio ? BuildAudio() : null,
            Filters = [.. _preservedFilters.Select(filter => filter.Clone())]
        };
    }

    private VideoTranscodeConfig BuildVideo(CodecType codec, double? width, double? height)
    {
        var (bitrate, maxBitrate, quality) = VideoRate();
        return new VideoTranscodeConfig
        {
            Codec = codec,
            Width = width,
            Height = height,
            Bitrate = bitrate,
            MaxBitrate = maxBitrate,
            Quality = quality
        };
    }

    private AudioTranscodeConfig BuildAudio() => new()
    {
        Codec = AudioCodec,
        SampleRate = AudioSampleRate,
        Channels = AudioChannels,
        Bitrate = UnitConversions.KilobitsPerSecondToBitsPerSecond(AudioBitrateKbps)
    };

    private (int? Bitrate, int? MaxBitrate, int? Quality) GeneratorRate() => GeneratorRateMode switch
    {
        EncoderRateMode.Quality => (null, null, GeneratorQuality),
        EncoderRateMode.ConstantBitrate => (UnitConversions.KilobitsPerSecondToBitsPerSecond(GeneratorBitrateKbps), UnitConversions.KilobitsPerSecondToBitsPerSecond(GeneratorBitrateKbps), null),
        _ => (null, null, null)
    };

    private (int? Bitrate, int? MaxBitrate, int? Quality) VideoRate() => VideoRateMode switch
    {
        EncoderRateMode.Quality => (null, null, VideoQuality),
        EncoderRateMode.ConstantBitrate => (UnitConversions.KilobitsPerSecondToBitsPerSecond(VideoBitrateKbps), UnitConversions.KilobitsPerSecondToBitsPerSecond(VideoBitrateKbps), null),
        _ => (null, null, null)
    };

    private (double? Width, double? Height) VideoSize()
    {
        if (VideoSizeMode == VideoSizeMode.Fixed)
            return (VideoFixedWidth ?? -1, VideoFixedHeight ?? -1);

        if (VideoScalePercent == 100)
            return (0, 0);

        var scale = VideoScalePercent / 100d;
        if (scale < 1)
            return (scale, scale);

        var source = File?.MediaInfo?.Streams.OfType<VideoStreamInfoResponse>().FirstOrDefault();
        if (source is not { Width: > 0, Height: > 0 })
            return (0, 0);
        return (ScaledSide(source.Width * scale), ScaledSide(source.Height * scale));
    }

    private static int ScaledSide(double value)
    {
        var bounded = Math.Clamp(value, 2, TranscodeCatalog.MaxSize);
        return (int)Math.Round(bounded) & ~1;
    }

    private void LoadGeneratorRate(GeneratorSourceConfig generator)
    {
        if (generator.Quality is { } quality)
        {
            GeneratorRateMode = EncoderRateMode.Quality;
            GeneratorQuality = quality;
        }
        else if (generator.Bitrate is { } bitrate)
        {
            GeneratorRateMode = EncoderRateMode.ConstantBitrate;
            GeneratorBitrateKbps = Math.Max(1, UnitConversions.BitsPerSecondToKilobitsPerSecond(bitrate));
        }
        else
        {
            GeneratorRateMode = EncoderRateMode.Automatic;
        }
    }

    private void LoadTranscoding(TranscodingConfig? config)
    {
        _preservedFilters = config?.Filters?.Select(filter => filter.Clone()).ToList() ?? [];
        TranscodingEnabled = config is not null && (config.Video is not null || config.Audio is not null || config.Filters is { Count: > 0 });
        TranscodeVideo = config?.Video is not null;
        TranscodeAudio = config?.Audio is not null;
        if (config?.Video is { } video)
        {
            VideoCodec = video.Codec;
            var widthUnit = TranscodeCatalog.Unit(video.Width);
            var heightUnit = TranscodeCatalog.Unit(video.Height);
            if (widthUnit == SizeUnit.Scale || heightUnit == SizeUnit.Scale)
            {
                VideoSizeMode = VideoSizeMode.Scale;
                var scale = widthUnit == SizeUnit.Scale ? video.Width!.Value : video.Height!.Value;
                VideoScalePercent = TranscodeCatalog.ToPercent(scale);
                VideoFixedWidth = null;
                VideoFixedHeight = null;
            }
            else if (widthUnit == SizeUnit.Pixels || heightUnit == SizeUnit.Pixels || widthUnit == SizeUnit.Ratio || heightUnit == SizeUnit.Ratio)
            {
                VideoSizeMode = VideoSizeMode.Fixed;
                VideoScalePercent = 100;
                VideoFixedWidth = widthUnit == SizeUnit.Pixels ? (int)Math.Round(video.Width!.Value) : null;
                VideoFixedHeight = heightUnit == SizeUnit.Pixels ? (int)Math.Round(video.Height!.Value) : null;
            }
            else
            {
                VideoSizeMode = VideoSizeMode.Scale;
                VideoScalePercent = 100;
                VideoFixedWidth = null;
                VideoFixedHeight = null;
            }
            if (video.Quality is { } quality)
            {
                VideoRateMode = EncoderRateMode.Quality;
                VideoQuality = quality;
            }
            else if (video.Bitrate is { } bitrate)
            {
                VideoRateMode = EncoderRateMode.ConstantBitrate;
                VideoBitrateKbps = Math.Max(1, UnitConversions.BitsPerSecondToKilobitsPerSecond(bitrate));
            }
        }
        if (config?.Audio is { } audio)
        {
            AudioCodec = audio.Codec;
            AudioSampleRate = NormalizeSampleRate(audio.SampleRate);
            AudioChannels = audio.Channels;
            if (audio.Bitrate is { } bitrate)
                AudioBitrateKbps = Math.Max(1, UnitConversions.BitsPerSecondToKilobitsPerSecond(bitrate));
        }
    }

    private void ResetDraft()
    {
        ValidationError = null;
        FileError = null;
        FileSearch = "";
        StorageFiles = [];
        StorageTotal = 0;
        HasMoreFiles = false;
        CurrentStep = 0;
        SourceKind = null;
        File = null;
        FileThumbnail = null;
        IsLoadingThumbnail = false;
        ChannelPath = EditingPath ?? "";
        Enabled = true;
        GeneratorWidth = 640;
        GeneratorHeight = 480;
        GeneratorFps = 25;
        GeneratorPattern = FrameGeneratorType.Box;
        GeneratorCodec = CodecType.H264;
        GeneratorRateMode = EncoderRateMode.Automatic;
        GeneratorQuality = 55;
        GeneratorBitrateKbps = 4000;
        TranscodingEnabled = false;
        _preservedFilters = [];
        TranscodeVideo = false;
        TranscodeAudio = false;
        VideoCodec = CodecType.H264;
        VideoSizeMode = VideoSizeMode.Scale;
        VideoScalePercent = 100;
        VideoFixedWidth = null;
        VideoFixedHeight = null;
        VideoRateMode = EncoderRateMode.Automatic;
        VideoQuality = 55;
        VideoBitrateKbps = 4000;
        AudioCodec = CodecType.AAC;
        AudioSampleRate = SampleRate.Hz48000;
        AudioChannels = 2;
        AudioBitrateKbps = 128;
        _editedDevice = null;
        DeviceError = null;
        Cameras = [];
        Microphones = [];
        VideoDeviceId = null;
        AudioDeviceId = null;
    }

    private static string SuggestPath(string filename)
    {
        var name = Path.GetFileNameWithoutExtension(filename);
        var chars = name.Select(c => "/\\:*?\"<>|".Contains(c) || char.IsControl(c) ? '-' : c).ToArray();
        var path = new string(chars).Trim().Trim('.', '-');
        if (path.Length > 64)
            path = path[..64].Trim('.', '-');
        return string.IsNullOrWhiteSpace(path) ? "channel" : path;
    }
}
