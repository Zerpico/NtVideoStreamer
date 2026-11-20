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
/// Одно предложение в списке типов источника. Каталог (<see cref="ISourceTypeCatalog"/>) определяет
/// порядок и подписи карточек; состав шагов от него не зависит - перекодирование показывает свой
/// черновик источника (<see cref="ISourceDraft.Transcode"/>).
/// </summary>
/// <param name="Type">Тип, записываемый в черновик.</param>
/// <param name="Title">Заголовок карточки.</param>
/// <param name="Description">Подпись в одну-две строки, объясняющая, когда выбирать.</param>
public sealed record SourceTypeOption(
    ChannelSourceType Type,
    string Title,
    string Description);

/// <summary>Справочник типов источника, поддерживаемых этим клиентом.</summary>
public interface ISourceTypeCatalog
{
    /// <summary>Доступные типы в порядке отображения.</summary>
    IReadOnlyList<SourceTypeOption> Options { get; }

    /// <summary>Предложение по типу; null для <see cref="ChannelSourceType.None"/>.</summary>
    SourceTypeOption? Find(ChannelSourceType type);
}
