using System.Numerics;
using System.Collections.Concurrent;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Rendering;
using Aibou.Surfaces;
using static System.MathF;
using static System.Numerics.Matrix4x4;
using Key = Aibou.Platform.KeyCode;
using Pad = Aibou.Platform.GamepadButtons;

namespace PocketDesk;

internal sealed class PocketDesk : IDisposable
{
    const double FrameSeconds = 70224d / 4194304;
    const float Latched = 1.11f, Powered = 1.25f;
    readonly RendererOptions options;
    readonly Parts parts;
    readonly Handheld handheld;
    readonly List<Cartridge> carts;
    readonly List<Assembly> models;
    readonly Func<Vector3[], ICartPhysics> createPhysics;
    ICartPhysics physics;
    readonly ConcurrentQueue<Cartridge> pendingCartridges = new();
    readonly DeskAudio audio;
    readonly Lcd lcd = new();
    Dmg? core;
    double elapsed;
    Matrix4x4 pickup;
    int selected = -1, queued = -1;
    float time, yaw = -.22f, elevation = 1.13f, distance = 32, focus;
    bool play, cycling, dirty, ejecting, pressing, powered;
    bool dropHover;
    byte previous, pendingPress;
    public int Active => core == null ? -1 : selected;
    public bool IsTrayEmpty => selected == -1;
    bool Moving => ejecting || (selected >= 0 && time < Powered);
    public ReadOnlySpan<byte> Pixels => core?.Pixels;
    public ReadOnlySpan<ushort> ColorPixels => core?.ColorPixels;
    public byte Buttons => previous;

    public PocketDesk(
        IAibouServiceProvider services,
        Cartridge[] cartridges,
        bool purple,
        Func<Vector3[], ICartPhysics> createPhysics)
    {
        var renderer = services.GetRequiredService<RendererSubsystem>();
        options = renderer.Options;
        parts = new(renderer, services.GetRequiredService<ContentManager>(), services.GetRequiredService<IDrawingSurfaceFactory>());
        carts = [.. cartridges];
        this.createPhysics = createPhysics;
        physics = createPhysics(PhysicsStarts(carts.Count));
        audio = new(services);
        Desk.Furnish(parts, renderer, carts.Count == 3);
        lcd.Scan(null);
        handheld = new(parts, renderer, lcd, purple);
        models = carts.Select(cart => Desk.CartridgeModel(parts, cart)).ToList();
        Camera(1);
    }

    public void Dispose()
    {
        core?.Dispose();
        audio.Dispose();
        physics.Dispose();
        foreach (Assembly model in models)
        {
            model.Dispose(parts);
        }
        parts.Dispose();
    }

    private static Vector3[] PhysicsStarts(int count) => count == 2
        ? [new(8.39f, 1.25f, -3.79f), new(8.83f, 1.94f, 3.7f)]
        : [new(8.39f, 1.25f, -3.79f), new(8.83f, 1.94f, 3.7f), new(-9.28f, 1.42f, 2.19f)];

    public void QueueCartridge(Cartridge cartridge)
    {
        ArgumentNullException.ThrowIfNull(cartridge);
        pendingCartridges.Enqueue(cartridge);
    }

    public void SetDropHover(bool hovering)
    {
        if (dropHover == hovering)
        {
            return;
        }
        dropHover = hovering;
        parts.Scene.Exposure = hovering ? .9f : .83f;
    }

    private void ApplyPendingCartridge()
    {
        if (Moving || !pendingCartridges.TryDequeue(out Cartridge? cartridge))
        {
            return;
        }

        int index = selected >= 0 ? selected : 0;
        SetPower(false);
        core?.Dispose();
        core = null;
        audio.StopStream();
        lcd.Scan(null);
        dirty = true;
        play = false;
        queued = -1;
        ejecting = false;
        models[index].Dispose(parts);
        carts[index] = cartridge;
        models[index] = Desk.CartridgeModel(parts, cartridge);
        physics.Dispose();
        physics = createPhysics(PhysicsStarts(carts.Count));
        selected = index;
        time = 0;
        pickup = physics.Pose(index);
        physics.Enable(index, false);
        Console.WriteLine($"Loading {cartridge.Title}");
    }

