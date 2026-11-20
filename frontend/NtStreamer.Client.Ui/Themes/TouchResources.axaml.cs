using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace NtStreamer.Client.Ui.Themes;

public sealed partial class TouchResources : ResourceDictionary
{
    public TouchResources()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
