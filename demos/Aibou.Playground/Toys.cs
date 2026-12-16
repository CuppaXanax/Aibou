using System.Numerics;
using Aibou.Physics;
using static Aibou.Playground.Form;
using static Aibou.Playground.Paint;

namespace Aibou.Playground;

interface ISandboxToy
{
    string Name { get; }
    int Bodies => 1;
    float Clearance => .72f;
    bool Round => false;
    bool Explosive => false;
    Sound Impact => Sound.Hit;
    void Assemble(ToyBuilder builder);
    void Draw(Stage stage, Prop actor, Part part);
}

interface IRagdollSpawner : ISandboxToy
{
    Avatar Avatar { get; }
}

static class Item
{
    public static readonly ISandboxToy Crate = new Crate(), Beam = new Girder(false), Barrel = new Barrel(),
        Slime = new Slime(), Globe = new Globe(), Dummy = new Doll(Avatar.Mannequin, "MANNEQUIN"), Seesaw = new Girder(true);
    public static readonly ISandboxToy[] Catalog =
    [
        Crate, Beam, Barrel, Slime, Globe, Dummy,
        new Doll(Avatar.Seed, "SEED-SAN"), new Doll(Avatar.Orion, "ORION"),
        new Doll(Avatar.Fem, "VROID F"), new Doll(Avatar.Masc, "VROID M")
    ];
}

sealed class ToyBuilder(IPhysicsWorld3D world, Prop actor, Vector3 center, Vector3 speed)
{
    public Part Add(Vector3 half, float mass, Vector3 offset = default, bool sphere = false, float bounce = .13f)
    {
        var shape = sphere ? ColliderShape3D.Sphere(half.X) : ColliderShape3D.Box(half);
        var body = world.CreateBody(new(shape, BodyMotionType.Dynamic, center + offset,
            Quaternion.Identity, bounce, UseCcd: true, Mass: mass));
        var part = new Part(body, half, mass, actor.Parts.Count);
        actor.Parts.Add(part);
        if (speed != Vector3.Zero)
        {
            world.SetLinearVelocity(body, speed);
        }

        return part;
    }

    public void Pin(Part a, Part b, Vector3 pivot)
    {
        world.IgnoreCollision(a.Body, b.Body, true);
        var joint = world.CreatePointConstraint(new(a.Body, b.Body, center + pivot));
        world.SetJointDrive(joint, new(Quaternion.Identity, 45, 8, 14, JointDriveMode.Position));
        actor.Joints.Add(joint);
    }
}

sealed class Doll(Avatar avatar, string name) : IRagdollSpawner
{
    public string Name => name;
    public Avatar Avatar => avatar;
    public int Bodies => 6;
    public float Clearance => 1.06f;

    public static Vector3 RestOffset(int index) => index switch
    {
        0 => Vector3.Zero,
        1 => new(0, .63f, 0),
        2 or 4 => new(index == 2 ? -.42f : .42f, -.02f, 0),
        _ => new(index == 3 ? -.15f : .15f, -.665f, 0)
    };

    public void Assemble(ToyBuilder builder)
    {
        var torso = builder.Add(new(.28f, .34f, .18f), 4);
        var head = builder.Add(new(.29f), 1.3f, RestOffset(1), true);
        builder.Pin(torso, head, new(0, .34f, 0));
        for (int i = 2; i <= 4; i += 2)
        {
            int s = i == 2 ? -1 : 1;
            var arm = builder.Add(new(.12f, .33f, .126f), 1.3f, RestOffset(i));
            builder.Pin(torso, arm, new(s * .3f, .24f, 0));
            var leg = builder.Add(new(.123f, .325f, .145f), 1.3f, RestOffset(i + 1));
            builder.Pin(torso, leg, new(s * .15f, -.34f, 0));
        }
    }

    public void Draw(Stage stage, Prop actor, Part part)
    {
        var h = part.Half;
        if (part.Index == 1)
        {
            stage.Draw(Ball, actor.Tint(Peach), 0, 0, 0, .301f, .305f, .29f);
            stage.Draw(Ball, Marine, 0, .117f, -.064f, .34f, .258f, .32f);
            for (int s = -1; s <= 1; s += 2)
            {
                stage.Draw(Ball, Ink, s * .102f, -.024f, .272f, .03f, .062f, .02f);
                stage.Draw(Ball, Paper, s * .102f, -.002f, .294f, .013f, .016f, .011f);
                stage.Draw(Ball, Blossom, s * .152f, -.091f, .237f, .041f, .021f, .013f);
                stage.Draw(Cone, Marine, s * .192f, .32f, -.074f, .125f, .163f, .108f, -.37f * s);
                stage.Draw(Ball, Gold, s * .292f, 0, 0, .052f, .113f, .1f);
            }
        }
        else
        {
            stage.Draw(Box, actor.Tint(part.Index < 4 ? Lagoon : Marine), 0, 0, 0, h.X, h.Y, h.Z);
            if (part.Index == 0)
            {
                stage.Draw(Box, Scarlet, 0, .27f, 0, .31f, .079f, .2f);
                stage.Draw(Box, Gold, 0, .086f, .188f, .088f, .088f, .012f, .785f);
            }
            else
            {
                stage.Draw(Ball, part.Index >= 4 ? Paper : Peach, 0, -.26f, .027f, h.X * 1.1f, .126f, h.Z * 1.18f);
            }
        }
    }
}

