using System.Numerics;
using static System.MathF;
using static System.Numerics.Vector3;

namespace Aibou.Playground;

readonly record struct Passage(Gate Entry, Gate Exit)
{
    public Passage Reverse => new(Exit, Entry);
    public Quaternion Turn => Entry.To(Exit);
    public Vector3 Map(Vector3 point) => Exit.Point + Transform(point - Entry.Point, Turn);
    public Matrix4x4 Matrix => Matrix4x4.CreateFromQuaternion(Turn) * Matrix4x4.CreateTranslation(Map(Zero));
}

// One physical island, even while both halves are visible. The driver is the prop
// that approached the aperture, not whichever ragdoll limb happens to touch first.
sealed class Transit(Prop driver, Passage route)
{
    public readonly Prop Driver = driver;
    public readonly HashSet<Prop> Members = [driver];
    public Passage Route = route;
    public bool Overlapping;
}

sealed partial class Playground
{
    public Passage? HeldThrough { get; private set; }

    bool Inside(Transit transit)
    {
        var route = transit.Route;
        if (!(route.Entry == Blue && route.Exit == Orange || route.Entry == Orange && route.Exit == Blue))
        {
            return false;
        }

        foreach (var member in transit.Members)
        {
            if (!route.Entry.Contains(Position(member.Root)) || member.Frozen && transit.Members.Count > 1)
            {
                return false;
            }
        }

        return true;
    }

    float Gap(Prop actor, Gate gate, bool predict)
    {
        float nearest = float.PositiveInfinity;
        foreach (var part in actor.Parts)
        {
            float extent = actor.Item.Round ? part.Half.X :
                Dot(part.Half, Vector3.Abs(Transform(gate.Normal, Quaternion.Conjugate(Rotation(part)))));
            float gap = gate.Signed(Position(part)) - extent;
            if (predict)
            {
                gap += Tick * Min(0, Dot(World.GetLinearVelocity(part.Body), gate.Normal));
            }

            nearest = Min(nearest, gap);
        }
        return nearest;
    }

    void PanelCollision(Transit transit, bool ignore)
    {
        foreach (var actor in transit.Members)
        {
            foreach (var part in actor.Parts)
            {
                World.IgnoreCollision(part.Body, transit.Route.Entry.Panel, ignore);
            }
        }
    }

    void EndTransit(Transit? transit)
    {
        if (transit == null)
        {
            return;
        }

        PanelCollision(transit, false);
        foreach (var actor in transit.Members)
        {
            actor.Transit = null;
        }
    }

    void CloseAperture(Transit transit)
    {
        // If a portal closes or the center leaves its rim, restore the wall
        // with the island in front rather than deeply embedded in the panel.
        var gate = transit.Route.Entry;
        float depth = 0;
        foreach (var member in transit.Members)
        {
            depth = Max(depth, -Gap(member, gate, false));
        }

        if (depth > 0)
        {
            var shift = gate.Normal * (depth + .005f);
            foreach (var member in transit.Members)
            {
                foreach (var part in member.Parts)
                {
                    if (member.Frozen)
                    {
                        part.LockPoint += shift;
                    }

                    World.SetPositionAndRotation(part.Body, Position(part) + shift, Rotation(part));
                }
            }
        }
        EndTransit(transit);
    }

    void PreparePassages()
    {
        foreach (var actor in Props)
        {
            if (actor.Transit is { } active)
            {
                if (active.Driver != actor || Inside(active))
                {
                    continue;
                }

                CloseAperture(active);
            }
            if (Blue == null || Orange == null || actor.Frozen || actor.Item == Item.Seesaw)
            {
                continue;
            }

            if (!TryOpen(actor, Blue, Orange))
            {
                TryOpen(actor, Orange, Blue);
            }
        }
    }

    bool TryOpen(Prop actor, Gate entry, Gate exit)
    {
        var center = Position(actor.Root);
        if (entry.Signed(center) < 0 || !entry.Contains(center) || Gap(actor, entry, true) > .045f)
        {
            return false;
        }

        if (!World.IsAwake(actor.Root.Body) && Gap(actor, entry, false) >= -.01f)
        {
            return false;
        }

        var transit = new Transit(actor, new(entry, exit));
        int count;
        do
        {
            count = transit.Members.Count;
            foreach (var rope in Ropes)
            {
                if (transit.Members.Contains(rope.First))
                {
                    transit.Members.Add(rope.Second);
                }

                if (transit.Members.Contains(rope.Second))
                {
                    transit.Members.Add(rope.First);
                }
            }
        } while (count != transit.Members.Count);
        foreach (var member in transit.Members)
        {
            if (member.Frozen || member.Item == Item.Seesaw || member.Transit != null ||
                !entry.Contains(Position(member.Root)) || entry.Signed(Position(member.Root)) < 0)
            {
                return false;
            }
        }

        foreach (var member in transit.Members)
        {
            member.Transit = transit;
        }

        PanelCollision(transit, true);
        return true;
    }

    void FinishPassages()
    {
        foreach (var actor in Props)
        {
            if (actor.Transit is not { } transit || transit.Driver != actor)
            {
                continue;
            }

            if (!Inside(transit))
            {
                CloseAperture(transit);
                continue;
            }
            if (!actor.Frozen && transit.Route.Entry.Signed(Position(actor.Root)) < 0)
            {
                Handoff(transit);
            }

            float gap = float.PositiveInfinity;
            foreach (var member in transit.Members)
            {
                gap = Min(gap, Gap(member, transit.Route.Entry, false));
            }

            transit.Overlapping = gap < 0;
            if (gap > .045f)
            {
                EndTransit(transit);
            }
        }
    }

    void Handoff(Transit transit)
    {
        var route = transit.Route;
        var turn = route.Turn;
        PanelCollision(transit, false);
        foreach (var actor in transit.Members)
        {
            foreach (var part in actor.Parts)
            {
                var v = Transform(World.GetLinearVelocity(part.Body), turn);
                var w = Transform(World.GetAngularVelocity(part.Body), turn);
                World.SetPositionAndRotation(part.Body, route.Map(Position(part)), Quaternion.Normalize(turn * Rotation(part)));
                World.SetLinearVelocity(part.Body, v);
                World.SetAngularVelocity(part.Body, w);
                if (Held == part)
                {
                    HeldThrough = HeldThrough == route.Reverse ? null : route;
                }
            }
        }
        // Reverse immediately: pulling back through the same plane needs no cooldown.
        transit.Route = route.Reverse;
        PanelCollision(transit, true);
        WarpEffect(Position(transit.Driver.Root));
    }
}
