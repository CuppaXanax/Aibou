using System.Numerics;

namespace Aibou.Platform;

/// <summary>
/// Provides read-only, non-allocating access to per-frame keyboard, mouse, and game controller input state.
/// </summary>
public interface IInputState
{
    /// <summary>Determines whether this instance is key down.</summary>
    bool IsKeyDown(KeyCode key);
    /// <summary>Performs the was key pressed operation.</summary>
    bool WasKeyPressed(KeyCode key);
    /// <summary>Performs the was key released operation.</summary>
    bool WasKeyReleased(KeyCode key);

    /// <summary>Determines whether this instance is mouse button down.</summary>
    bool IsMouseButtonDown(MouseButton button);
    /// <summary>Performs the was mouse button pressed operation.</summary>
    bool WasMouseButtonPressed(MouseButton button);
    /// <summary>Performs the was mouse button released operation.</summary>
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
