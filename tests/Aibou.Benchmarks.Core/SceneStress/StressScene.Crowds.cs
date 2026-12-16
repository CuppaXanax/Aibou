using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Vfx;

namespace Aibou.Benchmarks.Core;

public sealed partial class StressScene
{
    public void ValidateCharacterFraming()
    {
        if (CharacterCount == 0) return;
        int count = 0;
        foreach (ref readonly var actor in _scene.GetInstancesSpan())
        {
            if (!actor.Active || !actor.Deformation.IsValid) continue;
            var center = actor.WorldMatrix.Translation + Vector3.UnitY;
            var clip = Vector4.Transform(new Vector4(center, 1), _scene.Camera.ViewProjectionMatrix);
            if (clip.Z > 0 && clip.Z < clip.W && MathF.Abs(clip.X) < clip.W && MathF.Abs(clip.Y) < clip.W)
                count++;
        }
        if (count != CharacterCount)
            throw new InvalidOperationException($"Only {count}/{CharacterCount} character centers inside the view.");
    }

    private void Characters(bool knights)
    {
        // Rigid weights per armor segment; every actor has an independent animation instance and palette.
        Vector3[] pivots = [Vector3.Zero, new(0, 1.28f, 0), new(-.32f, 1.1f, 0), new(.32f, 1.1f, 0),
            new(-.16f, .62f, 0), new(.16f, .62f, 0)];
        var joints = new SkeletonJoint[pivots.Length];
        for (int i = 0; i < joints.Length; i++)
            joints[i] = new SkeletonJoint
            {
                Name = $"Segment{i}", ParentIndex = i == 0 ? -1 : 0,
                InverseBindMatrix = Matrix4x4.CreateTranslation(-pivots[i]),
                RestLocalTransform = new Transform(pivots[i], Quaternion.Identity, Vector3.One)
            };
        var skeleton = _content.RegisterSkeleton(new AibouSkeleton { Joints = joints });
        var clips = new AssetHandle<AibouAnimationClip>[16];
        for (int i = 0; i < clips.Length; i++)
        {
            float period = (knights ? 1.6f : .85f) + i * .017f;
            var channels = new JointAnimationChannel[joints.Length];
            for (int j = 0; j < joints.Length; j++)
            {
                var rotations = new Quaternion[9];
                var positions = new Vector3[9];
                for (int k = 0; k < rotations.Length; k++)
                {
                    float a = MathF.Tau * (k / 8f + i / 16f);
                    float swing = MathF.Sin(a) * (j is 2 or 5 ? 1 : -1);
                    rotations[k] = j switch
                    {
                        0 => Quaternion.Identity,
                        1 => Quaternion.CreateFromAxisAngle(Vector3.UnitY, swing * .23f),
                        _ => Quaternion.CreateFromAxisAngle(Vector3.UnitX, swing * (j < 4 ? .36f : .18f))
                    };
                    positions[k] = pivots[j] + (j == 0 ? new Vector3(0, .035f * MathF.Abs(MathF.Sin(a)), 0) : Vector3.Zero);
                }
                channels[j] = new JointAnimationChannel
                {
                    JointIndex = j, Times = Enumerable.Range(0, 9).Select(k => period * k / 8).ToArray(),
                    Translations = positions, Rotations = rotations
                };
            }
            clips[i] = _content.RegisterAnimationClip(new AibouAnimationClip { DurationSeconds = period, JointChannels = channels });
        }

        var g = new SceneGeometry();
        void Paint(uint bone, int color)
        {
            g.Joint = bone;
            g.PaletteUv = new((color + .5f) / 6f, .5f);
        }
        int sides = knights ? 24 : 10, rings = knights ? 14 : 5;
        Paint(0, 0);
        g.Oval(new(0, .89f, 0), new(.34f, .43f, .255f), sides, rings);
        Paint(0, 1);
        g.Box(new(0, .69f, 0), new(.62f, .09f, .45f));
        Paint(0, knights ? 3 : 1);
        g.Oval(new(0, .84f, -.26f), new(.31f, .5f, .12f), sides, rings);
        Paint(1, 0);
        g.Oval(new(0, 1.52f, 0), new(.39f, .41f, .37f), sides + 4, rings + 2);
        Paint(1, knights ? 2 : 1);
        g.Oval(new(0, 1.47f, .255f), new(.345f, .175f, .16f), sides, rings);
        Paint(1, 0);
        g.Box(new(0, 1.64f, .275f), new(.65f, .105f, .26f));
        if (knights)
        {
            Paint(1, 1);
            for (int i = -1; i <= 1; i++) g.Box(new(i * .12f, 1.69f, .41f), new(.032f, .16f, .022f));
            g.Oval(new(.118f, 1.48f, .408f), new(.025f, .04f, .015f));
            g.Oval(new(-.118f, 1.48f, .408f), new(.025f, .04f, .015f));
        }
        for (uint side = 0; side < 2; side++)
        {
            float x = side == 0 ? -1 : 1;
            Paint(2 + side, 0);
            g.Oval(new(x * .36f, .96f, .02f), new(.135f, .25f, .16f), sides, rings);
            Paint(2 + side, 1);
            g.Oval(new(x * .38f, .80f, .18f), new(.115f, .14f, .14f), sides, rings);
            Paint(4 + side, 0);
            g.Column(new(x * .16f, .14f, 0), .49f, .116f, .14f, sides);
            Paint(4 + side, 1);
            g.Box(new(x * .16f, .1f, .06f), new(.24f, .2f, .37f));
        }
        if (knights)
        {
            Paint(2, 4);
            g.Oval(new(-.43f, .85f, .37f), new(.32f, .32f, .075f), sides, rings);
            Paint(2, 3);
            g.Oval(new(-.43f, .85f, .404f), new(.27f, .27f, .075f), sides, rings);
            Paint(2, 0);
            g.Oval(new(-.43f, .85f, .46f), new(.12f), sides, rings);
            Paint(3, 5);
            g.Box(new(.4f, .8f, .51f), new(.12f, .05f, .69f));
        }
        var body = Mesh(g);
        CharacterCount = knights ? 8 : 1000;
        for (int team = 0; team < (knights ? 1 : 2); team++)
        {
            byte[] colors = [115, 145, 186, 255, 38, 36, 41, 255, 255, 192, 117, 255,
                202, 21, 29, 255, 223, 160, 63, 255, 214, 222, 225, 255];
            if (!knights && team == 0) { colors[0] = 138; colors[1] = 152; colors[2] = 89; }
            var palette = _content.RegisterTexture(new AibouTexture
            {
                Name = "Armor", Width = 6, Height = 1, RgbaPixels = colors, GenerateMips = false
            });
            var material = Mat(Vector3.One, .38f, .42f, texture: palette);
            for (int i = 0; i < (knights ? CharacterCount : 500); i++)
            {
                float yaw = knights ? MathF.Tau * i / CharacterCount : team * MathF.PI;
                Vector3 position = knights ? new(-2.4f * MathF.Sin(yaw), 0, -2.4f * MathF.Cos(yaw))
                    : new(i % 50 - 24.5f, 0, (team == 0 ? -1 : 1) * (10 + i / 50 * 1.15f));
                var rig = _animation.CreateInstance(skeleton, baseBoundRadius: 1.25f);
                _animation.PlayClip(rig, clips[_random.Next(clips.Length)]);
                Add(body, material, Pose(position, Vector3.One, yaw), rig);
            }
        }
    }

