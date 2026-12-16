using System.Numerics;
using Aibou.Physics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Aibou.Playground;

enum Mode { Thruster, Balloon, Tether, Remove, Duplicate }
enum Sound { Click, Step, Freeze, Punt, Blue, Orange, Warp, Pop, Boom, Hit, Bounce, Hum, Jet, Music }
enum Flash { Ice, Sun, Rose, Fire, Mint }

sealed class Part(PhysicsBodyHandle body, Vector3 half, float mass, int index)
{
    public readonly PhysicsBodyHandle Body = body;
    public readonly Vector3 Half = half;
    public readonly float Mass = mass;
    public readonly int Index = index;
    public Vector3 LastVelocity;
    public Vector3 LockPoint;
    public Quaternion LockOrientation;
}

sealed class Prop(ISandboxToy item)
{
    public readonly ISandboxToy Item = item;
    public Avatar Avatar => Item is IRagdollSpawner doll ? doll.Avatar : Avatar.Mannequin;
    public Paint Tint(Paint paint) => Frozen ? Paint.Ice : paint;
    public readonly List<Part> Parts = [];
    public readonly List<PhysicsConstraintHandle> Joints = [];
    public bool Frozen;
    public Transit? Transit;
    public Passage? Twin => Transit is { Overlapping: true } t ? t.Route : null;
    public float Fuse = float.PositiveInfinity;
    public float Mass => Parts.Sum(p => p.Mass);
    public Part Root => Parts[0];
}

record Mount(Prop Owner, Part On, Vector3 Offset, Vector3 Axis, bool Balloon, int Id);
record Rope(Prop First, Part A, Prop Second, Part B, PhysicsConstraintHandle Joint);
record struct Spark(Vector3 Point, Vector3 Velocity, float Life, Flash Hue, float Size, bool Ring = false);
record struct Aim(Prop? Prop, Part? Part, Vector3 Point, Vector3 Normal, PhysicsBodyHandle Body);
record struct Orders(Vector2 Move = default, Vector2 Look = default, bool Jump = false, bool Sprint = false,
    bool Fly = false, bool Up = false, bool Down = false, bool Rotate = false, float Wheel = 0,
    bool Primary = false, bool Secondary = false, bool Left = false, bool Right = false,
    bool Cycle = false, bool Power = false, bool Undo = false, bool Clear = false, int Select = 0,
    bool Lift = false);

sealed partial class Playground
{
    public readonly IPhysicsWorld3D World;
    public readonly List<Prop> Props = [];
    public readonly List<Mount> Mounts = [];
    public readonly List<Rope> Ropes = [];
    public readonly List<Spark> Sparks = [];
    public readonly Plaza Map;
    readonly Dictionary<PhysicsBodyHandle, (Prop Prop, Part Part)> targets = [];
    readonly List<object> history = [];
    readonly Random random = new(82);
    readonly PhysicsCharacterHandle player;
    readonly RaycastFilter3D filter;
    public Action<Sound> Play = _ => { };
    public ITool Equipped = Tool.Phys;
    public Mode Mode;
    public bool Flying, Thrust, Menu, Music;
    public Part? Held
    {
        get;
        set
        {
            field = value;
            HeldThrough = null;
        }
    }
    public Part? Pending;
    public Vector3 Eye => World.GetCharacterPosition(player) + UnitY * .72f;
    public Vector3 Forward => new(Sin(Yaw) * Cos(Pitch), Sin(Pitch), -Cos(Yaw) * Cos(Pitch));
    public Vector3 Right => new(Cos(Yaw), 0, Sin(Yaw));
    public float Yaw, Pitch, Clock, Recoil, Shake, Bob, ToastTime, Range;
    public string Toast = "";
    public int Warps, Explosions;
    public bool OnLift => LiftPoint() != null;
    public const float Tick = 1f / 120;
    float debt, hitstop, impactTimer, cooldown, jumpBuffer, warpLock;
    bool blocked;
    Quaternion holdRotation;
    Vector3 motion;
    int serial;

