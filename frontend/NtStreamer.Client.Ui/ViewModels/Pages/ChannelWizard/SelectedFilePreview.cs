using System;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NtStreamer.Client.Ui.ViewModels.Pages.ChannelWizard;

/// <summary>Состояние превью выбранного файла.</summary>
public enum FilePreviewState
{
    /// <summary>Файл не выбран - панель ничего не показывает.</summary>
    None,

    /// <summary>Картинка запросана у сервера.</summary>
    Loading,

    /// <summary>Картинка есть.</summary>
    Ready,

    /// <summary>
    /// Картинки не будет: у файла нет превью (404) либо запрос/декодирование не удались. Штатное
    /// состояние, а не ошибка - без картинки шаг работает как работал.
    /// </summary>
    Unavailable
}

/// <summary>
/// Превью того файла, который выбран в шаге: одна картинка на выбор, а не на строку списка.
/// </summary>
/// <remarks>
/// Живёт на стороне UI, потому что держит <see cref="IImage"/> - тип представления; списку файлов
/// в Client.Core про него ничего знать не нужно. Состояний достаточно, чтобы вью-модель шага решала,
/// запрашивать ли картинку, а XAML - что и когда показывать.
/// </remarks>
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

    /// <summary>Выбора нет - панель скрыта целиком.</summary>
    public bool IsEmpty => State == FilePreviewState.None;

    partial void OnSourceChanged(IImage? value) => OnPropertyChanged(nameof(HasImage));

    partial void OnStateChanged(FilePreviewState value)
    {
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsUnavailable));
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Сбрасывает в «ничего не выбран»: панель уходит из виду, картинка забывается.</summary>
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

    /// <summary>
    /// Начинает запрос: предыдущая картинка остаётся на экране, сверху ложится индикатор. Смена выбора
    /// не должна ронять панель в пустоту на время кругового похода к серверу.
    /// </summary>
    public void BeginLoad()
    {
        Caption = null;
        State = FilePreviewState.Loading;
    }

    /// <summary>Картинки не будет. Подпись объясняет почему, если есть что сказать.</summary>
    public void MarkUnavailable(string? reason = null)
    {
        Source = null;
        Caption = string.IsNullOrWhiteSpace(reason) ? "Превью нет" : $"Превью недоступно: {reason}";
        State = FilePreviewState.Unavailable;
    }
}
