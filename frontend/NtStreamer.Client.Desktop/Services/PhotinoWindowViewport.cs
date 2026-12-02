using NtStreamer.Client.Shared.Services;
using Photino.NET;

namespace NtStreamer.Client.Desktop.Services;

/// <summary>
/// Ширина окна Desktop-клиента из нативного события Photino: JS interop для слежения
/// за размером окна не используется.
/// </summary>
public sealed class PhotinoWindowViewport : IWindowViewport
{
    public int Width { get; private set; } = 1280;

    public event Action<int>? WidthChanged;

    public ValueTask StartAsync() => ValueTask.CompletedTask;

    public void Attach(PhotinoWindow window)
    {
        Width = window.Width;
        window.SizeChanged += OnWindowSizeChanged;
    }

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs args)
    {
        Width = args.Width;
        WidthChanged?.Invoke(args.Width);
    }
}