    public Playground(IPhysicsWorld3D world)
    {
        World = world;
        World.Gravity = new(0, -14, 0);
        Map = new Plaza(world);
        player = world.CreateCharacter(new(.32f, .55f, new(0, .91f, 13), MaxStrength: 250));
        filter = RaycastFilter3D.Default with { Ignore0 = World.GetCharacterInnerBody(player) };
        for (int layer = 0; layer < 4; layer++)
        {
            for (int i = 0; i < 4 - layer; i++)
            {
                Spawn(Item.Crate, new(-5.8f + i * 1.06f + layer * .53f, .52f + layer * 1.02f, 2));
            }
        }

        for (int i = 0; i < 6; i++)
        {
            Spawn(Item.Barrel, new(4 + i % 3 * 1.1f, .71f, -3 + i / 3 * 1.1f));
        }

        Spawn(Item.Dummy, new(-1, 1.02f, 5));
        Spawn(Item.Dummy, new(8, 1.02f, 3));
        Spawn(Item.Slime, new(2.3f, .67f, 6));
        Spawn(Item.Globe, new(11, 1.5f, -6));
        foreach (int side in new[] { -1, 1 })
        {
            var seesaw = Spawn(Item.Seesaw, new(side * 14, .85f, 9));
            var fulcrum = Map.Solid(new(side * 14, .35f, 9), new(.34f, .35f, 1), Paint.Marine, false);
            seesaw.Joints.Add(world.CreateHingeConstraint(new(fulcrum, seesaw.Root.Body,
                Position(seesaw.Root), UnitZ, -.28f, .28f, 1)));
            Spawn(Item.Crate, new(side * 16, 1.52f, 9));
        }
        history.Clear();
    }

    public Vector3 Position(Part p) => World.GetPosition(p.Body);
    public Quaternion Rotation(Part p) => World.GetRotation(p.Body);
    public Vector3 Anchor(Mount m) => Position(m.On) + Transform(m.Offset, Rotation(m.On));
    public Vector3 Balloon(Mount m) => Anchor(m) + new Vector3(.31f * Sin(Clock * 2 + m.Id), 2.4f,
        .31f * Cos(Clock * 2 + m.Id)) + m.Axis * .45f;

    public Prop Spawn(ISandboxToy item, Vector3 center, Vector3 speed = default)
    {
        var prop = new Prop(item);
        Props.Add(prop);
        history.Add(prop);
        item.Assemble(new ToyBuilder(World, prop, center, speed));
        foreach (var part in prop.Parts)
        {
            targets.Add(part.Body, (prop, part));
        }

        return prop;
    }

    public Aim Trace()
    {
        if (!World.TryRaycast(Eye, Forward, 85, filter, out var hit))
        {
            return new(null, null, Eye + Forward * 85, Zero, default);
        }

        targets.TryGetValue(hit.Body, out var actor);
        return new(actor.Prop, actor.Part, hit.Point, hit.Normal, hit.Body);
    }

    public void Tell(string text)
    {
        Toast = text;
        ToastTime = 1.8f;
        Play(Sound.Click);
    }

    public void Equip(ITool next)
    {
        Equipped = next;
        Pending = Held = null;
        Recoil = .55f;
        Play(Sound.Click);
    }

    public void Choose(int choice)
    {
        Menu = false;
        blocked = true;
        if (choice >= Item.Catalog.Length)
        {
            Equip(Tool.Builder);
            Mode = (Mode)(choice - Item.Catalog.Length);
            Tell($"{Mode}".ToUpperInvariant() + " READY");
        }
        else
        {
            Launch(Item.Catalog[choice], false);
        }
    }

    internal void Launch(ISandboxToy item, bool fast)
    {
        if (targets.Count + item.Bodies > 180)
        {
            Tell("FULL  /  CLEAN UP FIRST");
            return;
        }
        float radius = item.Clearance;
        float distance = Min(fast ? 1.8f : 5, Distance(Eye, Trace().Point) - radius);
        if (distance < radius + .48f)
        {
            Tell("NEED MORE SPACE");
            return;
        }
        var p = Spawn(item, Eye + distance * Forward, fast ? Forward * 24 + UnitY * 2 : Zero);
        if (fast && item.Explosive)
        {
            p.Fuse = 1.2f;
        }

        Burst(Position(p.Root), Flash.Mint, 9);
        Play(Sound.Bounce);
    }

    internal void Remove(object action)
    {
        history.Remove(action);
        switch (action)
        {
            case Rope r when Ropes.Remove(r):
                EndTransit(r.First.Transit);
                World.DestroyConstraint(r.Joint);
                break;
            case Mount m:
                Mounts.Remove(m);
                break;
            case Prop p when Props.Remove(p):
                EndTransit(p.Transit);
                foreach (var rope in Ropes.Where(r => r.First == p || r.Second == p).ToArray())
                {
                    Remove(rope);
                }

                foreach (var mount in Mounts.Where(m => m.Owner == p).ToArray())
                {
                    Remove(mount);
                }

                foreach (var j in p.Joints)
                {
                    World.DestroyConstraint(j);
                }

                foreach (var part in p.Parts)
                {
                    if (Held == part)
                    {
                        Held = null;
                    }

                    if (Pending == part)
                    {
                        Pending = null;
                    }

                    targets.Remove(part.Body);
                    World.DestroyBody(part.Body);
                }
                break;
        }
    }