    static float Ease(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    void Camera(float dt)
    {
        ref var camera = ref parts.Scene.Camera;
        float t = 1 - Exp(-10 * dt);
        float preview = selected < 0 ? 0 : Ease(time / .44f) * (1 - Ease((time - .81f) / .44f));
        float playTarget = play && !Moving ? 1 : 0;
        focus += (playTarget - focus) * t;
        float a = yaw * (1 - focus);
        float b = float.Lerp(elevation, PI / 2 - .001f, focus);
        var axis = new Vector3(Sin(a) * Cos(b), Sin(b), Cos(a) * Cos(b));
        var target = Vector3.Lerp(new(1.04f, 1.62f, -preview * 4.31f), new(0, 3.32f, handheld.PlayTargetZ), focus);
        float radius = float.Lerp(distance + 8 * preview, handheld.PlayDistance, focus);
        float aspect = (float)options.Width / options.Height;
        camera.Target = target;
        camera.Position = target + axis * (radius * Max(1, float.Lerp(1.45f, 1.12f, focus) / aspect));
        camera.Up = new(-Sin(a) * Sin(b), Cos(b), -Cos(a) * Sin(b));
        camera.FovYRadians = .56f;
    }

    byte Point(Vector2 mouse, bool click)
    {
        var c = parts.Scene.Camera;
        if (!Invert(c.UnjitteredViewProjectionMatrix, out var inverse))
        {
            return 0;
        }
        var v = new Vector4(mouse.X * 2 / c.ViewportWidth - 1, 1 - mouse.Y * 2 / c.ViewportHeight, 0, 1);
        var near = Vector4.Transform(v, inverse);
        var ray = new Vector3(near.X, near.Y, near.Z) / near.W - c.Position;
        byte button = handheld.Pick(c.Position, ray);
        if (!click)
        {
            return pressing ? button : (byte)0;
        }
        pressing = button != 0;
        if (pressing)
        {
            return button;
        }
        if (Handheld.HitsPower(c.Position, ray))
        {
            if (!Moving)
            {
                SetPower(!powered);
            }
            return 0;
        }
        for (int i = 0; i < carts.Count; i++)
        {
            if (i == selected || !Invert(physics.Pose(i), out var inv))
            {
                continue;
            }
            var origin = Vector3.Transform(c.Position, inv);
            var local = Vector3.TransformNormal(ray, inv);
            float t = (.325f - origin.Y) / local.Y;
            var point = origin + t * local;
            if (t > 0 && Abs(point.X) < 2.85f && Abs(point.Z) < 3.2f)
            {
                Select(i);
                break;
            }
        }
        return 0;
    }

    void SetPower(bool on)
    {
        if (powered == on)
        {
            return;
        }
        powered = on;
        audio.Click(false);
        if (!on)
        {
            core?.Dispose();
            core = null;
            audio.StopStream();
            lcd.Scan(null);
            dirty = true;
        }
        else if (selected >= 0)
        {
            elapsed = 0;
            pendingPress = 0;
            core = new(carts[selected].Rom);
        }
    }

    void Select(int index)
    {
        if (index < 0 || index >= carts.Count || Moving)
        {
            return;
        }

        SetPower(false);
        if (selected >= 0)
        {
            queued = selected == index ? -1 : index;
            ejecting = true;
            pickup = physics.Pose(selected);
            return;
        }
        selected = index;
        time = 0;
        pickup = physics.Pose(selected);
        physics.Enable(selected, false);
        Console.WriteLine($"Loading {carts[selected].Title}");
    }

    void Slot(float dt)
    {
        if (!Moving)
        {
            return;
        }

        float before = time;
        time = Math.Clamp(time + (ejecting ? -dt : dt), 0, Powered);
        float lift = Ease(time / .7f);
        var pos = Vector3.Lerp(pickup.Translation, new(0, .884f, -10.75f), lift);
        pos.Y += 4.6f * Sin(PI * lift);
        pos.Z -= 2.55f * Sin(PI * lift);
        pos.Z += 6.22f * Ease((time - .74f) / .37f);
        var rotation = Quaternion.Slerp(Quaternion.CreateFromRotationMatrix(pickup), Quaternion.Identity, lift);
        models[selected].Move(CreateFromQuaternion(rotation) * CreateTranslation(pos));
        if ((before < Latched) != (time < Latched))
        {
            audio.Click(true);
        }
        if (ejecting && time == 0)
        {
            physics.Enable(selected, true);
            selected = -1;
            ejecting = false;
            if (queued >= 0)
            {
                Select(queued);
                queued = -1;
            }
        }
        else if (time == Powered)
        {
            SetPower(true);
        }
    }

    public void Tick(IInputState input, float dt)
    {
        ApplyPendingCartridge();
        physics.Step(dt);
        var pad = input.GetGamepad();
        bool click = input.WasMouseButtonPressed(MouseButton.Left);
        byte buttons = click || input.IsMouseButtonDown(MouseButton.Left) ? Point(input.MousePosition, click) : (byte)0;
        bool cycle = pad.IsPressed(Pad.RightShoulder);
        if (input.WasKeyPressed(Key.E) || (cycle && !cycling))
        {
            Select((selected + 1) % carts.Count);
        }
        else if (!click)
        {
            for (int i = 0; i < carts.Count; i++)
            {
                if (input.WasKeyPressed((Key)((int)Key.D1 + i)))
                {
                    Select(i);
                }
            }
        }

        cycling = cycle;
        if (input.WasKeyPressed(Key.Tab))
        {
            play = !play;
        }

        if (input.WasKeyPressed(Key.P))
        {
            lcd.Palette = (lcd.Palette + 1) % 3;
        }

        if (input.IsMouseButtonDown(MouseButton.Right))
        {
            play = false;
            yaw -= input.MouseDelta.X * .005f;
            elevation = Math.Clamp(elevation + input.MouseDelta.Y * .005f, .19f, 1.559f);
        }
        if (input.ScrollWheelDelta != 0)
        {
            play = false;
            distance = Math.Clamp(distance * Exp(-input.ScrollWheelDelta * .11f), 12, 60);
        }
        void Button(int bit, Pad button, Key key, Key alt = Key.None, bool stick = false)
        {
            if (input.IsKeyDown(key) || (alt != Key.None && input.IsKeyDown(alt)) || pad.IsPressed(button) || stick)
            {
                buttons |= (byte)(1 << bit);
            }
        }
        Button(0, Pad.DPadRight, Key.Right, Key.D, pad.LeftStick.X > .42f);
        Button(1, Pad.DPadLeft, Key.Left, Key.A, pad.LeftStick.X < -.42f);
        Button(2, Pad.DPadUp, Key.Up, Key.W, pad.LeftStick.Y > .42f);
        Button(3, Pad.DPadDown, Key.Down, Key.S, pad.LeftStick.Y < -.42f);
        Button(4, Pad.A, Key.Z, Key.K);
        Button(5, Pad.B, Key.X, Key.J);
        Button(6, Pad.Back, Key.Backspace);
        Button(7, Pad.Start, Key.Enter);
        byte pressed = (byte)(buttons & ~previous);
        if (pressed != 0)
        {
            audio.Click(false);
        }

        previous = buttons;
        for (int i = 0; i < carts.Count; i++)
        {
            if (i != selected)
            {
                models[i].Move(physics.Pose(i));
            }
        }

        Slot(dt);
        float switchPosition = Moving && !ejecting ? Ease((time - Latched) / (Powered - Latched)) : powered ? 1 : 0;
        handheld.Animate(dt, buttons, switchPosition);
        Camera(dt);
        if (core == null)
        {
            return;
        }

        // A quick tap can begin and end between two emulated frames.
        pendingPress |= pressed;
        elapsed += dt;
        while (elapsed >= FrameSeconds)
        {
            elapsed -= FrameSeconds;
            try
            {
                core.Frame((byte)(buttons | pendingPress));
                pendingPress = 0;
            }
            catch (Exception error) when (selected == 2 && error is InvalidOperationException or NotImplementedException)
            {
                Console.Error.WriteLine($"Ejecting {carts[selected].Title}: {error.Message}");
                Select(selected);
                return;
            }
            lcd.Scan(core.Pixels, core.ColorPixels);
            audio.Stream(core.Audio);
            dirty = true;
        }
    }

    public void Present()
    {
        if (dirty)
        {
            parts.Refresh(lcd.Surface);
        }

        dirty = false;
    }
}
