using System.Numerics;

namespace Aibou.Playground;

interface ITool
{
    string Name { get; }
    Paint Accent { get; }
    int Teeth { get; }
    string Hint(bool pad, bool held);
    bool Holding(Orders input) => false;
    bool Automatic => false;
    void Cycle(ToolContext context) { }
    void Fire(ToolContext context, Aim hit, bool secondary);
}

static class Tool
{
    public static readonly ITool Phys = new Tractor(), Gravity = new Gravity(), Portal = new Portals(),
        Builder = new Workshop(), Chaos = new Chaos();
    public static readonly ITool[] Belt = [Phys, Gravity, Portal, Builder, Chaos];
}

readonly struct ToolContext(Playground sandbox)
{
    public Part? Held => sandbox.Held;
    public Vector3 AimDirection => sandbox.Forward;
    public Prop Owner(Part part) => sandbox.Owner(part);
    public void Grab(Part part, float? range = null) => sandbox.Grab(part, range);
    public void Release() => sandbox.Held = null;
    public void Freeze(Prop target, bool frozen) => sandbox.Freeze(target, frozen);
    public void Impulse(Part part, Vector3 impulse) => sandbox.World.AddImpulse(part.Body, impulse);
    public void Burst(Part part, Flash hue, int count, bool ring = false) => sandbox.Burst(sandbox.Position(part), hue, count, ring);
    public void Feedback(Sound sound, float shake = 0, float stop = 0) => sandbox.Feedback(sound, shake, stop);
    public void Place(Aim hit, bool blue) => sandbox.Place(hit, blue);
    public void ClearGates()
    {
        sandbox.Blue = sandbox.Orange = null;
        sandbox.Tell("GATES CLOSED");
    }
    public void Launch(ISandboxToy toy, bool fast = true) => sandbox.Launch(toy, fast);
    public Mode Mode => sandbox.Mode;
    public Part? Pending { get => sandbox.Pending; set => sandbox.Pending = value; }
    public void Attach(Aim hit, bool balloon) => sandbox.Attach(hit, balloon);
    public void Link(Part first, Part second) => sandbox.Link(first, second);
    public void Tell(string text) => sandbox.Tell(text);
    public void Delete(Prop prop, Vector3 point)
    {
        sandbox.Burst(point, Flash.Rose, 32);
        sandbox.Remove(prop);
        sandbox.Play(Sound.Pop);
    }
    public void ResetLink(bool cycle)
    {
        sandbox.Pending = null;
        if (!cycle)
        {
            sandbox.Tell("CANCELLED");
            return;
        }
        sandbox.Mode = (Mode)(((int)sandbox.Mode + 1) % Workshop.Modes.Length);
        sandbox.Play(Sound.Click);
    }
}

sealed class Tractor : ITool
{
    public string Name => "PHYS GUN";
    public Paint Accent => Paint.Cyan;
    public int Teeth => 3;
    public bool Holding(Orders input) => input.Left;
    public string Hint(bool pad, bool held) => held ? pad ? "LB RB RANGE  LS FINE  RS ROTATE" : "WHEEL RANGE  SHIFT FINE  E ROTATE"
        : pad ? "RT GRAB   LT FREEZE" : "LMB GRAB   RMB FREEZE";
    public void Fire(ToolContext context, Aim hit, bool secondary)
    {
        if (!secondary)
        {
            if (hit.Part != null)
            {
                context.Grab(hit.Part);
            }

            return;
        }
        var target = context.Held is { } held ? context.Owner(held) : hit.Prop;
        if (target == null)
        {
            return;
        }

        context.Freeze(target, !target.Frozen);
        context.Release();
        context.Feedback(Sound.Freeze);
        context.Burst(target.Root, Flash.Ice, 18);
    }
}

sealed class Gravity : ITool
{
    public string Name => "GRAVITY";
    public Paint Accent => Paint.Amber;
    public int Teeth => 4;
    public bool Holding(Orders input) => input.Right;
    public string Hint(bool pad, bool held) => pad ? "LT PULL   RT PUNT" : "RMB PULL   LMB PUNT";
    public void Fire(ToolContext context, Aim hit, bool secondary)
    {
        if (secondary)
        {
            if (hit.Part != null)
            {
                context.Grab(hit.Part, 3.2f);
            }

            return;
        }
        var p = context.Held ?? hit.Part;
        if (p == null)
        {
            return;
        }

        var owner = context.Owner(p);
        context.Freeze(owner, false);
        context.Release();
        foreach (var part in owner.Parts)
        {
            context.Impulse(part, (context.AimDirection * 34 + Vector3.UnitY * 4) * part.Mass);
        }

        if (owner.Item.Explosive)
        {
            owner.Fuse = .68f;
        }

        context.Burst(p, Flash.Sun, 26, true);
        context.Feedback(Sound.Punt, .13f, .045f);
    }
}

sealed class Portals : ITool
{
    public string Name => "PORTALS";
    public Paint Accent => Paint.Lilac;
    public int Teeth => 2;
    public string Hint(bool pad, bool held) => pad ? "RT BLUE  LT GOLD  X CLEAR" : "LMB BLUE  RMB GOLD  R CLEAR";
    public void Cycle(ToolContext context) => context.ClearGates();
    public void Fire(ToolContext context, Aim hit, bool secondary) => context.Place(hit, !secondary);
}

sealed class Workshop : ITool
{
    public static readonly string[] Modes = ["THRUSTER", "BALLOON", "TETHER", "REMOVER", "DUPLICATE"];
    public string Name => "TOOL GUN";
    public Paint Accent => Paint.Pink;
    public int Teeth => 0;
    public string Hint(bool pad, bool held) => pad ? "RT BUILD  X MODE  UP JETS" : "LMB BUILD  R MODE  T JETS";
    public void Cycle(ToolContext context) => context.ResetLink(true);
    public void Fire(ToolContext context, Aim hit, bool secondary)
    {
        if (secondary)
        {
            context.ResetLink(false);
            return;
        }
        if (hit is not { Prop: { } prop, Part: { } part })
        {
            context.Tell("AIM AT A PROP");
            return;
        }
        switch (context.Mode)
        {
            case Mode.Thruster:
            case Mode.Balloon:
                context.Attach(hit, context.Mode == Mode.Balloon);
                break;
            case Mode.Tether:
                if (context.Pending == null)
                {
                    context.Pending = part;
                    context.Tell("PICK THE OTHER END");
                    return;
                }
                context.Link(context.Pending, part);
                context.Pending = null;
                break;
            case Mode.Remove:
                context.Delete(prop, hit.Point);
                break;
            case Mode.Duplicate:
                context.Launch(prop.Item, false);
                break;
        }
    }
}

sealed class Chaos : ITool
{
    public string Name => "CHAOS";
    public Paint Accent => Paint.Jelly;
    public int Teeth => 6;
    public bool Automatic => true;
    public string Hint(bool pad, bool held) => pad ? "RT SLIME   LT BARREL" : "LMB SLIME   RMB BARREL";
    public void Fire(ToolContext context, Aim hit, bool secondary) => context.Launch(secondary ? Item.Barrel : Item.Slime);
}
