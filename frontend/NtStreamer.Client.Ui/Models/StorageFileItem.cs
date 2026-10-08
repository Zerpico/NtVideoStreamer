using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Ui.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Ui.Models;

/// <summary>Строка списка файлов хранилища с готовыми подписями; обновляется на месте из ответа.</summary>
public sealed partial class StorageFileItem : ObservableObject
{
    private UploadFileResponse _file = null!;

    public StorageFileItem(UploadFileResponse file)
    {
        Update(file);
    }

    /// <summary>Развёрнута ли карточка файла (деталями дорожек управляет страница).</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public UploadFileResponse File => _file;

    public Guid Id => _file.Id;

    public string Name => _file.Filename;

    public string SizeDisplay => FormatHelpers.FormatBytes(_file.Length);

    public string MimeType => string.IsNullOrWhiteSpace(_file.MimeType) ? "-" : _file.MimeType;

    /// <summary>Краткое описание контейнера: формат · битрейт · длительность · кодеки.</summary>
    public string Summary => FormatHelpers.FormatFileSummary(_file);

    public string FormatDisplay => string.IsNullOrWhiteSpace(_file.MediaInfo?.Format) ? "—" : _file.MediaInfo!.Format;

    public string BitrateDisplay => string.IsNullOrWhiteSpace(_file.MediaInfo?.Bitrate) ? "-" : _file.MediaInfo.Bitrate;

    public string DurationDisplay => FormatHelpers.FormatDuration(_file.MediaInfo?.DurationMs ?? 0);

    public bool HasMediaInfo => _file.MediaInfo is not null;

    public string UploadDateDisplay => _file.UploadDate.ToString("dd.MM.yyyy HH:mm");

    /// <summary>Дорожки контейнера для детального разворота.</summary>
    public IReadOnlyList<StorageStreamRow> Streams => _file.MediaInfo?.Streams
        .Select(s => new StorageStreamRow(
            MediaTypeOf(s),
            TypeLabel(s),
            s.Codec,
            Details(s),
            FormatHelpers.FormatBitrate(s.BitRate),
            FormatHelpers.FormatDuration(s.DurationMs)))
        .ToArray() ?? [];

    private static MediaType MediaTypeOf(MediaStreamInfoResponse stream)
    {
        return stream switch
        {
            VideoStreamInfoResponse => MediaType.Video,
            AudioStreamInfoResponse => MediaType.Audio,
            _ => MediaType.None
        };
    }

    public void Update(UploadFileResponse file)
    {
        _file = file;
        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(SizeDisplay));
        OnPropertyChanged(nameof(MimeType));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(FormatDisplay));
        OnPropertyChanged(nameof(BitrateDisplay));
        OnPropertyChanged(nameof(DurationDisplay));
        OnPropertyChanged(nameof(HasMediaInfo));
        OnPropertyChanged(nameof(UploadDateDisplay));
        OnPropertyChanged(nameof(Streams));
    }

    private static string TypeLabel(MediaStreamInfoResponse stream)
    {
        return stream switch
        {
            VideoStreamInfoResponse => "Видео",
            AudioStreamInfoResponse => "Аудио",
            _ => "Дорожка"
        };
    }

    private static string Details(MediaStreamInfoResponse stream)
    {
        return stream switch
        {
            VideoStreamInfoResponse v => FormatHelpers.FormatVideoDetails(v.Width, v.Height, v.Fps),
            AudioStreamInfoResponse a => FormatHelpers.FormatAudioDetails(a.SampleRate, a.Channels),
            _ => ""
        };
    }
}
