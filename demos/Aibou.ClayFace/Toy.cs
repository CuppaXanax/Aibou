using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Animation.Procedural;
using Aibou.Platform;
using Aibou.Shaders;
using static System.MathF;

namespace ClayFace;

sealed class Toy(Sounds sounds, bool startInClay)
{
    enum LabDrag
    {
        None,
        Orbit,
        Light
    }

    internal const KeyCode Period = (KeyCode)0xBE;
    const int DefaultLabFeatures = 31;

    struct Handle
    {
        public Float4 Anchor;
        public Vector3 Offset, Velocity, Target;
        public float Twist, Spin, Turn;
        public bool Pinned, Nose;
    }

    readonly Handle[] handles = new Handle[4];
    int grab = -1;
    bool orbit;
    Vector2 start, prior, gaze;
    float yaw, speed, goal, clock, exposure, blink = 3.4f, wince, squeak;
    float labYaw, labPitch, labZoom = 1, lightYaw, lightPitch, labAccumulator;
    int labStyle = 3, labFeatures = DefaultLabFeatures, labFrame;
    LabDrag labDrag;
    bool labPaused;

    public int Mode { get; private set; } = startInClay ? 1 : 0;
    public int Pinned { get; private set; }
    public bool StopMotion { get; private set; }
    public bool Holding => grab >= 0;
    public bool Hover { get; private set; }
    internal bool Lab { get; set; }
    internal int LabStyle => labStyle;
    internal int LabFeatures => labFeatures;
    internal int LabFrame => labFrame;
    internal float LabZoom => labZoom;
    internal bool LabPaused => labPaused;

    public void Update(IInputState input, float dt)
    {
        if (input.WasKeyPressed(KeyCode.L))
        {
            Lab = !Lab;
            labDrag = LabDrag.None;
            orbit = false;
            grab = -1;
            Publish();
        }
        if (Lab)
        {
            UpdateLab(input, dt);
            return;
        }

        Vector2 mouse = input.MousePosition;
        Vector2 plane = (mouse - new Vector2(Program.Width, Program.Height) * .5f)
            * new Vector2(1, -1) * (3.2f / Program.Height);
        if (Face.C.View.w == 0)
        {
            Publish();
        }
        var origin = Face.Local(new Float3(plane.X, plane.Y, 4.5f));
        var ray = Face.Local(new Float3(0, 0, -1));
        var hit = Face.Trace(origin, ray);
        Hover = hit.y != 0;
        if (input.WasKeyPressed(KeyCode.Tab))
        {
            Mode = (Mode + 1) % 3;
            sounds.Play(Sound.Chime, .9f + Mode * .15f);
        }
        if (input.WasKeyPressed(KeyCode.F))
        {
            StopMotion = !StopMotion;
            exposure = 1;
            sounds.Play(Sound.Chime, StopMotion ? 1.4f : .75f);
        }
        if (input.WasMouseButtonPressed(MouseButton.Left))
        {
            orbit = !Hover;
            if (Hover && Pinned < handles.Length)
            {
                // Apply the newest inverse warp first, even if an earlier spring has settled.
                int index = Array.FindIndex(handles, static h => h.Anchor.w == 0);
                if (index == -1)
                {
                    index = Array.FindIndex(handles, static h => !h.Pinned);
                }
                grab = handles.Length - 1;
                Array.Copy(handles, index + 1, handles, index, grab - index);
                start = prior = plane;
                float radius = hit.y == 10 ? .66f : Abs(plane.X) > 1 ? .76f : .53f;
                handles[grab] = new Handle { Anchor = new Float4(origin + ray * hit.x, radius), Nose = hit.y == 10 };
                sounds.Play(Sound.Stretch, .86f);
                squeak = .28f;
            }
        }
        if (!input.IsMouseButtonDown(MouseButton.Left))
        {
            orbit = false;
            if (Holding)
            {
                ref var held = ref handles[grab];
                held.Pinned = input.IsMouseButtonDown(MouseButton.Right) || input.IsKeyDown(KeyCode.Shift);
                if (held.Pinned)
                {
                    Pinned++;
                    sounds.Play(Sound.Chime, 1 + Pinned * .08f);
                }
                else
                {
                    sounds.Play(Sound.Boing, 1.32f - .22f * held.Offset.Length());
                }
                grab = -1;
            }
        }
        if (input.WasKeyPressed(KeyCode.R))
        {
            grab = -1;
            Pinned = 0;
            foreach (ref var h in handles.AsSpan())
            {
                h.Pinned = false;
            }
            sounds.Play(Sound.Reset, 1);
            wince = .19f;
        }
        if (Holding)
        {
            ref var held = ref handles[grab];
            Vector2 delta = plane - start;
            if (delta.Length() > 2.82f)
            {
                delta = Vector2.Normalize(delta) * 2.82f;
            }
            Float3 offset = Face.Local(new Float3(delta.X, delta.Y, 0));
            held.Target = new(offset.x, offset.y, offset.z);
            Vector2 move = plane - prior;
            held.Turn = Math.Clamp(held.Turn + 1.5f * (delta.X * move.Y - delta.Y * move.X)
                + input.ScrollWheelDelta * .36f, -2f, 2f);
            prior = plane;
            if (held.Nose && delta.Length() > .22f)
            {
                wince = .13f;
            }
            squeak -= dt;
            if (squeak <= 0 && move.LengthSquared() > .0001f)
            {
                sounds.Play(Sound.Stretch, .83f + .35f * delta.Length());
                squeak = .19f;
            }
        }
        else
        {
            if (orbit || input.IsMouseButtonDown(MouseButton.Middle))
            {
                goal += input.MouseDelta.X * .011f;
            }
            goal += ((input.IsKeyDown(KeyCode.Right) ? 1 : 0) - (input.IsKeyDown(KeyCode.Left) ? 1 : 0)) * dt * 3.8f;
            ProceduralSpringDamper.Step(ref yaw, ref speed, goal, 15, .55f, dt);
        }
        for (int i = 0; i < handles.Length; ++i)
        {
            ref var h = ref handles[i];
            if (h.Anchor.w == 0)
            {
                continue;
            }
            bool pull = i == grab || h.Pinned;
            ProceduralSpringDamper.Step(ref h.Offset, ref h.Velocity, pull ? h.Target : default,
                pull ? 43 : 21, pull ? .81f : .205f, dt);
            ProceduralSpringDamper.Step(ref h.Twist, ref h.Spin, pull ? h.Turn : 0, 24, pull ? .75f : .23f, dt);
            if (!pull && h.Offset.LengthSquared() + h.Velocity.LengthSquared() + h.Twist * h.Twist + h.Spin * h.Spin < .0001f)
            {
                h = default;
            }
        }
        gaze = Vector2.Lerp(gaze, new Vector2(plane.X * Cos(yaw) - Sin(yaw), plane.Y)
            * (.105f / Max(1, plane.Length())), 1 - Exp(-13 * dt));
        clock += dt;
        wince -= dt;
        blink -= dt;
        if (blink < 0)
        {
            blink = 3.7f + Sin(clock);
            sounds.Play(Sound.Blink, 1);
        }
        exposure += dt;
        if (!StopMotion || exposure >= 1f / 12)
        {
            exposure %= 1f / 12;
            Publish();
        }
        Face.C.View.z = Mode;
    }

