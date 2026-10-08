using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Storage;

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

    /// <summary>Размер сохранённого файла в байтах; по нему же ищется повторная загрузка того же файла.</summary>
    public long Length => _file.Length;

    public string SizeDisplay => FormatHelpers.FormatBytes(_file.Length);

    /// <summary>Краткое описание контейнера: формат · битрейт · длительность · кодеки.</summary>
    public string Summary => FormatHelpers.FormatFileSummary(_file);

    public string FormatDisplay => string.IsNullOrWhiteSpace(_file.MediaInfo?.Format) ? "-" : _file.MediaInfo!.Format;

    public string BitrateDisplay => string.IsNullOrWhiteSpace(_file.MediaInfo?.Bitrate) ? "-" : _file.MediaInfo.Bitrate;

    public string DurationDisplay => FormatHelpers.FormatDuration(_file.MediaInfo?.DurationMs ?? 0);

    public bool HasMediaInfo => _file.MediaInfo is not null;

    /// <summary>Момент сохранения (UTC). Порядок списка файлов задаётся именно им - сервер отдаёт записи без сортировки.</summary>
    public DateTime UploadDate => _file.UploadDate;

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
        OnPropertyChanged(nameof(Length));
        OnPropertyChanged(nameof(SizeDisplay));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(FormatDisplay));
        OnPropertyChanged(nameof(BitrateDisplay));
        OnPropertyChanged(nameof(DurationDisplay));
        OnPropertyChanged(nameof(HasMediaInfo));
        OnPropertyChanged(nameof(UploadDate));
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
