using System.Numerics;

namespace Aibou.Platform;

/// <summary>
/// Provides read-only, non-allocating access to per-frame keyboard, mouse, and game controller input state.
/// </summary>
public interface IInputState
{
    bool IsKeyDown(KeyCode key);
    bool WasKeyPressed(KeyCode key);
    bool WasKeyReleased(KeyCode key);

    bool IsMouseButtonDown(MouseButton button);
    Vector2 MousePosition { get; }
    Vector2 MouseDelta { get; }
    float ScrollWheelDelta { get; }

    GamepadState GetGamepad(int controllerIndex = 0);
}
