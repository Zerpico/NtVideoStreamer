using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NtStreamer.Client.Core.Models;

namespace NtStreamer.Client.Ui.Services;

/// <summary>
/// Detects the interaction mode from the actual input of a root control: a finger or a pen switches to touch,
/// a mouse that is really moved (not a single synthesized event) switches back to pointer.
/// The switch happens when the button or finger is released, so that the layout does not move under it.
/// </summary>
internal sealed class InteractionInputTracker
{
    /// <summary>Mouse travel that counts as "the user took the mouse", in device-independent pixels.</summary>
    private const double MouseMoveDistance = 16;
    private const double MouseMoveDistanceSquared = MouseMoveDistance * MouseMoveDistance;

    private readonly Control _root;
    private readonly Func<InteractionMode> _getMode;
    private readonly Action<InteractionMode> _report;
    private Point? _lastMousePosition;
    private double _mouseDistanceSquared;

    public InteractionInputTracker(Control root, Func<InteractionMode> getMode, Action<InteractionMode> report)
    {
        _root = root;
        _getMode = getMode;
        _report = report;

        root.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel, true);
        root.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel, true);
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _report(e.Pointer.Type == PointerType.Mouse ? InteractionMode.Pointer : InteractionMode.Touch);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer.Type != PointerType.Mouse || _getMode() == InteractionMode.Pointer)
        {
            ResetMouseTravel();
            return;
        }

        PointerPoint point = e.GetCurrentPoint(_root);
        if (point.Properties.IsLeftButtonPressed || point.Properties.IsRightButtonPressed)
        {
            return;
        }

        if (_lastMousePosition is { } last)
        {
            Point delta = point.Position - last;
            _mouseDistanceSquared += delta.X * delta.X + delta.Y * delta.Y;
        }

        _lastMousePosition = point.Position;

        if (_mouseDistanceSquared >= MouseMoveDistanceSquared)
        {
            ResetMouseTravel();
            _report(InteractionMode.Pointer);
        }
    }

    private void ResetMouseTravel()
    {
        _lastMousePosition = null;
        _mouseDistanceSquared = 0;
    }
}
