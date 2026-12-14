namespace Aibou.Surfaces;

/// <summary>
/// Represents a committed Unicode text input event (typed characters or IME composition result) routed to a focused <see cref="ISurface"/>.
/// </summary>
/// <param name="Text">Committed UTF-16 text string.</param>
public readonly record struct SurfaceTextInputEvent(string Text);