    void UpdateLab(IInputState input, float dt)
    {
        if (input.WasKeyPressed(KeyCode.A))
        {
            labStyle = 1;
        }
        if (input.WasKeyPressed(KeyCode.B))
        {
            labStyle = 2;
        }
        if (input.WasKeyPressed(KeyCode.C))
        {
            labStyle = 3;
        }
        for (int i = 0; i < 5; i++)
        {
            if (input.WasKeyPressed((KeyCode)((int)KeyCode.D1 + i)))
            {
                labFeatures ^= 1 << i;
            }
        }

        if (input.WasKeyPressed(KeyCode.F))
        {
            labPaused = !labPaused;
            labAccumulator = 0;
        }
        if (labPaused && input.WasKeyPressed(Period))
        {
            labFrame++;
        }
        if (!labPaused)
        {
            labAccumulator += dt;
            while (labAccumulator >= 1f / 12)
            {
                labAccumulator -= 1f / 12;
                labFrame++;
            }
        }

        if (input.WasMouseButtonPressed(MouseButton.Left))
        {
            labDrag = input.IsKeyDown(KeyCode.Shift) ? LabDrag.Light : LabDrag.Orbit;
        }
        if (!input.IsMouseButtonDown(MouseButton.Left))
        {
            labDrag = LabDrag.None;
        }
        Vector2 delta = input.MouseDelta;
        if (labDrag == LabDrag.Orbit)
        {
            labYaw += delta.X * .008f;
            labPitch = Math.Clamp(labPitch - delta.Y * .006f, -1.2f, 1.2f);
        }
        else if (labDrag == LabDrag.Light)
        {
            lightYaw += delta.X * .008f;
            lightPitch = Math.Clamp(lightPitch - delta.Y * .006f, -1.2f, 1.2f);
        }
        if (input.ScrollWheelDelta != 0)
        {
            labZoom = Math.Clamp(labZoom * Exp(input.ScrollWheelDelta * .09f), .55f, 1.8f);
        }

        Publish();
    }

    void Publish()
    {
        float open = Math.Clamp(Min(Abs(blink - .1f) * 11, 1 - wince * 8), .065f, 1);
        Face.C.Eyes = new Float4(gaze.X, gaze.Y, open, StopMotion ? Floor(clock * 12) : 0);
        float angle = Lab ? labYaw : yaw;
        Face.C.View = new Float4(Cos(angle), Sin(angle), Mode, .91f);
        Face.C.Lab = new Float4(Lab ? labStyle : 0, labZoom, lightYaw, lightPitch);
        Face.C.Studio = new Float4(labPitch, labFeatures, labFrame, 0);
        // Preserve the order of the paired anchor/displacement registers in the GPU pose.
        var pairs = MemoryMarshal.CreateSpan(ref Face.C.A0, handles.Length * 2);
        for (int i = 0; i < handles.Length; ++i)
        {
            ref var h = ref handles[i];
            pairs[2 * i] = h.Anchor;
            pairs[2 * i + 1] = new Float4(h.Offset.X, h.Offset.Y, h.Offset.Z, h.Twist);
            if (h.Anchor.w > 0)
            {
                Face.C.View.w = Min(Face.C.View.w, .83f / (1 + .61f * h.Offset.Length()));
            }
        }
    }
}
