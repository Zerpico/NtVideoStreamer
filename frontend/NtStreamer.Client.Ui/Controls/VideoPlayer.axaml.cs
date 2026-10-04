using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Ui.Models;

namespace NtStreamer.Client.Ui.Controls;

/// <summary>
/// Channel player: creates the platform session through <see cref="Factory"/> and puts its video
/// surface into the content. The session is created when the control enters the tree and closed when
/// it leaves or <see cref="Source"/> changes. The control bar is owned by the platform. Unless the
/// platform handles fullscreen itself (<see cref="IPlayerSession.UsesPlatformFullscreen"/>), the
/// movable "Stage" is re-hosted in the TopLevel overlay and stretched to the window on fullscreen.
/// </summary>
public partial class VideoPlayer : UserControl
{
    public static readonly StyledProperty<IPlayerFactory?> FactoryProperty =
        AvaloniaProperty.Register<VideoPlayer, IPlayerFactory?>(nameof(Factory));

    public static readonly StyledProperty<PlayerSource?> SourceProperty =
        AvaloniaProperty.Register<VideoPlayer, PlayerSource?>(nameof(Source));

    /// <summary>Текст заглушки, когда источника нет (канал выключен/удалён).</summary>
    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<VideoPlayer, string>(nameof(PlaceholderText), "Поток недоступен");

    private IPlayerSession? _session;
    private OverlayLayer? _overlay;
    private bool _fullscreenHosted;
    private bool _attached;

    public VideoPlayer()
    {
        InitializeComponent();
    }

    public IPlayerFactory? Factory
    {
        get => GetValue(FactoryProperty);
        set => SetValue(FactoryProperty, value);
    }

    public PlayerSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public string PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        UpdateSession();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        ExitFullscreenHost();
        DisposeSession();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == FactoryProperty || change.Property == SourceProperty)
            UpdateSession();
    }

    private void UpdateSession()
    {
        if (!_attached)
            return;

        DisposeSession();

        if (Factory is not { } factory || Source is not { } source)
        {
            Placeholder.IsVisible = true;
            return;
        }

        var session = factory.Create(source);
        _session = session;
        SurfaceHost.Content = session.View;
        Placeholder.IsVisible = false;

        session.PropertyChanged += OnSessionPropertyChanged;
        session.Play();
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IPlayerSession.IsFullscreen))
            UpdateFullscreenHost();
    }

    private void DisposeSession()
    {
        if (_session is null)
            return;

        ExitFullscreenHost();

        _session.PropertyChanged -= OnSessionPropertyChanged;
        _session.Close();
        _session = null;

        SurfaceHost.Content = null;
    }

    private void UpdateFullscreenHost()
    {
        // The platform owns the fullscreen presentation (browser HTML fullscreen).
        if (_session?.UsesPlatformFullscreen != false)
            return;

        var fullscreen = _session.IsFullscreen;
        if (fullscreen == _fullscreenHosted)
            return;

        if (!fullscreen)
        {
            ExitFullscreenHost();
            return;
        }

        var overlay = OverlayLayer.GetOverlayLayer(this);
        if (overlay is null)
            return;

        // Detach Stage from this control, then host it in the full-window overlay.
        Content = null;
        Stage.Background = Brushes.Black;
        Stage.HorizontalAlignment = HorizontalAlignment.Stretch;
        Stage.VerticalAlignment = VerticalAlignment.Stretch;
        overlay.Children.Add(Stage);
        overlay.LayoutUpdated += OnOverlayLayoutUpdated;
        _overlay = overlay;
        _fullscreenHosted = true;
        UpdateStageSize();
    }

    private void ExitFullscreenHost()
    {
        if (_overlay is null)
            return;

        _overlay.LayoutUpdated -= OnOverlayLayoutUpdated;
        _overlay.Children.Remove(Stage);
        _overlay = null;
        _fullscreenHosted = false;

        Stage.Width = double.NaN;
        Stage.Height = double.NaN;
        Stage.ClearValue(Border.BackgroundProperty);
        Content = Stage;
    }

    private void OnOverlayLayoutUpdated(object? sender, EventArgs e) => UpdateStageSize();

    private void UpdateStageSize()
    {
        if (_overlay is null)
            return;

        var size = _overlay.Bounds.Size;
        if (size.Width > 0)
            Stage.Width = size.Width;
        if (size.Height > 0)
            Stage.Height = size.Height;
    }
}
