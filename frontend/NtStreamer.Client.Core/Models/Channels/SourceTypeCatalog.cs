using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Единственный каталог типов источника. Новый тип (RTSP, IP-камера) добавляется сюда и в
/// <see cref="TypeFrom"/> - мастер подхватит его сам, потому что состав шагов строится по черновику
/// источника, а не по флагу в каталоге.
/// </summary>
public sealed class SourceTypeCatalog : ISourceTypeCatalog
{
    private readonly SourceTypeOption[] _options =
    [
        new(ChannelSourceType.File,
            "Файл из хранилища",
            "Стрим готового видеофайла: можно взять из медиахранилища или загрузить новый."),
        new(ChannelSourceType.Generator,
            "Тестовый генератор",
            "Синтетический паттерн с сервера - для проверки плееров и подписчиков без исходников.")
    ];

    public IReadOnlyList<SourceTypeOption> Options => _options;

    public SourceTypeOption? Find(ChannelSourceType type)
    {
        return _options.FirstOrDefault(o => o.Type == type);
    }

    /// <summary>Тип источника по его конфигу; <see cref="ChannelSourceType.None"/> для неизвестного.</summary>
    public static ChannelSourceType TypeFrom(SourceConfig? source)
    {
        return source switch
        {
            FileSourceConfig => ChannelSourceType.File,
            GeneratorSourceConfig => ChannelSourceType.Generator,
            _ => ChannelSourceType.None
        };
    }
}
