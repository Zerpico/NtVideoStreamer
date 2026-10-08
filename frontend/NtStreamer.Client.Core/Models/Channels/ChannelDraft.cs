using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.Client.Core.Models.Storage;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Черновик канала: всё, что мастер собирает до отправки на сервер, и ничего кроме - ни шагов, ни
/// навигации, ни Avalonia. <see cref="BuildSourceConfig"/> возвращает ровно тот контракт, который уходит
/// на <c>POST/PUT /channels</c>, а <see cref="Seed"/> делает обратное преобразование для режима правки,
/// поэтому создать и изменить канал можно одними и теми же данными.
/// </summary>
public sealed partial class ChannelDraft : ObservableObject
{
    /// <summary>Имя канала в том виде, в каком оно сейчас на сервере; null - канал создаётся.</summary>
    [ObservableProperty]
    public partial string? OriginalPath { get; private set; }

    /// <summary>Имя канала; проверяется <see cref="ChannelPathValidator"/> и нормализуется при сборке конфига.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRenaming))]
    public partial string? Path { get; set; }

    /// <summary>Запускать ли канал сразу после создания (снимается, когда источник заведомо не поднимется).</summary>
    [ObservableProperty]
    public partial bool Enabled { get; set; } = true;

    /// <summary>Выбранный тип источника; <see cref="ChannelSourceType.None"/> - первый шаг ещё не пройден.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSource))]
    public partial ChannelSourceType Type { get; set; }

    /// <summary>Выбранный файл хранилища; обязателен при <see cref="ChannelSourceType.File"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSource))]
    [NotifyPropertyChangedFor(nameof(FileSnapshot))]
    public partial StorageFileItem? File { get; set; }

    /// <summary>Параметры генератора (шаг показывается только при <see cref="ChannelSourceType.Generator"/>).</summary>
    public GeneratorDraft Generator { get; } = new();

    /// <summary>Параметры перекодирования (только для файла).</summary>
    public TranscodeDraft Transcode { get; } = new();

    /// <summary>Достаточно ли данных, чтобы отправить канал на сервер.</summary>
    public bool HasSource => Type switch
    {
        ChannelSourceType.File => File is not null,
        ChannelSourceType.Generator => true,
        _ => false
    };

    /// <summary>Новый канал, а не правка существующего.</summary>
    public bool IsNew => OriginalPath is null;

    /// <summary>
    /// Пользователь что-то ввёл или выбрал: по этому признаку мастер решает, спрашивать ли подтверждение
    /// при выходе («потерять черновик?»). Пустой черновик выходит без диалога. Правка существующего
    /// канала всегда выходит без спроса - до отправки на сервер там терять нечего.
    /// </summary>
    public bool IsDirty => IsNew && (Type != ChannelSourceType.None
                                     || !string.IsNullOrWhiteSpace(Path)
                                     || File is not null
                                     || Transcode.Enabled);

    /// <summary>
    /// Меняется ли имя: такой правкой сервер перезапускает канал (detach + attach), и подписчики
    /// на старом пути теряют связь.
    /// </summary>
    public bool IsRenaming => OriginalPath is not null
        && !string.Equals(ChannelPathValidator.Normalize(Path), OriginalPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>Снимок файла из ответа хранилища - источник дорожек для подсказок и таблицы просмотра.</summary>
    public UploadFileResponse? FileSnapshot => File?.File;

    /// <summary>
    /// Выбирает тип источника. При уходе с файла перекодирование сбрасывается: в
    /// <see cref="GeneratorSourceConfig"/> ему нет места, и оставлять некуда - иначе оно молча
    /// пропало бы при сохранении.
    /// </summary>
    public void SetType(ChannelSourceType type)
    {
        if (type == Type)
        {
            return;
        }

        Type = type;

        if (type != ChannelSourceType.File)
        {
            Transcode.Reset();
        }
    }

    /// <summary>
    /// Подставляет имя канала из имени выбранного файла - если пользователь своё ещё не ввёл.
    /// </summary>
    /// <returns>True, когда предложение подставлено.</returns>
    public bool SuggestPathFromFile()
    {
        if (!string.IsNullOrWhiteSpace(Path) || File is null)
        {
            return false;
        }

        string suggested = ChannelPathValidator.Suggest(File.Name);
        if (suggested.Length == 0)
        {
            return false;
        }

        Path = suggested;
        return true;
    }

    /// <summary>Собирает контракт для <c>POST /channels</c> (или тела <c>PUT</c> при правке).</summary>
    /// <exception cref="InvalidOperationException">Источник ещё не выбран.</exception>
    public SourceConfig BuildSourceConfig()
    {
        string path = ChannelPathValidator.Normalize(Path);

        switch (Type)
        {
            case ChannelSourceType.File:
                if (File is null)
                {
                    throw new InvalidOperationException("Файл источника не выбран.");
                }

                return new FileSourceConfig
                {
                    Path = path,
                    Enabled = Enabled,
                    StorageFileId = File.Id,
                    Transcoding = Transcode.Build()
                };

            case ChannelSourceType.Generator:
                var generator = new GeneratorSourceConfig { Path = path, Enabled = Enabled };
                Generator.Apply(generator);
                return generator;

            default:
                throw new InvalidOperationException("Тип источника не выбран.");
        }
    }

    /// <summary>
    /// Наполняет черновик из существующего канала. Дорожки файла передаются отдельно
    /// (<see cref="UploadFileResponse"/> из <c>GET /storage/files/{id}</c>): конфиг хранит только
    /// идентификатор, а имя и параметры нужны и для отображения, и для подсказок перекодирования.
    /// </summary>
    public void Seed(SourceConfig source, UploadFileResponse? storageFile = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        OriginalPath = ChannelPathValidator.Normalize(source.Path);
        Path = source.Path;
        Enabled = source.Enabled;

        switch (source)
        {
            case FileSourceConfig file:
                Type = ChannelSourceType.File;
                Generator.Reset();
                File = storageFile is null ? null : new StorageFileItem(storageFile);
                Transcode.Load(file.Transcoding);
                break;

            case GeneratorSourceConfig generator:
                Type = ChannelSourceType.Generator;
                File = null;
                Transcode.Reset();
                Generator.Load(generator);
                break;

            default:
                throw new ArgumentException($"Неизвестный тип источника: {source.GetType().Name}", nameof(source));
        }
    }

    /// <summary>Обнуляет черновик до состояния «создаём новый канал».</summary>
    public void Reset()
    {
        OriginalPath = null;
        Path = null;
        Enabled = true;
        Type = ChannelSourceType.None;
        File = null;
        Generator.Reset();
        Transcode.Reset();
    }

    /// <summary>
    /// Проверка, что источник выбран целиком: тип выбран, файл под ним не удалён. Параметры
    /// генератора и перекодирования проверяют собственные шаги (<see cref="GeneratorDraft.Validate"/>,
    /// <see cref="TranscodeDraft.Validate"/>).
    /// </summary>
    /// <returns>Сообщение об ошибке или null.</returns>
    public string? ValidateSource()
    {
        return Type switch
        {
            ChannelSourceType.None => "Выберите тип источника.",
            ChannelSourceType.File => File is null ? "Выберите файл из медиахранилища." : null,
            _ => null
        };
    }
}
