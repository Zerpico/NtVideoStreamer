using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace NtStreamer.Client.Ui.Controls;

public sealed record PageViewFactory(Type ViewModelType, Func<Control> Create);

/// <summary>
/// Builds page views by explicit view model → view factories (no reflection).
/// Views are kept alive and reused by <see cref="PageHost"/>, so this template creates a new view every time.
/// </summary>
public sealed class PageViewTemplate(IEnumerable<PageViewFactory> factories) : IDataTemplate
{
    private readonly Dictionary<Type, Func<Control>> _views =
        factories.ToDictionary(f => f.ViewModelType, f => f.Create);

    public bool Match(object? data)
    {
        return data is not null && _views.ContainsKey(data.GetType());
    }

    public Control? Build(object? param)
    {
        return param is not null && _views.TryGetValue(param.GetType(), out Func<Control>? create) ? create() : null;
    }
}
