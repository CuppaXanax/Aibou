using System.Numerics;

namespace Aibou.Platform;

/// <summary>
/// Provides read-only, non-allocating access to per-frame keyboard, mouse, and game controller input state.
/// </summary>
public interface IInputState
{
    /// <summary>Determines whether this instance is key down.</summary>
    bool IsKeyDown(KeyCode key);
    /// <summary>Reports whether the key was pressed during the current input frame.</summary>
    bool WasKeyPressed(KeyCode key);
    /// <summary>Reports whether the key was released during the current input frame.</summary>
    bool WasKeyReleased(KeyCode key);

    /// <summary>Determines whether this instance is mouse button down.</summary>
    bool IsMouseButtonDown(MouseButton button);
    /// <summary>Reports whether the mouse button was pressed during the current input frame.</summary>
    bool WasMouseButtonPressed(MouseButton button);
    /// <summary>Reports whether the mouse button was released during the current input frame.</summary>
    bool WasMouseButtonReleased(MouseButton button);
    /// <summary>Gets the mouse position.</summary>
    Vector2 MousePosition { get; }

    /// <summary>
    /// Gets the per-frame mouse movement delta: raw relative device motion while <see cref="IWindow.IsCursorCaptured"/> is true, or cursor-position delta otherwise.
    /// </summary>
    Vector2 MouseDelta { get; }
    /// <summary>Gets the scroll wheel delta.</summary>
    float ScrollWheelDelta { get; }

    /// <summary>Gets the gamepad.</summary>
    GamepadState GetGamepad(int controllerIndex = 0);
}