sealed class Crate : ISandboxToy
{
    public string Name => "WOOD CRATE";
    public void Assemble(ToyBuilder builder) => builder.Add(new(.5f), 6);
    public void Draw(Stage stage, Prop actor, Part part)
    {
        stage.Draw(Box, actor.Tint(Cedar), 0, 0, 0, .485f, .485f, .485f);
        for (int i = 0; i < 4; i++)
        {
            stage.Draw(Box, Sand, 0, 0, .495f, .056f, .59f, .02f, .785f);
            for (int s = -1; s <= 1; s += 2)
            {
                stage.Draw(Box, Sand, .45f * s, 0, .493f, .053f, .5f, .028f);
                stage.Draw(Box, Sand, 0, .45f * s, .492f, .4f, .051f, .026f);
            }
            stage.Turn(MathF.PI / 2);
        }
    }
}

sealed class Girder(bool board) : ISandboxToy
{
    public string Name => board ? "SEESAW" : "STEEL BEAM";
    public float Clearance => board ? 3.2f : 1.7f;
    public void Assemble(ToyBuilder builder) => builder.Add(board ? new(3, .12f, .86f) : new(1.6f, .16f, .25f), board ? 9 : 12);
    public void Draw(Stage stage, Prop actor, Part part)
    {
        var h = part.Half;
        stage.Draw(Box, actor.Tint(Steel), 0, 0, 0, h.X, h.Y, h.Z);
        for (int s = -1; s <= 1; s += 2)
        {
            stage.Draw(Box, Gold, (h.X - .15f) * s, 0, 0, .12f, h.Y + .01f, h.Z + .01f);
        }
    }
}

sealed class Barrel : ISandboxToy
{
    public string Name => "BARREL";
    public bool Explosive => true;
    public void Assemble(ToyBuilder builder) => builder.Add(new(.42f, .68f, .42f), 8);
    public void Draw(Stage stage, Prop actor, Part part)
    {
        stage.Draw(Drum, actor.Tint(Scarlet), 0, 0, 0, .446f, .68f, .446f);
        for (int i = -1; i <= 1; i++)
        {
            stage.Draw(Drum, i == 0 ? Gold : Marine, 0, i * .61f, 0, .46f, i == 0 ? .17f : .052f, .46f);
        }

        stage.Draw(Box, Ink, 0, 0, .46f, .108f, .108f, .023f, .785f);
        stage.Draw(Drum, actor.Fuse < 2 ? Amber : Steel, .22f, .705f, 0, .083f, .042f, .083f);
    }
}

sealed class Globe : ISandboxToy
{
    public string Name => "BIG ORB";
    public bool Round => true;
    public float Clearance => 1.45f;
    public void Assemble(ToyBuilder builder) => builder.Add(new(1.32f), 16, sphere: true, bounce: .58f);
    public void Draw(Stage stage, Prop actor, Part part)
    {
        stage.Draw(Ball, actor.Tint(Lilac), 0, 0, 0, 1.32f, 1.32f, 1.32f);
        stage.Draw(Ring, Lamp, 0, 0, 0, 1.41f, 3, 1.41f, .56f);
    }
}

sealed class Slime : ISandboxToy
{
    public string Name => "JELLY";
    public bool Round => true;
    public Sound Impact => Sound.Bounce;
    public void Assemble(ToyBuilder builder) => builder.Add(new(.61f), 3, sphere: true, bounce: .92f);
    public void Draw(Stage stage, Prop actor, Part part)
    {
        stage.Draw(Ball, actor.Tint(Jelly), 0, 0, 0, .62f, .59f, .62f);
        for (int s = -1; s <= 1; s += 2)
        {
            stage.Draw(Ball, Ink, .19f * s, .045f, .593f, .048f, .092f, .035f);
            stage.Draw(Ball, Blossom, .31f * s, -.08f, .522f, .08f, .043f, .046f);
        }
        stage.Draw(Ball, Paper, -.19f, .36f, .455f, .089f, .055f, .04f, .45f);
    }
}