    void Undo()
    {
        if (history.Count > 0)
        {
            Remove(history[^1]);
            Tell("UNDONE");
            return;
        }
        Tell("NOTHING TO UNDO");
    }

    internal void Attach(Aim hit, bool balloon)
    {
        if (Mounts.Count >= 80)
        {
            Tell("ATTACHMENT LIMIT");
            return;
        }
        if (hit is not { Prop: { } prop, Part: { } part })
        {
            return;
        }

        var inv = Quaternion.Conjugate(Rotation(part));
        var m = new Mount(prop, part, Transform(hit.Point - Position(part), inv),
            Transform(hit.Normal, inv), balloon, serial++);
        Mounts.Add(m);
        history.Add(m);
        Tell(balloon ? "LIFT OFF" : "THRUSTER ONLINE  /  T");
    }

    internal void Link(Part a, Part b)
    {
        var first = Owner(a);
        var second = Owner(b);
        if (first == second || Ropes.Count >= 40)
        {
            Tell("TRY A DIFFERENT PAIR");
            return;
        }
        EndTransit(first.Transit);
        EndTransit(second.Transit);
        var length = Distance(Position(a), Position(b));
        var joint = World.CreateDistanceConstraint(new(a.Body, b.Body, Position(a), Position(b), length, length));
        var rope = new Rope(first, a, second, b, joint);
        Ropes.Add(rope);
        history.Add(rope);
        Tell("DISTANCE LOCKED");
    }

    internal Prop Owner(Part part) => targets[part.Body].Prop;

    internal void Grab(Part part, float? range)
    {
        Freeze(Owner(part), false);
        Held = part;
        holdRotation = Rotation(part);
        Range = range ?? Clamp(Distance(Eye, Position(part)), 1.8f, 55);
        Play(Sound.Click);
    }

    internal void Feedback(Sound sound, float shake, float stop)
    {
        Shake = Max(Shake, shake);
        hitstop = Max(hitstop, stop);
        Play(sound);
    }

    void Tools(Orders o)
    {
        var context = new ToolContext(this);
        int count = Tool.Belt.Length;
        if (o.Select > 0 && o.Select <= count)
        {
            Equip(Tool.Belt[o.Select - 1]);
        }

        if (o.Wheel != 0)
        {
            if (Held != null)
            {
                Range = Clamp(Range + o.Wheel * (o.Sprint ? .085f : .85f), 1.8f, 55);
            }
            else
            {
                Equip(Tool.Belt[(Array.IndexOf(Tool.Belt, Equipped) + count - Sign(o.Wheel)) % count]);
            }
        }
        if (o.Cycle)
        {
            Equipped.Cycle(context);
        }

        if (o.Undo)
        {
            Undo();
        }

        if (o.Clear)
        {
            foreach (var p in Props.ToArray())
            {
                Remove(p);
            }

            history.Clear();
            Blue = Orange = null;
            Thrust = false;
            Tell("COURT CLEARED");
        }
        if (o.Power)
        {
            Thrust = !Thrust;
            Tell(Thrust ? "JETS ON" : "JETS OFF");
        }
        if (!Equipped.Holding(o) && !o.Primary && !o.Secondary)
        {
            Held = null;
        }

        if (!o.Left && !o.Right)
        {
            blocked = false;
        }

        if (blocked || !(o.Primary || o.Secondary || Equipped.Automatic && (o.Left || o.Right)))
        {
            return;
        }

        if (Equipped.Automatic && cooldown > 0)
        {
            return;
        }

        var hit = Trace();
        Recoil = 1;
        if (o.Primary)
        {
            foreach (var m in Mounts)
            {
                var delta = Balloon(m) - Eye;
                float d = Dot(delta, Forward);
                if (!m.Balloon || d < 0 || d > Distance(hit.Point, Eye) || (delta - Forward * d).Length() > .43f)
                {
                    continue;
                }

                Burst(Balloon(m), Flash.Rose, 22);
                Play(Sound.Pop);
                Remove(m);
                return;
            }
        }
        Equipped.Fire(context, hit, o.Secondary || !o.Primary && o.Right);
        if (Equipped.Automatic)
        {
            cooldown = .24f;
        }
    }

    static float Clamp(float x, float min, float max) => Math.Clamp(x, min, max);

