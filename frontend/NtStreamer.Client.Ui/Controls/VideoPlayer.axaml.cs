using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Ui.Abstractions;
using NtStreamer.Client.Core.Models.Playback;
using NtStreamer.Client.Core.Services;
using NtStreamer.Client.Ui.Services;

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

    public static readonly StyledProperty<PlaybackPlan?> SourceProperty =
        AvaloniaProperty.Register<VideoPlayer, PlaybackPlan?>(nameof(Source));

    /// <summary>Текст заглушки, когда источника нет (канал выключен/удалён).</summary>
    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<VideoPlayer, string>(nameof(PlaceholderText), "Поток недоступен");

    /// <summary>Shared shell state: the player consumes the system back request while fullscreen.</summary>
    public static readonly StyledProperty<ShellOverlayState?> ShellOverlayStateProperty =
        AvaloniaProperty.Register<VideoPlayer, ShellOverlayState?>(nameof(ShellOverlayState));

    private IPlayerSession? _session;
    private OverlayLayer? _overlay;
    private ShellOverlayState? _shellState;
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

    public PlaybackPlan? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public string PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public ShellOverlayState? ShellOverlayState
    {
        get => GetValue(ShellOverlayStateProperty);
        set => SetValue(ShellOverlayStateProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        SubscribeShellState(ShellOverlayState);
        UpdateSession();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        SubscribeShellState(null);
        ExitFullscreenHost();
        DisposeSession();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == FactoryProperty || change.Property == SourceProperty)
            UpdateSession();
        else if (change.Property == ShellOverlayStateProperty)
            SubscribeShellState(change.GetNewValue<ShellOverlayState?>());
    }

    private void UpdateSession()
    {
        if (!_attached)
            return;

        DisposeSession();

        if (Factory is not { } factory || Source is not { } plan || plan.IsEmpty)
        {
            Placeholder.IsVisible = true;
            return;
        }

        var session = factory.Create(plan);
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

    private void SubscribeShellState(ShellOverlayState? state)
    {
        if (_shellState == state)
            return;

        if (_shellState is not null)
            _shellState.BackRequested -= OnShellBackRequested;

        _shellState = state;

        if (_shellState is not null)
            _shellState.BackRequested += OnShellBackRequested;
    }

    /// <summary>
    /// System back while fullscreen exits fullscreen instead of leaving the page. Only platforms whose
    /// fullscreen is hosted by this control are handled here (browser fullscreen is the browser's own).
    /// </summary>
    private void OnShellBackRequested(object? sender, ShellBackRequest e)
    {
        if (_session is { IsFullscreen: true, UsesPlatformFullscreen: false })
        {
            _session.ToggleFullscreen();
            e.Handled = true;
        }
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
