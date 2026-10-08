using Avalonia;
using Avalonia.Controls;
using NtStreamer.Client.Core.Abstractions;
using NtStreamer.Client.Core.Models;
using NtStreamer.Client.Ui.Themes;

namespace NtStreamer.Client.Ui.Services;

/// <summary>
/// Current <see cref="InteractionMode"/>: the platform hint at startup, then the actual input (see <see cref="InteractionInputTracker"/>),
/// unless the user has chosen a mode (<see cref="Override"/>).
/// In touch mode the app resources get <see cref="TouchResources"/> and the tracked roots get the "touch" style class.
/// </summary>
/// <remarks>
/// Some FluentAvalonia resources (pane toggle button size) are used as StaticResource in its templates,
/// so they follow only the mode applied in <see cref="Initialize"/>; everything else follows the mode at runtime.
/// </remarks>
public sealed class InteractionModeService
{
    public const string TouchClass = "touch";

    private readonly List<Control> _roots = [];
    private Application? _app;
    private TouchResources? _touchResources;
    private InteractionMode _detected;

    public InteractionModeService(IInteractionHints hints)
    {
        _detected = hints.InitialMode;
        hints.ModeChanged += (_, mode) => SetDetected(mode);
    }

    public InteractionMode Mode => Override ?? _detected;

    /// <summary>Mode chosen by the user; null follows the detected mode.</summary>
    public InteractionMode? Override
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            InteractionMode previous = Mode;
            field = value;
            OnModeChanged(previous);
        }
    }

    public event EventHandler? ModeChanged;

    /// <summary>Applies the initial mode to the app resources. Call before any view is created.</summary>
    public void Initialize(Application app)
    {
        _app = app;
        Apply();
    }

    /// <summary>Tracks the input of a root view (main window or main view) and keeps its "touch" class up to date.</summary>
    public T Track<T>(T root)
        where T : Control
    {
        _ = new InteractionInputTracker(root, () => _detected, SetDetected);

        _roots.Add(root);
        root.Classes.Set(TouchClass, Mode == InteractionMode.Touch);

        // Android may create a new main view for a new activity; the old one must not be kept.
        root.DetachedFromVisualTree += (_, _) => _roots.Remove(root);
        root.AttachedToVisualTree += (_, _) =>
        {
            if (!_roots.Contains(root))
            {
                _roots.Add(root);
            }

            root.Classes.Set(TouchClass, Mode == InteractionMode.Touch);
        };

        return root;
    }

    private void SetDetected(InteractionMode mode)
    {
        if (_detected == mode)
        {
            return;
        }

        InteractionMode previous = Mode;
        _detected = mode;
        OnModeChanged(previous);
    }

    private void OnModeChanged(InteractionMode previous)
    {
        if (Mode == previous)
        {
            return;
        }

        Apply();
        ModeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Apply()
    {
        var isTouch = Mode == InteractionMode.Touch;

        if (_app is not null)
        {
            IList<IResourceProvider> merged = _app.Resources.MergedDictionaries;
            if (isTouch)
            {
                _touchResources ??= new TouchResources();
                if (!merged.Contains(_touchResources))
                {
                    merged.Add(_touchResources);
                }
            }
            else if (_touchResources is not null)
            {
                merged.Remove(_touchResources);
            }
        }

        foreach (Control root in _roots)
        {
            root.Classes.Set(TouchClass, isTouch);
        }
    }
}
