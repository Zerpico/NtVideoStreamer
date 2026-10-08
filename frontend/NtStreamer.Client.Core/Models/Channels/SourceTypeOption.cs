using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Тип источника канала глазами мастера: то, что выбирается на первом шаге.
/// Значения соответствуют наследникам <see cref="SourceConfig"/>, <see cref="None"/> - ещё не выбрано.
/// </summary>
public enum ChannelSourceType
{
    None = 0,
    File = 1,
    Generator = 2
}

/// <summary>
/// Одно предложение в списке типов источника. Каталог (<see cref="ISourceTypeCatalog"/>) определяет не
/// только подписи, но и состав шагов мастера: у источника без перекодирования шаг настроек кодеков
/// просто не показывается.
/// </summary>
/// <param name="Type">Тип, записываемый в черновик.</param>
/// <param name="Title">Заголовок карточки.</param>
/// <param name="Description">Подпись в одну-две строки, объясняющая, когда выбирать.</param>
/// <param name="HasTranscodingStep">Нужен ли шаг перекодирования (у генератора своего кодека хватает).</param>
public sealed record SourceTypeOption(
    ChannelSourceType Type,
    string Title,
    string Description,
    bool HasTranscodingStep);

/// <summary>Справочник типов источника, поддерживаемых этим клиентом.</summary>
public interface ISourceTypeCatalog
{
    /// <summary>Доступные типы в порядке отображения.</summary>
    IReadOnlyList<SourceTypeOption> Options { get; }

    /// <summary>Предложение по типу; null для <see cref="ChannelSourceType.None"/>.</summary>
    SourceTypeOption? Find(ChannelSourceType type);

    /// <summary>Нужен ли источнику этого типа шаг перекодирования.</summary>
    bool HasTranscodingStep(ChannelSourceType type);
}
