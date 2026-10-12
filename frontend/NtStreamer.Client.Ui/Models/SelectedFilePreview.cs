using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NtStreamer.Client.Ui.Models;

/// <summary>Состояние превью выбранного файла.</summary>
public enum FilePreviewState
{
    /// <summary>Файл не выбран - панель ничего не показывает.</summary>
    None,

    /// <summary>Картинка запросана у сервера.</summary>
    Loading,

    /// <summary>Картинка есть.</summary>
    Ready,

    /// <summary>Картинки не будет: превью у файла нет либо декодирование не удалось. Штатное
    /// состояние, а не ошибка.</summary>
    Unavailable
}

/// <summary>
/// Превью файла, выбранного в шаге: одна картинка на выбор, а не на строку списка. Привязывается
/// разметкой, данных сервера не знает - запросами владеет <c>StoragePreviewService</c>.
/// </summary>
public sealed partial class SelectedFilePreview : ObservableObject
{
    /// <summary>Картинка выбранного файла; null - показывать нечего.</summary>
    [ObservableProperty]
    public partial IImage? Source { get; private set; }

    [ObservableProperty]
    public partial FilePreviewState State { get; private set; }

    /// <summary>Подпись, объясняющая отсутствие картинки.</summary>
    [ObservableProperty]
    public partial string? Caption { get; private set; }

    /// <summary>Есть что показать.</summary>
    public bool HasImage => Source is not null;

    /// <summary>Идёт запрос картинки.</summary>
    public bool IsLoading => State == FilePreviewState.Loading;

    /// <summary>Картинки не будет - вместо неё подпись.</summary>
    public bool IsUnavailable => State == FilePreviewState.Unavailable;

    partial void OnSourceChanged(IImage? value)
    {
        OnPropertyChanged(nameof(HasImage));
    }

    partial void OnStateChanged(FilePreviewState value)
    {
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsUnavailable));
    }

    /// <summary>Сбрасывает в «ничего не выбран».</summary>
    public void Clear()
    {
        Source = null;
        Caption = null;
        State = FilePreviewState.None;
    }

    /// <summary>Показывает картинку, ничего не спрашивая у сервера.</summary>
    public void Show(IImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        Source = image;
        Caption = null;
        State = FilePreviewState.Ready;
    }

    /// <summary>Начинает запрос: прежняя картинка остаётся на экране под индикатором - смена выбора
    /// не должна ронять панель в пустоту на время похода к серверу.</summary>
    public void BeginLoad()
    {
        Caption = null;
        State = FilePreviewState.Loading;
    }

    /// <summary>Картинки не будет; подпись объясняет почему, если есть что сказать.</summary>
    public void MarkUnavailable(string? reason = null)
    {
        Source = null;
        Caption = string.IsNullOrWhiteSpace(reason) ? "Превью нет" : $"Превью недоступно: {reason}";
        State = FilePreviewState.Unavailable;
    }
}
