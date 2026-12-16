using System.Numerics;
using Aibou.Input;
using Aibou.Platform;
using Aibou.Rendering;

namespace Bellhop;

static class Rehearsal
{
    const float Dt = 1f / 60;

    public static void Verify()
    {
        var keys = new Controls();
        var source = new SimulatedInputState();
        source.PressKey(KeyCode.W);
        source.SetMouseButton(MouseButton.Left, true);
        var orders = keys.Read(source, CameraState.CreateDefault(), default, Dt);
        if (!orders.Tap || orders.Move.Y >= 0)
        {
            throw new InvalidOperationException("Keyboard/mouse map failed.");
        }

        source.Clear();
        source.SetGamepad(0, new(true, new(.5f, 0), Vector2.UnitY, 0, 0, GamepadButtons.B | GamepadButtons.A));
        orders = keys.Read(source, CameraState.CreateDefault(), default, Dt);
        if (!keys.Pad || !orders.Dash || !orders.Jump || orders.Aim.Y >= 0 || orders.Move.X <= 0)
        {
            throw new InvalidOperationException("Gamepad map failed.");
        }

        source.SetGamepad(0, new(true, default, default, 0, .7f, GamepadButtons.None));
        if (!keys.Read(source, CameraState.CreateDefault(), default, Dt).Tap)
        {
            throw new InvalidOperationException("Controller trigger was not registered.");
        }

        var replay = new Shift();
        Run(replay, true);
        for (int i = 0; i < 20; i++)
        {
            replay.Step(Dt, default);
        }

        replay.Step(Dt, new(Alternate: true));
        if (!replay.DoubleTime || replay.Scene != Act.Letter)
        {
            throw new InvalidOperationException("Encore selection failed.");
        }

        Run(replay, true);
        Run(new(), false);
        var g = new Shift();
        for (int i = 0; i < 3600 && g.Scene != Act.Lost; i++)
        {
            g.Step(Dt, new(Accept: !g.Playing, Fire: g.Scene == Act.Wake));
        }

        if (g.Scene != Act.Lost)
        {
            throw new InvalidOperationException($"Expected loss, got {g.Scene}.");
        }

        for (int i = 0; i < 20; i++)
        {
            g.Step(Dt, default);
        }

        g.Step(Dt, new(Accept: true));
        if (g.Scene != Act.Alarms || g.Heart != g.MaxHeart)
        {
            throw new InvalidOperationException("Act retry failed.");
        }

        g.Step(Dt, new(Restart: true));
        if (g.Scene != Act.Letter || g.Heart != 5 || g.Post != 0)
        {
            throw new InvalidOperationException("Reset failed.");
        }

        Console.WriteLine("Rehearsal passed: input maps, both bills, lost mail, pause, double time, loss, retry and restart.");
    }

    public static void Run(Shift g, bool comp, Action? render = null)
    {
        Act last = g.Scene;
        bool paused = false, locked = false;
        for (int frame = 0; frame < 60 * 120; ++frame)
        {
            bool mail = comp && g.Scene == Act.Alarms && g.Post < 3;
            Vector2 to = g.Locked ? g.Key - g.Player :
                mail ? Shift.Mail[Array.IndexOf(g.Read, false)] - g.Player : -g.Player;
            Vector2 walk = to.Length() > .5f ? Vector2.Normalize(to) : default;
            bool menu = !g.Playing;
            bool fee = !comp && g.Scene == Act.Bill;
            if (!paused && g.Scene == Act.Wake)
            {
                float age = g.Age;
                g.Step(Dt, new(Pause: true));
                g.Step(Dt, new(Fire: true));
                if (g.Age != age || g.Flight > 0)
                {
                    throw new InvalidOperationException("Pause advanced the simulation.");
                }

                g.Step(Dt, new(Pause: true));
                paused = true;
            }
            g.Step(Dt, new(Move: walk, Fire: g.Playing && !mail && !g.Locked,
                Jump: g.Playing && (g.Locked ? to.Length() < 4 : mail ? to.Length() < 2 : frame % 60 == 0),
                Accept: menu && !fee, Alternate: fee));
            if (g.Scene != last || g.Locked != locked || frame % 120 == 0)
            {
                render?.Invoke();
            }

            locked = g.Locked;
            last = g.Scene;
            if (g.Scene is Act.Lost or Act.Encore)
            {
                break;
            }
        }
        Console.WriteLine($"Shift: {g.Scene}, comp={g.Free}, mail={g.Post}, tips={g.Score}, time={g.Time:F1}s");
        if (g.Scene != Act.Encore || g.Free != comp || comp && g.Post != 3)
        {
            throw new InvalidOperationException($"Rehearsal stalled in {g.Scene} with {g.Heart} hearts.");
        }
    }
}
