using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Настройки одного типа источника. Черновик канала про конкретный тип знает только этот договор
/// (<see cref="ChannelDraft.Source"/>), поэтому новый источник - свой черновик, запись в
/// <see cref="ISourceTypeCatalog"/> и кейс в шаге, без правок по всему узлу. Базового класса нет:
/// общих полей у источников нет, путь и включение принадлежат каналу.
/// </summary>
public interface ISourceDraft
{
    /// <summary> Перекодирование этого источника </summary>
    TranscodeDraft? Transcode { get; }

    /// <summary>Сообщение об ошибке настроек или null. Межполевые правила, которым тесно в атрибуте
    /// одного поля, - здесь; шаг источника проверяет себя этим же методом.</summary>
    string? Validate();

    /// <summary>Контракт источника для отправки. Общие поля - путь и включение - заполняет вызывающий:
    /// они про канал, а не про источник. <paramref name="support"/> решает, во что сложить намерение
    /// перекодирования под версию сервера; источник без transcode его игнорирует.</summary>
    /// <exception cref="InvalidOperationException">Данных не хватает, собирать нечего.</exception>
    SourceConfig BuildConfig(string path, bool enabled, ServerTranscodeSupport support);

    /// <summary>Разворачивает конфиг канала в черновик - обратное к <see cref="BuildConfig"/>.
    /// Снимок файла догружается отдельно: конфиг держит только идентификатор.</summary>
    /// <exception cref="ArgumentException">Конфиг другого типа - полей для него нет.</exception>
    void LoadFrom(SourceConfig source, UploadFileResponse? storageFile);

    /// <summary>Возвращает настройки к серверным значениям по умолчанию.</summary>
    void ResetToDefaults();

    /// <summary>Имя канала, которое источник подсказывает при создании; null - предложения нет.</summary>
    string? SuggestPath();
}
