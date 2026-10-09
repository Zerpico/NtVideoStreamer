using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Helpers;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Storage;

/// <summary>Строка списка файлов хранилища с готовыми подписями; обновляется на месте из ответа.</summary>
/// <remarks>
/// Все подписи считаются один раз в <see cref="Update"/> и лежат в полях, а не пересчитываются в геттере:
/// список виртуализирован и читает строку при каждой прокрутке, а дорожки при таком раскладе
/// пересобирались бы в новый массив на каждое чтение привязки. Уведомление уходит только при реальной
/// смене значения, поэтому повторное обновление теми же данными привязки не будит.
/// </remarks>
public sealed partial class StorageFileItem : ObservableObject
{
    private UploadFileResponse _file = null!;

    private string _name = string.Empty;
    private string _sizeDisplay = string.Empty;
    private string _summary = string.Empty;
    private string _formatDisplay = string.Empty;
    private string _bitrateDisplay = string.Empty;
    private string _durationDisplay = string.Empty;
    private string _uploadDateDisplay = string.Empty;
    private long _length;
    private DateTime _uploadDate;
    private bool _hasMediaInfo;
    private IReadOnlyList<StorageStreamRow> _streams = [];

    public StorageFileItem(UploadFileResponse file)
    {
        ArgumentNullException.ThrowIfNull(file);
        Update(file);
    }

    /// <summary>Развёрнута ли карточка файла (деталями дорожек управляет страница).</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public UploadFileResponse File => _file;

    public Guid Id => _file.Id;

    public string Name => _name;

    /// <summary>Размер сохранённого файла в байтах; по нему же ищется повторная загрузка того же файла.</summary>
    public long Length => _length;

    public string SizeDisplay => _sizeDisplay;

    /// <summary>Краткое описание контейнера: формат · битрейт · длительность · кодеки.</summary>
    public string Summary => _summary;

    public string FormatDisplay => _formatDisplay;

    public string BitrateDisplay => _bitrateDisplay;

    public string DurationDisplay => _durationDisplay;

    public bool HasMediaInfo => _hasMediaInfo;

    /// <summary>
    /// Момент сохранения (UTC). По нему задаётся порядок списка: и на сервере (<c>upload_date DESC</c>
    /// в v2-странице), и при вставке локальных записей.
    /// </summary>
    public DateTime UploadDate => _uploadDate;

    public string UploadDateDisplay => _uploadDateDisplay;

    /// <summary>Дорожки контейнера для детального разворота; пересобираются только при смене состава.</summary>
    public IReadOnlyList<StorageStreamRow> Streams => _streams;

    private static MediaType MediaTypeOf(MediaStreamInfoResponse stream)
    {
        return stream switch
        {
            VideoStreamInfoResponse => MediaType.Video,
            AudioStreamInfoResponse => MediaType.Audio,
            _ => MediaType.None
        };
    }

    /// <summary>
    /// Переводит запись на свежий ответ хранилища, не меняя объекта: строки списка держатся за неё,
    /// и замена сбрасывала бы прокрутку и фокус. Уведомление - только на реально изменившиеся поля.
    /// </summary>
    public void Update(UploadFileResponse file)
    {
        ArgumentNullException.ThrowIfNull(file);

        bool idChanged = _file is null || _file.Id != file.Id;
        _file = file;

        SetProperty(ref _name, file.Filename, nameof(Name));
        SetProperty(ref _length, file.Length, nameof(Length));
        SetProperty(ref _uploadDate, file.UploadDate, nameof(UploadDate));
        SetProperty(ref _hasMediaInfo, file.MediaInfo is not null, nameof(HasMediaInfo));
        SetProperty(ref _sizeDisplay, FormatHelpers.FormatBytes(file.Length), nameof(SizeDisplay));
        SetProperty(ref _summary, FormatHelpers.FormatFileSummary(file), nameof(Summary));
        SetProperty(ref _formatDisplay,
            string.IsNullOrWhiteSpace(file.MediaInfo?.Format) ? "-" : file.MediaInfo!.Format, nameof(FormatDisplay));
        SetProperty(ref _bitrateDisplay,
            string.IsNullOrWhiteSpace(file.MediaInfo?.Bitrate) ? "-" : file.MediaInfo!.Bitrate, nameof(BitrateDisplay));
        SetProperty(ref _durationDisplay,
            FormatHelpers.FormatDuration(file.MediaInfo?.DurationMs ?? 0), nameof(DurationDisplay));
        SetProperty(ref _uploadDateDisplay, file.UploadDate.ToString("dd.MM.yyyy HH:mm"), nameof(UploadDateDisplay));

        UpdateStreams(file);

        // Идентификатор у записи неизменный - он и есть ключ списка; уведомление про него страховка
        // на тот случай, когда строку всё же перепутали с другой.
        if (idChanged)
        {
            OnPropertyChanged(nameof(Id));
        }
    }

    private void UpdateStreams(UploadFileResponse file)
    {
        IReadOnlyList<StorageStreamRow> next = BuildStreams(file);
        if (SameStreams(_streams, next))
        {
            return;
        }

        _streams = next;
        OnPropertyChanged(nameof(Streams));
    }

    private static IReadOnlyList<StorageStreamRow> BuildStreams(UploadFileResponse file)
    {
        IReadOnlyList<MediaStreamInfoResponse>? streams = file.MediaInfo?.Streams;
        if (streams is null || streams.Count == 0)
        {
            return [];
        }

        var rows = new StorageStreamRow[streams.Count];
        for (int i = 0; i < streams.Count; i++)
        {
            MediaStreamInfoResponse stream = streams[i];
            rows[i] = new StorageStreamRow(
                MediaTypeOf(stream),
                TypeLabel(stream),
                stream.Codec,
                Details(stream),
                FormatHelpers.FormatBitrate(stream.BitRate),
                FormatHelpers.FormatDuration(stream.DurationMs));
        }

        return rows;
    }

    /// <summary>Состав дорожек сравнивается по значениям: <see cref="StorageStreamRow"/> - запись,
    /// поэтому один и тот же файл даёт равные массивы и уведомление не уходит.</summary>
    private static bool SameStreams(IReadOnlyList<StorageStreamRow> left, IReadOnlyList<StorageStreamRow> right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            if (!left[i].Equals(right[i]))
            {
                return false;
            }
        }

        return true;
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
