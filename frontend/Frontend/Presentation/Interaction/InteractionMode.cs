namespace Frontend.Presentation.Interaction;

/// <summary>How the user operates the app; decides the size of touch targets and text.</summary>
public enum InteractionMode
{
    /// <summary>Mouse, touchpad or keyboard: compact controls.</summary>
    Pointer,

    /// <summary>Finger or pen: bigger controls and text.</summary>
    Touch,
}
