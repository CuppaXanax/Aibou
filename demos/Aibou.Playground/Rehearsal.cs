using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Aibou.Playground;

sealed partial class Playground
{
    public void Camera(Vector3 eye, Vector3 target)
    {
        World.SetCharacterPosition(player, eye - UnitY * .72f);
        World.SetCharacterVelocity(player, motion = Zero);
        LookAt(target);
    }

    public void LookAt(Vector3 target)
    {
        Vector3 d = Normalize(target - Eye);
        Yaw = Atan2(d.X, -d.Z);
        Pitch = Asin(d.Y);
    }

    public void Rehearse()
    {
        int checks = 0;
        void Check(bool pass, string name)
        {
            if (!pass)
            {
                throw new InvalidOperationException($"Rehearsal failed: {name}");
            }

            Console.WriteLine($"  OK  {name}");
            checks++;
        }
        void Step(int ticks, Orders orders = default)
        {
            for (int i = 0; i < ticks; i++)
            {
                Frame(Tick, orders);
            }
        }
        void Click(bool right = false) => Frame(Tick, new(Primary: !right, Secondary: right, Left: !right, Right: right));
        void AimAt(Prop prop) => LookAt(Position(prop.Root));
        Step(90);
        Check(Props.Count >= 20 && Eye.Y is > 1.5f and < 1.8f, $"Jolt courtyard: {World.BodyCount} bodies, eye {Eye.Y:F2}");
        Frame(Tick, new(Jump: true));
        Step(25);
        Check(Eye.Y > 2.4f, $"jump: eye {Eye.Y:F2}");
        Step(140);
        Frame(Tick, new(Fly: true));
        Step(60, new(Up: true, Sprint: true));
        Check(Flying && Eye.Y > 10, "noclip climb");
        Frame(Tick, new(Fly: true));
        Camera(new(-9, 1.65f, -19), new(-9, 1.65f, -22));
        for (int i = 0; i < Plaza.Storeys; i++)
        {
            Frame(Tick, new(Lift: true));
        }

        Check(OnLift && Eye.Y > Plaza.Floor * Plaza.Storeys, "tower lift to roof");
        Frame(Tick, new(Lift: true));
        Check(OnLift && Eye.Y < 2, "lift return to lobby");
        Camera(new(0, 1.64f, 13), new(0, 1.64f, 5));
        Frame(Tick, new(Clear: true));
        int empty = World.BodyCount;
        void Fixture(string name, Vector3 origin, Vector3 direction, float distance)
        {
            Check(World.TryRaycast(origin, direction, distance, filter, out var hit) &&
                hit.Body == Map.FixtureBody, $"static collision: {name}");
        }
        Fixture("tree trunk", new(11, 1, 19), UnitZ, 2);
        Fixture("street lamp", new(16, 1, 6), UnitX, 1.1f);
        Fixture("bench", new(20.5f, 2, 9), -UnitY, 1.6f);
        Fixture("planter", new(19, .5f, 11.34f), UnitX, 1.6f);
        Fixture("hedge", new(26, 1, 12), UnitX, 3);
        Fixture("balcony rail cap", new(-12, 6, -15.12f), -UnitY, 1.4f);
        Fixture("roof fascia", new(-12, 18.65f, -14), -UnitZ, 1);
        Fixture("pond rim", new(5.81f, 1, -10), -UnitY, .85f);
        Camera(new(17, 1.62f, 8), new(17, 1.62f, 6));
        Step(75, new(Move: new(0, 1), Sprint: true));
        Check(Eye.Z is > 6.28f and < 6.55f, "sprinting capsule stopped by lamp");
        Camera(new(0, 1.64f, 13), new(0, 1.64f, 5));
        foreach (var layout in new[] { new Layout(1024, 768), new Layout(2560, 1080) })
        {
            var pixel = (layout.Origin + new Vector2(491, 253)) * layout.Scale;
            Check(Hud.HitTest(layout.ToCatalog(pixel)) == 7, $"catalog at {layout.Width}x{layout.Height}");
        }
        for (int i = 6; i < 10; ++i)
        {
            Choose(i);
            Check(Props.Single().Avatar == (Avatar)(i - 5) && World.ConstraintCount == 5,
                $"catalog rig: {Props.Single().Avatar}");
            Frame(Tick, new(Undo: true));
        }
        Choose(5);
        Check(World.BodyCount == empty + 6 && World.ConstraintCount == 5, "menu spawns articulated dummy");
        Frame(Tick, new(Undo: true));
        Check(World.BodyCount == empty && World.ConstraintCount == 0, "undo removes every limb and joint");
        var crate = Spawn(Item.Crate, new(0, 3, 7));
        Step(115);
        Check(Abs(Position(crate.Root).Y - .5f) < .08f, "drop onto concrete");
        AimAt(crate);
        Click();
        Check(Held == crate.Root, "raycast grab");
        Frame(Tick, new(Look: new(0, .48f), Wheel: -2, Left: true));
        Frame(Tick, new(Look: new(.4f, 0), Rotate: true, Left: true));
        Step(65, new(Left: true));
        Check(Position(crate.Root).Y > 2.3f && Abs(Rotation(crate.Root).Y) > .2f, "drag, range and rotation");
        Frame(Tick, new(Secondary: true, Left: true, Right: true));
        var locked = Position(crate.Root);
        World.AddImpulse(crate.Root.Body, new(5, -7, 1));
        Step(80);
        Check(crate.Frozen && Distance(locked, Position(crate.Root)) < .01f, "freeze resists impulses");
        AimAt(crate);
        Click(true);
        Step(2);
        Check(!crate.Frozen, "thaw");
        Equip(Tool.Gravity);
        Click(true);
        Step(25, new(Right: true));
        Check(Held != null && Distance(Eye, Position(crate.Root)) < 3.6f, "gravity hover");
        Click();
        Check(World.GetLinearVelocity(crate.Root.Body).Length() > 28, "gravity punt");
        Step(12);
        Remove(crate);
        Equip(Tool.Portal);
        Camera(new(13, 1.64f, 4), new(13, 1.24f, -4.5f));
        Click();
        Check(Blue != null && Blue.Normal.Y is > .9f and < .99f, "ramp gate");
        Frame(Tick, new(Cycle: true));
        Check(Blue == null, "clear gates");
        Camera(new(0, 1.64f, 13), new(0, 0, 7));
        Click();
        LookAt(new(0, 2, -26.5f));
        Click(true);
        Check(Blue != null && Orange != null, "floor / wall gates");
        var falling = Spawn(Item.Crate, Blue!.Point + UnitY * .61f, new(0, -12, 0));
        World.SetAngularVelocity(falling.Root.Body, UnitY * 2);
        Step(5);
        var before = Position(falling.Root);
        var incoming = World.GetLinearVelocity(falling.Root.Body);
        var spin = World.GetAngularVelocity(falling.Root.Body);
        Check(Warps == 0 && Blue.Signed(before) is > 0 and < .15f && falling.Twin != null,
            "falling crate straddles before center crossing");
        Step(1);
        var v = World.GetLinearVelocity(falling.Root.Body);
        Check(Warps == 1 && Orange!.Signed(Position(falling.Root)) is > 0 and < .1f &&
            Distance(v, Transform(incoming, Blue.To(Orange))) < .15f &&
            Distance(World.GetAngularVelocity(falling.Root.Body), Transform(spin, Blue.To(Orange))) < .02f &&
            falling.Twin?.Entry == Orange,
            $"center handoff: {incoming.Length():F2} -> {v.Length():F2} m/s, no clearance jump");
        Step(8);
        Check(falling.Transit == null, "exit twin retires after trailing edge clears");
        Remove(falling);
        Camera(Blue.Point + UnitY * 1.7f, Blue.Point);
        motion = -UnitY * 13;
        World.SetCharacterVelocity(player, motion);
        Step(1);
        Check(Warps == 2 && Eye.Z < -24 && motion.Z > 12, "player momentum and view");
        Camera(new(0, 1.65f, 13), Zero);
        var doll = Spawn(Item.Catalog[7], Blue.Point + UnitY * 1.05f, -UnitY * 9);
        Step(16);
        Check(Warps == 3 && doll.Parts.All(p => Position(p).Z < -21), "all six limbs warp together");
        Check(doll.Twin?.Entry == Orange, "articulated trailing limbs still straddle");
        Step(18);
        World.AddImpulse(doll.Parts[2].Body, new(6, 11, 3));
        Step(360);
        var span = doll.Parts.Max(p => Distance(Position(p), Position(doll.Root)));
        Check(span < 1.15f && span > .3f, $"joint stability: max center span {span:F3} m");
        Remove(doll);
        Equip(Tool.Phys);
        var wall = Orange!;
        Camera(new(0, 1.6f, -21.5f), new(0, 1.6f, -26.5f));
        var heldBox = Spawn(Item.Crate, new(0, 1.6f, -25.5f));
        Click();
        Frame(Tick, new(Left: true, Wheel: 1));
        Step(50, new(Left: true));
        var half = Position(heldBox.Root);
        var pose = Matrix4x4.CreateFromQuaternion(Rotation(heldBox.Root)) * Matrix4x4.CreateTranslation(half);
        var turn = wall.To(Blue);
        var expectedPose = Matrix4x4.CreateFromQuaternion(turn * Rotation(heldBox.Root)) *
            Matrix4x4.CreateTranslation(Blue.Point + Transform(half - wall.Point, turn));
        Check(Held == heldBox.Root && Warps == 3 && wall.Signed(half) is > .12f and < .18f &&
            heldBox.Twin is { } ghost &&
            Distance((pose * ghost.Matrix).Translation, expectedPose.Translation) < .0001f &&
            Distance(TransformNormal(UnitX, pose * ghost.Matrix), TransformNormal(UnitX, expectedPose)) < .0001f &&
            Distance(TransformNormal(UnitY, pose * ghost.Matrix), TransformNormal(UnitY, expectedPose)) < .0001f,
            $"PhysGun holds partial crate with exact rotated exit twin (depth {wall.Signed(half):F3})");
        for (int i = 0; i < 4; i++)
        {
            Frame(Tick, new(Left: true, Sprint: true, Wheel: 1));
        }

        Step(45, new(Left: true));
        Check(Held == heldBox.Root && HeldThrough?.Entry == wall && Warps == 4 &&
            Blue.Signed(Position(heldBox.Root)) is > .15f and < .21f &&
            World.GetLinearVelocity(heldBox.Root.Body).Length() < .1f, "held center crosses smoothly and settles");
        for (int i = 0; i < 4; i++)
        {
            Frame(Tick, new(Left: true, Sprint: true, Wheel: -1));
        }

        Step(45, new(Left: true));
        Check(Held == heldBox.Root && HeldThrough == null && Warps == 5 && Distance(Position(heldBox.Root), half) < .01f,
            "reverse traversal keeps grab and restores target");
        Blue = Orange = null;
        Step(1);
        World.SetLinearVelocity(heldBox.Root.Body, -wall.Normal * 6);
        Step(20);
        Check(heldBox.Transit == null && wall.Signed(Position(heldBox.Root)) > .48f, "closing gate restores wall collision");
        Remove(heldBox);
        Camera(new(0, 1.65f, 13), Zero);
        Equip(Tool.Builder);
        var box = Spawn(Item.Crate, new(0, .51f, 8));
        AimAt(box);
        Click();
        Frame(Tick, new(Power: true));
        Step(35);
        Check(Mounts.Count == 1 && Distance(Position(box.Root), new(0, .51f, 8)) > .65f, "thruster acceleration");
        Remove(box);
        Mode = Mode.Balloon;
        var balloon = Spawn(Item.Crate, new(0, .5f, 8));
        AimAt(balloon);
        Click();
        Step(100);
        Check(Position(balloon.Root).Y > 2, "balloon lift");
        LookAt(Balloon(Mounts.Single()));
        Click();
        Check(Mounts.Count == 0, "balloon pop");
        Mode = Mode.Tether;
        var second = Spawn(Item.Crate, new(-2, .5f, 8));
        AimAt(balloon);
        Click();
        AimAt(second);
        Click();
        Check(Ropes.Count == 1 && World.ConstraintCount == 1, "two-click distance lock");
        Frame(Tick, new(Undo: true));
        Check(World.ConstraintCount == 0, "undo link");
        Spawn(Item.Barrel, new(1, .7f, 6)).Fuse = .03f;
        Spawn(Item.Barrel, new(2.5f, .7f, 6));
        Step(32);
        Check(Explosions == 2, "barrel chain");
        Frame(Tick, new(Clear: true));
        Check(World.BodyCount == empty && Mounts.Count + Ropes.Count == 0, "cleanup");
        Equip(Tool.Chaos);
        Camera(new(0, 1.62f, 13), new(0, 1.62f, 5));
        Click();
        Check(Props.Single().Item == Item.Slime && World.GetLinearVelocity(Props[0].Root.Body).Z < -22, "slime launch");
        Step(36);
        Click(true);
        Check(Props.Last().Item == Item.Barrel && Props.Last().Fuse < 1.2f, "armed barrel launch");
        Frame(Tick, new(Clear: true));
        Console.WriteLine($"Rehearsal passed: {checks} checks at 120 Hz.");
    }
}
