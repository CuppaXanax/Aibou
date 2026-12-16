using System.Numerics;
using Aibou.Platform;
using static Aibou.Platform.GamepadButtons;

namespace Aibou.Playground;

sealed class Controls
{
    GamepadState last;
    bool suppress;
    Vector2 previous;
    public int Choice;
    public bool Pad;

    public bool Read(IPlatformSubsystem platform, Playground game, float dt)
    {
        var window = platform.Window;
        var input = platform.Input;
        var pad = input.GetGamepad();
        bool Press(GamepadButtons key) => pad.IsPressed(key) && !last.IsPressed(key);
        bool Key(KeyCode key) => input.WasKeyPressed(key);
        bool Down(KeyCode key) => input.IsKeyDown(key);
        bool left = input.IsMouseButtonDown(MouseButton.Left) || pad.RightTrigger > .23f;
        bool right = input.IsMouseButtonDown(MouseButton.Right) || pad.LeftTrigger > .23f;
        bool fire = input.WasMouseButtonPressed(MouseButton.Left) || pad.RightTrigger > .23f && last.RightTrigger <= .23f;
        bool alt = input.WasMouseButtonPressed(MouseButton.Right) || pad.LeftTrigger > .23f && last.LeftTrigger <= .23f;
        var cursor = new Layout(window.Width, window.Height).ToCatalog(input.MousePosition);
        if (pad.Buttons != last.Buttons || pad.LeftStick != default || pad.RightStick != default ||
            pad.RightTrigger > .23f || pad.LeftTrigger > .23f)
        {
            Pad = true;
        }

        if (cursor != previous || input.MouseDelta != default || Key(KeyCode.Q) || input.WasMouseButtonPressed(MouseButton.Left))
        {
            Pad = false;
        }

        previous = cursor;
        if (!window.HasFocus)
        {
            window.CursorMode = CursorMode.Normal;
            game.Menu = true;
            game.Held = null;
            suppress = true;
            last = pad;
            return true;
        }
        if (Key(KeyCode.Escape) && !game.Menu || pad.IsPressed(Back | Start))
        {
            return false;
        }

        if (Key(KeyCode.M) || !game.Menu && Press(DPadLeft))
        {
            game.Music = !game.Music;
            game.Tell(game.Music ? "RADIO ON" : "RADIO OFF");
        }
        if (Key(KeyCode.Q) || Press(Start) || game.Menu && (Press(B) || Key(KeyCode.Escape)))
        {
            game.Menu = !game.Menu;
            game.Held = null;
            game.Play(Sound.Click);
            suppress = true;
        }
        else if (game.Menu)
        {
            int old = Choice;
            if (Pad)
            {
                int offset = Press(DPadRight) ? 1 : Press(DPadLeft) ? -1 : Press(DPadUp) ? -Hud.Columns : Press(DPadDown) ? Hud.Columns : 0;
                Choice = (Math.Max(Choice, 0) + offset + Hud.Count) % Hud.Count;
            }
            else
            {
                Choice = Hud.HitTest(cursor);
            }

            if (Choice != old && Choice >= 0)
            {
                game.Play(Sound.Click);
            }

            if (Choice >= 0 && (fire || Press(A) || Key(KeyCode.Enter)))
            {
                game.Choose(Choice);
            }

            suppress = true;
        }
        else
        {
            suppress &= left || right;
            Vector2 move = pad.LeftStick + new Vector2((Down(KeyCode.D) ? 1 : 0) - (Down(KeyCode.A) ? 1 : 0),
                (Down(KeyCode.W) ? 1 : 0) - (Down(KeyCode.S) ? 1 : 0));
            Vector2 look = input.MouseDelta * new Vector2(.00235f, -.00235f) + pad.RightStick * (3.15f * dt);
            int select = 0;
            for (int i = 1; i <= Tool.Belt.Length; i++)
            {
                if (Key((KeyCode)((int)KeyCode.D0 + i)))
                {
                    select = i;
                }
            }

            float wheel = input.ScrollWheelDelta + (Press(LeftShoulder) ? 1 : Press(RightShoulder) ? -1 : 0);
            game.Frame(dt, new(move, look, Key(KeyCode.Space) || Press(A), Down(KeyCode.Shift) || pad.IsPressed(LeftThumb),
                Key(KeyCode.V) || Press(Y), Down(KeyCode.Space) || pad.IsPressed(A), Down(KeyCode.Control) || pad.IsPressed(B),
                Down(KeyCode.E) || pad.IsPressed(RightThumb), wheel, fire && !suppress, alt && !suppress, left && !suppress,
                right && !suppress, Key(KeyCode.R) || Press(X), Key(KeyCode.T) || Press(DPadUp),
                Key(KeyCode.Z) || Press(DPadDown), Key(KeyCode.C) || Press(Back), select, Key(KeyCode.E) || Press(RightThumb)));
        }
        window.CursorMode = game.Menu ? CursorMode.Normal : CursorMode.Captured;
        last = pad;
        return true;
    }
}
