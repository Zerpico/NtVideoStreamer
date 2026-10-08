using Avalonia.Controls;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Ui.Controls;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Ui.Services;

/// <summary>
/// Плеер по умолчанию для платформ без реализации (Desktop, iOS). Не поддерживает ни одного
/// транспорта, поэтому <see cref="IPlayerFactory.Select"/> всегда возвращает null, а страница
/// канала показывает заглушку. Регистрируется в <c>AddUiServices</c> через TryAdd; head-проект
/// с настоящим плеером перекрывает её своей регистрацией.
/// </summary>
internal sealed class StubPlayerFactory(IUiDispatcher dispatcher) : IPlayerFactory
{
    private static readonly IReadOnlySet<StreamTransport> NoTransports = new HashSet<StreamTransport>();

    public IReadOnlySet<StreamTransport> SupportedTransports => NoTransports;

    public PlayerSource? Select(IEnumerable<PlayerSource> candidates)
    {
        return null;
    }

    public IPlayerSession Create(PlayerSource source)
    {
        return new StubPlayerSession(dispatcher);
    }
}

/// <summary>Сессия заглушки: чёрная поверхность и сообщение об ошибке.</summary>
internal sealed class StubPlayerSession(IUiDispatcher dispatcher) : PlayerSessionBase(dispatcher)
{
    protected override Control CreateView()
    {
        return new Panel();
    }

    protected override void OnPlay()
    {
        ReportError("Плеер не реализован на этой платформе");
    }

    protected override void OnPause()
    {
    }

    protected override void OnReconnect()
    {
    }
}
