using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Frontend.Themes;

public sealed partial class TouchResources : ResourceDictionary
{
    public TouchResources()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
