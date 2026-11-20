using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Черновик канала: всё, что мастер собирает до отправки на сервер, и ничего кроме - ни шагов, ни
/// навигации, ни Avalonia. <see cref="BuildSourceConfig"/> отдаёт ровно тот контракт, что уходит на
/// <c>POST/PUT /channels</c>, <see cref="Seed"/> делает обратное преобразование, поэтому создание и
/// правка идут одними данными.
/// </summary>
/// <remarks>
/// Настройки источника принадлежат его типу, поэтому разложены по черновикам (<see cref="FileSource"/>,
/// <see cref="Generator"/>) и видны каналу только через <see cref="ISourceDraft"/>. Неактивный свой
/// значений не теряет - вернуться к другому типу можно; на сервер уходит активный.
/// </remarks>
public sealed partial class ChannelDraft : ObservableObject
{
    /// <summary>Имя канала в том виде, в каком оно сейчас на сервере; null - канал создаётся.</summary>
    [ObservableProperty]
    public partial string? OriginalPath { get; private set; }

    /// <summary>Имя канала; проверяется <see cref="ChannelPathValidator"/> и нормализуется при сборке.</summary>
    [ObservableProperty]
    public partial string? Path { get; set; }

    /// <summary>Запускать ли канал сразу после создания (снимается, когда источник заведомо не поднимется).</summary>
    [ObservableProperty]
    public partial bool Enabled { get; set; } = true;

    /// <summary>Выбранный тип источника; <see cref="ChannelSourceType.None"/> - первый шаг ещё не пройден.</summary>
    [ObservableProperty]
    public partial ChannelSourceType Type { get; set; }

    /// <summary>Настройки источника-файла вместе с его перекодированием.</summary>
    public FileSourceDraft FileSource { get; } = new();

    /// <summary>Настройки тестового генератора.</summary>
    public GeneratorDraft Generator { get; } = new();

    /// <summary>Новый канал, а не правка существующего.</summary>
    public bool IsNew => OriginalPath is null;

    /// <summary>Пользователь что-то ввёл или выбрал: по этому признаку мастер спрашивает выход.
    /// Правка канала - всегда нет: до отправки на сервер там терять нечего.</summary>
    public bool IsDirty => IsNew && (Source is not null || !string.IsNullOrWhiteSpace(Path));

    /// <summary>Черновик активного источника; null - тип ещё не выбран. Единственное место в узле,
    /// где тип знает свои настройки: дальше всё ходит через <see cref="ISourceDraft"/>.</summary>
    public ISourceDraft? Source => Type switch
    {
        ChannelSourceType.File => FileSource,
        ChannelSourceType.Generator => Generator,
        _ => null
    };

    /// <summary>Выбирает активный тип источника, сохраняя настройки остальных черновиков.</summary>
    public void SetType(ChannelSourceType type)
    {
        if (type == Type)
        {
            return;
        }

        Type = type;
    }

    /// <summary>Подставляет имя канала из данных выбранного источника, если пользователь своё ещё не
    /// ввёл. True - предложение подставлено.</summary>
    public bool SuggestPath()
    {
        if (!IsNew || !string.IsNullOrWhiteSpace(Path))
        {
            return false;
        }

        string? suggested = Source?.SuggestPath();
        if (string.IsNullOrEmpty(suggested))
        {
            return false;
        }

        Path = suggested;
        return true;
    }

    /// <summary>Собирает контракт для <c>POST /channels</c> (или тела <c>PUT</c> при правке).
    /// <paramref name="support"/> решает, во что сложить намерение перекодирования под версию сервера;
    /// по умолчанию - самый новый, он понимает всё.</summary>
    /// <exception cref="InvalidOperationException">Источник ещё не выбран или его данных не хватает.</exception>
    public SourceConfig BuildSourceConfig(ServerTranscodeSupport? support = null)
    {
        // В правке путь неизменяем: даже программное изменение черновика не переименует канал.
        string path = OriginalPath ?? ChannelPathValidator.Normalize(Path);

        // Без явной версии считаем сервер новейшим: пустой default молча урезал бы настройку.
        return Source?.BuildConfig(path, Enabled, support ?? ServerTranscodeSupport.Full)
               ?? throw new InvalidOperationException("Тип источника не выбран.");
    }

    /// <summary>Объявляет черновик правкой канала с этим путём - до <see cref="Seed"/>, как только
    /// страница получила параметр маршрута. С этого момента <see cref="IsNew"/> - ложь.</summary>
    public void BeginEdit(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        OriginalPath = path;
    }

    /// <summary>Наполняет черновик из существующего канала. Снимок файла догружается отдельно: конфиг
    /// держит только идентификатор, а имя и дорожки нужны для отображения.</summary>
    /// <exception cref="ArgumentException">Конфиг неизвестного типа - черновика под него нет.</exception>
    public void Seed(SourceConfig source, UploadFileResponse? storageFile = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        Type = SourceTypeCatalog.TypeFrom(source);
        ISourceDraft? draft = Source
                              ?? throw new ArgumentException($"Неизвестный тип источника: {source.GetType().Name}",
                                  nameof(source));

        OriginalPath = ChannelPathValidator.Normalize(source.Path);
        Path = OriginalPath;
        Enabled = source.Enabled;

        // Сначала все черновики уходят в дефолт, и только потом наполняется активный: в конфиге
        // чужих настроек нет, и показывать их после смены типа нечем.
        FileSource.ResetToDefaults();
        Generator.ResetToDefaults();
        draft.LoadFrom(source, storageFile);
    }
}