    internal void Freeze(Prop prop, bool frozen)
    {
        bool capture = frozen && !prop.Frozen;
        prop.Frozen = frozen;
        foreach (var p in prop.Parts)
        {
            World.SetGravityFactor(p.Body, frozen ? 0 : 1);
            if (frozen)
            {
                if (capture)
                {
                    p.LockPoint = Position(p);
                    p.LockOrientation = Rotation(p);
                }
                else
                {
                    World.SetPositionAndRotation(p.Body, p.LockPoint, p.LockOrientation);
                }

                World.SetLinearVelocity(p.Body, Zero);
                World.SetAngularVelocity(p.Body, Zero);
                World.DeactivateBody(p.Body);
            }
            else
            {
                World.ActivateBody(p.Body);
            }
        }
    }

    public void Frame(float dt, Orders o)
    {
        ToastTime -= dt;
        Recoil = Max(0, Recoil - dt * 5);
        Shake = Max(0, Shake - dt * .7f);
        cooldown -= dt;
        if (Menu)
        {
            Held = null;
            return;
        }
        if (o.Fly)
        {
            Flying = !Flying;
            motion = Zero;
            World.SetCharacterVelocity(player, Zero);
            Tell(Flying ? "NOCLIP" : "ON FOOT");
        }
        if (o.Lift && Held == null && LiftPoint() is { } lift)
        {
            World.SetCharacterPosition(player, lift);
            World.SetCharacterVelocity(player, motion = Zero);
            Play(Sound.Warp);
        }
        if (o.Rotate && Held != null)
        {
            holdRotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Right, -o.Look.Y * 2)
                * Quaternion.CreateFromAxisAngle(UnitY, -o.Look.X * 2) * holdRotation);
        }
        else
        {
            Yaw += o.Look.X;
            Pitch = Clamp(Pitch + o.Look.Y, -1.54f, 1.54f);
        }

        if (o.Jump)
        {
            jumpBuffer = .13f;
        }

        Tools(o);
        hitstop -= dt;
        if (hitstop > 0)
        {
            return;
        }

        debt += dt;
        while (debt >= Tick)
        {
            debt -= Tick;
            Clock += Tick;
            Move(o);
            Simulate();
        }
    }

    Vector3? LiftPoint()
    {
        var p = World.GetCharacterPosition(player);
        int level = (int)Round((p.Y - .9f) / Plaza.Floor);
        float x = p.X < 0 ? -9 : 15;
        if (level < 0 || level > Plaza.Storeys ||
            Distance(p, new(x, level * Plaza.Floor + .9f, -19)) > 1.4f)
        {
            return null;
        }

        return new(x, (level + 1) % (Plaza.Storeys + 1) * Plaza.Floor + 1, -19);
    }

    void Move(Orders o)
    {
        jumpBuffer -= Tick;
        warpLock -= Tick;
        var pos = World.GetCharacterPosition(player);
        var flat = Cross(UnitY, Right);
        var wish = Right * o.Move.X + (Flying ? Forward : flat) * o.Move.Y;
        if (Flying)
        {
            wish += UnitY * ((o.Up ? 1 : 0) - (o.Down ? 1 : 0));
        }

        wish *= (o.Sprint ? 10 : 5.7f) * (Flying ? 1.9f : 1) / Max(1, wish.Length());
        if (pos.Y < -18 || pos.LengthSquared() > 180 * 180)
        {
            World.SetCharacterPosition(player, new(0, 1, 13));
            World.SetCharacterVelocity(player, motion = Zero);
            return;
        }
        if (Flying)
        {
            World.SetCharacterPosition(player, pos + wish * Tick);
            return;
        }
        bool ground = World.GetGroundState(player) == CharacterGroundState.OnGround;
        motion = Lerp(motion, wish, Tick * (ground ? 22 : 1.4f));
        if (ground && jumpBuffer > 0)
        {
            motion.Y = 7.5f;
            jumpBuffer = 0;
        }
        else
        {
            motion.Y = World.GetCharacterVelocity(player).Y;
        }

        if (WarpPlayer(pos))
        {
            return;
        }

        World.UpdateCharacter(player, Tick, motion with { Y = ground ? Max(0, motion.Y) : 0 });
        motion.Y = 0;
        if (!ground || wish.LengthSquared() < 1)
        {
            return;
        }

        float prev = Bob;
        Bob += Tick * wish.Length() * 2.05f;
        if ((int)(prev / PI) != (int)(Bob / PI))
        {
            Play(Sound.Step);
        }
    }
}