    private void Battle()
    {
        _scene.Camera.FovYRadians = .92f;
        _scene.FogStart = 66;
        _scene.FogEnd = 149;
        _scene.FogColor = new(.47f, .365f, .292f);
        _scene.SunLight.Color = new(1, .77f, .52f);
        _scene.SunLight.Intensity = 1.7f;
        _scene.Sky.Turbidity = 6;
        _scene.Sky.IblIntensity = .34f;
        _scene.Exposure = .85f;
        var gravel = new byte[1024 * 1024 * 4];
        var noise = new Random(347);
        for (int i = 0; i < gravel.Length; i += 4)
        {
            byte value = (byte)noise.Next(108, 256);
            gravel[i] = gravel[i + 1] = gravel[i + 2] = value;
            gravel[i + 3] = 255;
        }
        var ground = _content.RegisterTexture(new AibouTexture { Width = 1024, Height = 1024, RgbaPixels = gravel });
        var terrain = Static(Mat(new(.24f, .17f, .11f), texture: ground));
        for (int x = -5; x <= 5; x++)
        for (int z = -4; z <= 2; z++)
            terrain.Quad(new(x * 20, 0, z * 20), new(10, 0, 0), new(0, 0, -10));
        var hills = Static(Mat(new(.16f, .11f, .08f)));
        for (int i = 0; i < 36; i++)
            hills.Oval(new(Range(-95, 95), -3, Range(-78, -55)), new(Range(26, 70), Range(12, 28), 17), 18, 10);
        Characters(false);
        var mech = new SceneGeometry();
        mech.Box(new(0, 1.32f, 0), new(2.8f, .84f, 2.2f));
        mech.Oval(new(0, 1.94f, 0), new(1.1f, .72f, .95f), 16, 10);
        for (int s = -1; s <= 1; s += 2)
        {
            mech.Box(new(s * 1.28f, .57f, 0), new(.59f, .88f, 1.84f));
            mech.Box(new(s * 1.28f, .15f, .16f), new(.76f, .3f, 2.24f));
            mech.Column(new(s * 1.32f, 1.62f, 0), .63f, .48f, .35f);
        }
        var walker = Mesh(mech);
        var steel = Mat(new(.23f, .19f, .14f), .4f, .7f);
        var smoke = new SceneGeometry();
        smoke.Oval(Vector3.Zero, Vector3.One, 8, 5);
        var puff = Mesh(smoke);
        var density = new byte[128 * 128 * 4];
        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 128; x++)
        {
            int i = (128 * y + x) * 4;
            density[i] = density[i + 1] = density[i + 2] = 255;
            // Front-facing optical thickness of a spherical puff seen along the formation axis.
            float z = MathF.Sin(x * MathF.Tau / 128) * MathF.Sin(y * MathF.PI / 128);
            density[i + 3] = (byte)(MathF.Max(0, z) * noise.Next(168, 256));
        }
        var cloud = _content.RegisterTexture(new AibouTexture { Width = 128, Height = 128, RgbaPixels = density });
        var haze = Mat(new(.52f, .4f, .33f), alpha: .38f, texture: cloud);
        var fire = Mat(new(1, .38f, .08f), glow: 12);
        var streak = new SceneGeometry();
        streak.Box(Vector3.Zero, new(.055f, .055f, 1.55f));
        var trail = Mesh(streak);
        var gold = Mat(new(1, .75f, .28f), glow: 10);
        for (int i = 0; i < 16; i++)
        {
            float side = i % 2 == 0 ? -1 : 1;
            var p = new Vector3(i / 2 * 6.5f - 22.75f, 0, 7 * side);
            uint id = Add(walker, steel, Matrix4x4.Identity);
            uint flash = Add(puff, fire, Matrix4x4.Identity);
            var center = p + new Vector3(0, 1.2f, -side * 2.4f);
            int light = Point(center, new(1, .45f, .15f), 20, 7);
            Particles(puff, haze, center, Vector3.One, new VfxEmitterDescriptor
            {
                Shape = VfxEmitterShape.Cone, ConeAngleRadians = .31f, MaxParticles = 20, MinLifetime = 3, MaxLifetime = 3,
                MinSize = .6f, MaxSize = 1.75f, Gravity = new(.52f, .42f, 0), TurbulenceStrength = .84f
            });
            _updates.Add((t, _) =>
            {
                float a = t * 3 + light * 1.77f;
                _scene.UpdateTransform(id, Pose(p + new Vector3(MathF.Sin(a) * .55f, 0, 0), Vector3.One, .14f * MathF.Cos(a)));
                float pulse = MathF.Pow(MathF.Max(0, MathF.Cos(a * 2.2f)), 8);
                _scene.UpdateTransform(flash, Pose(center, new(.15f + pulse * 1.54f)));
                _scene.PointLights[light].Intensity = 8 + 145 * pulse;
            });
        }
        for (int i = 0; i < 160; i++)
        {
            float x = Range(-24, 24), y = Range(.6f, 2.1f), phase = Range(0, 20), speed = Range(20, 39);
            float dir = i % 2 == 0 ? -1 : 1;
            uint id = Add(trail, gold, Matrix4x4.Identity);
            int light = Point(default, new(1, .78f, .28f), 2.8f, 2);
            _updates.Add((t, _) =>
            {
                var p = new Vector3(x, y, dir * ((t * speed + phase) % 20 - 10));
                _scene.UpdateTransform(id, Matrix4x4.CreateTranslation(p));
                _scene.PointLights[light].Position = p;
            });
        }
        _updates.Add((t, _) => Camera(new(9 * MathF.Sin(t * .65f), 15 + 2 * MathF.Cos(t), 54), new(0, 2, 0)));
    }

    private void Knights()
    {
        Characters(true);
        var tiles = Static(Mat(new(.27f, .24f, .22f)));
        for (int i = -9; i <= 9; i++)
            for (int j = -9; j <= 9; j++) tiles.Box(new(i * .8f, -.09f, j * .8f), new(.78f, .17f, .78f));
        var wall = Static(Mat(new(.22f, .13f, .075f)));
        wall.Box(new(0, 4, -6), new(14, 8, .3f));
        wall.Box(new(-6, 4, 0), new(.3f, 8, 12));
        wall.Box(new(6, 4, 0), new(.3f, 8, 12));
        for (int i = 0; i < 5; i++) wall.Column(new(-4 + i * .64f, 0, -5), .96f, .31f, .31f);
        var flame = new SceneGeometry();
        flame.Oval(Vector3.Zero, new(.09f), 20, 12);
        var amber = new Vector3(1, .52f, .145f);
        var glow = Mat(amber, glow: 10);
        uint id = Add(Mesh(flame), glow, Matrix4x4.Identity);
        for (int i = -1; i <= 1; i += 2)
        {
            Vector3 torch = new(i * 4, 2, -5.6f);
            Static(glow).Column(torch, .32f, .1f, .012f);
            Point(torch, amber, 5, 4);
        }
        _scene.SunLight.Color = new(.45f, .56f, 1);
        _scene.SunLight.Intensity = .6f;
        int spot = Spot(default, -Vector3.UnitY, amber, 55, 9);
        int light = Point(default, amber, 5, 4);
        _updates.Add((t, _) =>
        {
            var pos = new Vector3(.76f * MathF.Sin(t * 2), 1.67f, .76f * MathF.Cos(t * 2));
            _scene.UpdateTransform(id, Matrix4x4.CreateTranslation(pos));
            _scene.SpotLights[spot].Position = pos;
            _scene.PointLights[light].Position = pos;
            Camera(new(2.4f * MathF.Sin(t * .48f), 4.2f, 6.4f), new(0, .8f, 0));
        });
    }
}
