using System.Numerics;
using Aibou.Physics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Aibou.Playground;

sealed class Gate(Vector3 point, Vector3 normal, Vector3 up, PhysicsBodyHandle panel)
{
    public readonly PhysicsBodyHandle Panel = panel;
    public readonly Vector3 Point = point;
    public readonly Vector3 Normal = normal;
    public readonly Vector3 Up = up;
    public readonly Vector3 Right = Cross(up, normal);
    public Quaternion Frame => Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateWorld(Zero, -Normal, Up));
    public Quaternion To(Gate exit) =>
        exit.Frame * Quaternion.CreateFromAxisAngle(UnitY, PI) * Quaternion.Conjugate(Frame);

    public float Signed(Vector3 position) => Dot(position - Point, Normal);

    public bool Contains(Vector3 position)
    {
        var local = position - Point;
        float x = Dot(local, Right) / 1.18f, y = Dot(local, Up) / 1.59f;
        return x * x + y * y < 1;
    }

    public bool Enter(Vector3 center, Vector3 velocity, float radius, out Vector3 offset)
    {
        var local = center - Point;
        float distance = Dot(local, Normal), approach = -Dot(velocity, Normal);
        offset = local - distance * Normal;
        return distance >= -.05f && distance <= radius + .055f + approach * Playground.Tick &&
            approach > .05f && Contains(center);
    }
}

sealed partial class Playground
{
    public Gate? Blue, Orange;

    internal void Place(Aim hit, bool blue)
    {
        if (!Map.Panels.Contains(hit.Body))
        {
            Tell("FIND A FLAT PANEL");
            return;
        }
        var n = Normalize(hit.Normal);
        var axis = Abs(n.Y) > .985f ? Cross(UnitY, Right) : UnitY;
        var up = Normalize(axis - n * Dot(n, axis));
        var center = hit.Point;
        if (Abs(n.Y) < .1f && center.Y < 1.66f)
        {
            center.Y = 1.66f;
        }

        var gate = new Gate(center, n, up, hit.Body);
        for (int i = 0; i < 12; ++i)
        {
            float angle = i * MathF.Tau / 12;
            var rim = center + gate.Right * (1.15f * Cos(angle)) + up * (1.55f * Sin(angle));
            if (World.TryRaycast(rim + n * .1f, -n, .2f, filter, out var sample) &&
                Map.Panels.Contains(sample.Body) && Dot(sample.Normal, n) > .99f)
            {
                continue;
            }

            Tell("NOT ENOUGH FLAT SPACE");
            return;
        }
        if ((blue ? Orange : Blue) is { } other && Distance(center, other.Point) < 2.6f)
        {
            Tell("GATES TOO CLOSE");
            return;
        }
        if (blue)
        {
            Blue = gate;
        }
        else
        {
            Orange = gate;
        }

        Play(blue ? Sound.Blue : Sound.Orange);
        Burst(center + n * .16f, blue ? Flash.Ice : Flash.Sun, 23);
    }

    void WarpEffect(Vector3 point)
    {
        Warps++;
        Play(Sound.Warp);
        Burst(point, Flash.Mint, 24, true);
    }

    bool WarpPlayer(Vector3 pos)
    {
        if (warpLock > 0 || Blue == null || Orange == null)
        {
            return false;
        }

        return Try(Blue, Orange) || Try(Orange, Blue);

        bool Try(Gate source, Gate exit)
        {
            float Radius(Gate g) => .32f + .55f * Abs(g.Normal.Y);
            if (!source.Enter(pos, motion, Radius(source) + .05f, out var offset))
            {
                return false;
            }

            var q = source.To(exit);
            Vector3 aim = Transform(Forward, q);
            Pitch = Clamp(Asin(Clamp(aim.Y, -1, 1)), -1.54f, 1.54f);
            Yaw = Atan2(aim.X, -aim.Z);
            var dest = exit.Point + Transform(offset, q) + exit.Normal * (Radius(exit) + .15f);
            World.SetCharacterPosition(player, dest);
            if (Held != null)
            {
                holdRotation = Quaternion.Normalize(q * holdRotation);
                HeldThrough = HeldThrough == null ? new(exit, source) : null;
            }
            motion = Transform(motion, q);
            World.SetCharacterVelocity(player, motion);
            warpLock = .24f;
            WarpEffect(dest);
            return true;
        }
    }

    internal void Burst(Vector3 center, Flash hue, int count, bool ring = false)
    {
        if (Sparks.Count > 300)
        {
            return;
        }

        if (ring)
        {
            Sparks.Add(new(center, Zero, .4f, hue, .1f, true));
        }

        for (int i = 0; i < count; i++)
        {
            var dir = new Vector3(random.NextSingle() - .5f, random.NextSingle() - .35f, random.NextSingle() - .5f);
            Sparks.Add(new(center, dir * (hue == Flash.Fire ? 16 : 9), .2f + .35f * random.NextSingle(),
                hue, hue == Flash.Fire ? .15f + .42f * random.NextSingle() : .04f + .06f * random.NextSingle()));
        }
    }

    void Blast(Prop bomb)
    {
        var center = Position(bomb.Root);
        Remove(bomb);
        Explosions++;
        Play(Sound.Boom);
        Burst(center, Flash.Fire, 42, true);
        Shake = Max(Shake, .27f * Clamp(1 - Distance(Eye, center) / 32, 0, 1));
        foreach (var actor in Props)
        {
            if (actor.Frozen)
            {
                continue;
            }

            foreach (var part in actor.Parts)
            {
                Vector3 delta = Position(part) - center;
                float falloff = 1 - delta.Length() / 9;
                if (falloff <= 0)
                {
                    continue;
                }

                if (actor.Item.Explosive && falloff > .32f)
                {
                    actor.Fuse = Min(.115f, actor.Fuse);
                }

                var direction = delta / Max(.1f, delta.Length()) + UnitY * .66f;
                World.AddImpulse(part.Body, direction * (falloff * 23 * part.Mass));
            }
        }
    }

    void Simulate()
    {
        for (int i = Sparks.Count - 1; i >= 0; i--)
        {
            var s = Sparks[i];
            s.Life -= Tick;
            if (s.Life <= 0)
            {
                Sparks.RemoveAt(i);
                continue;
            }
            if (s.Ring)
            {
                s.Size += Tick * 9;
            }
            else
            {
                s.Point += s.Velocity * Tick;
                s.Velocity -= UnitY * (Tick * 8);
            }
            Sparks[i] = s;
        }
        for (int i = Props.Count - 1; i >= 0; i--)
        {
            var p = Props[i];
            p.Fuse -= Tick;
            if (p.Fuse <= 0)
            {
                Blast(p);
                continue;
            }
            if (Position(p.Root).LengthSquared() > 180 * 180)
            {
                Remove(p);
                continue;
            }
            foreach (var part in p.Parts)
            {
                part.LastVelocity = World.GetLinearVelocity(part.Body);
            }
        }
        foreach (var m in Mounts)
        {
            if (m.Owner.Frozen || !(m.Balloon || Thrust))
            {
                continue;
            }

            var axis = Transform(m.Axis, Rotation(m.On));
            var force = (m.Balloon ? UnitY * 20 : -axis * 39) * m.Owner.Mass;
            World.AddForce(m.On.Body, force);
            if (m.Balloon)
            {
                continue;
            }

            World.AddAngularImpulse(m.On.Body, Cross(Anchor(m) - Position(m.On), force) * (Tick * .25f));
            if (Sparks.Count < 300 && random.NextSingle() < .28f)
            {
                Sparks.Add(new(Anchor(m) + axis * .4f, axis * 6, .18f, Flash.Fire, .16f));
            }
        }
        if (Held is { } held)
        {
            var target = Eye + Forward * Range;
            var orientation = holdRotation;
            if (HeldThrough is { } route)
            {
                target = route.Map(target);
                orientation = route.Turn * orientation;
            }
            var delta = target - Position(held);
            World.SetLinearVelocity(held.Body, delta * Min(17, 45 / Max(.1f, delta.Length())));
            var q = orientation * Quaternion.Conjugate(Rotation(held));
            World.SetAngularVelocity(held.Body, new Vector3(q.X, q.Y, q.Z) * (q.W < 0 ? -22 : 22));
        }
        PreparePassages();
        World.Step(Tick);
        FinishPassages();
        foreach (var prop in Props)
        {
            if (prop.Frozen && prop.Parts.Any(p => World.IsAwake(p.Body)))
            {
                Freeze(prop, true);
            }
        }

        impactTimer -= Tick;
        while (World.TryDequeueContactEvent(out var contact))
        {
            if (contact.Type != ContactEventType.Added)
            {
                continue;
            }

            Impact(contact.BodyA);
            Impact(contact.BodyB);
        }

        void Impact(PhysicsBodyHandle id)
        {
            if (!targets.TryGetValue(id, out var target))
            {
                return;
            }

            float speed = target.Part.LastVelocity.Length();
            if (speed > 11 && target.Prop.Item.Explosive)
            {
                target.Prop.Fuse = Min(.035f, target.Prop.Fuse);
            }

            if (impactTimer > 0 || speed < 3 || Distance(Position(target.Part), Eye) > 32)
            {
                return;
            }

            Play(target.Prop.Item.Impact);
            impactTimer = .085f;
        }
    }
}
