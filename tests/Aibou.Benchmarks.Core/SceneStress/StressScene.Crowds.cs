using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Math;
using Aibou.Vfx;

namespace Aibou.Benchmarks.Core;

public sealed partial class StressScene
{
    public void ValidateCharacterFraming()
    {
        if (CharacterCount == 0)
        {
            return;
        }

        int count = 0;
        foreach (var character in _characters)
        {
            if (!_scene.TryGetInstance(character.Instance, out var actor) || actor.Deformation != character.Rig)
            {
                continue;
            }

            var center = actor.WorldMatrix.Translation + Vector3.UnitY;
            var clip = Vector4.Transform(new Vector4(center, 1), _scene.Camera.ViewProjectionMatrix);
            if (clip.Z > 0 && clip.Z < clip.W && MathF.Abs(clip.X) < clip.W && MathF.Abs(clip.Y) < clip.W)
            {
                count++;
            }
        }
        if (count != CharacterCount)
        {
            throw new InvalidOperationException($"Only {count}/{CharacterCount} character centers inside the view.");
        }
    }

    private static Matrix4x4 BattlePose(int index, float t)
    {
        // Both factions send one scout of each type onto the deck. This also exercises
        // independent bone bases in the near shadow cascades, not just distant crowds.
        if (index % 500 < 4)
        {
            float x = index < 500 ? -1.09f - index * .98f : 4.03f - (index - 500) * .98f;
            return Pose(new(x + .08f * MathF.Sin(t * 2 + index), 9, 50.6f + .42f * MathF.Sin(t * 1.4f + index)),
                Vector3.One, -MathF.CopySign(.64f, x) + .31f * MathF.Cos(t * 2 + index));
        }
        int row = index % 500 / 50;
        float side = index < 500 ? -1 : 1;
        float phase = index * 7.61f;
        float weave = MathF.Sin(t * 2.2f + phase);
        float charge = .5f - .5f * MathF.Cos(t * 1.25f + index % 7 * .13f + .34f - .08f * row);
        float dash = MathF.Max(0, 1 - 6 * MathF.Abs((t + index * .73f) % 4 - 2));
        float distance = MathF.Max(.55f, 10 + row * 1.22f - 9 * charge - 1.85f * dash + .32f * weave);
        float lane = index % 50 - 24.5f + weave * .36f;
        float fromMech = lane - 6.5f * (MathF.Floor(lane / 6.5f) + .5f);
        float avoidance = Math.Clamp((4.8f - MathF.Abs(distance - 7)) / 2.4f, 0, 1);
        lane += MathF.CopySign(MathF.Max(0, 2.25f - .7f * MathF.Abs(fromMech)) * avoidance, fromMech);
        float jump = index % 3 == 0 ? 1.25f * dash * (2 - dash) : 0;
        return Pose(new(lane, jump, side * distance), Vector3.One, (side > 0 ? MathF.PI : 0) + weave * .24f);
    }

    private void TrackSquadMember(int index, int first, DeformationHandle rig)
    {
        int end = _instances.Count;
        _characters.Add((_instances[first], rig));
        _updates.Add((t, _) =>
        {
            var world = BattlePose(index, t);
            for (int part = first; part < end; part++)
            {
                _scene.UpdateTransform(_instances[part], world);
            }
        });
    }

    private void BattleCharacters()
    {
        string[] paths = ["Seed-san.vrm", Path.Combine("vrm-samples", "Avatar_Orion.vrm"),
            Path.Combine("vrm-samples", "fem_vroid.vrm"), Path.Combine("vrm-samples", "masc_vroid.vrm")];
        var missing = new bool[paths.Length];
        var uniforms = new AssetHandle<AibouMaterial>[2];
        for (int slot = 0; slot < paths.Length; slot++)
        {
            string? path = BenchmarkAssetResolver.TryFindRepoAsset(paths[slot]);
            if (path is null)
            {
                missing[slot] = true;
                continue;
            }
            if (VrmModelCount == 0)
            {
                _content.RegisterImporter(new VrmAssetImporter { GenerateLods = true });
                for (int team = 0; team < 2; team++)
                {
                    byte[] colors = [38, 45, 63, 255, 177, 179, 193, 255, 237, 63, 21, 255, 252, 178, 54, 255];
                    if (team == 1)
                    {
                        colors[8] = 18;
                        colors[9] = 143;
                        colors[10] = 246;
                        colors[12] = 86;
                        colors[13] = 232;
                        colors[14] = 255;
                    }
                    var palette = _content.RegisterTexture(new AibouTexture
                    { Width = 4, Height = 1, RgbaPixels = colors, GenerateMips = false });
                    uniforms[team] = Mat(Vector3.One, .31f, .32f, texture: palette);
                }
            }
            var handle = _content.LoadModelAsync(path).GetAwaiter().GetResult();
            if (!_content.TryGetModel(handle, out var model) || model is null || model.Primitives.Length == 0 ||
                !_content.TryGetSkeleton(model.Skeleton, out var skeleton) || skeleton is null)
            {
                throw new InvalidDataException($"Missing VRM mesh or skeleton: {paths[slot]}");
            }

            var clips = model.Animations.Length > 0 ? model.Animations : CombatClips(skeleton);
            var parts = new List<(Shape Mesh, AssetHandle<AibouMaterial> Material)>();
            var ink = new Dictionary<AssetHandle<AibouMaterial>, AssetHandle<AibouMaterial>>();
            foreach (var part in model.Primitives)
            {
                if (!_content.TryGetMesh(part.Mesh, out var mesh) || mesh is null ||
                    !_content.TryGetMaterial(part.Material, out var mat) || mat is null)
                {
                    throw new InvalidDataException($"Incomplete VRM primitive: {paths[slot]}");
                }

                var material = part.Material;
                if (mat.BlendMode == MaterialBlendMode.Opaque &&
                    !mat.Name.Contains("eye", StringComparison.OrdinalIgnoreCase) &&
                    !mat.Name.Contains("face", StringComparison.OrdinalIgnoreCase))
                {
                    // Keep overrides local to this scene: the showcase shares cached VRMs.
                    if (!ink.TryGetValue(part.Material, out material))
                    {
                        var outlined = new AibouMaterial
                        {
                            Name = mat.Name,
                            ShadingModel = mat.ShadingModel,
                            ShaderTemplate = mat.ShaderTemplate,
                            CullMode = mat.CullMode,
                            DoubleSided = mat.DoubleSided,
                            AlphaCutoff = mat.AlphaCutoff,
                            FeatureOverrides = mat.FeatureOverrides,
                            Vectors = mat.Vectors,
                            Textures = mat.Textures,
                            Scalars = new(mat.Scalars, mat.Scalars.Comparer)
                        };
                        outlined.SetScalar(MaterialParameterNames.OutlineWidth, .002f);
                        material = _content.RegisterMaterial(outlined);
                        ink.Add(part.Material, material);
                    }
                }
                parts.Add((new Shape(part.Mesh, mesh.Indices.Length / 3), material));
            }
            var gear = FieldArmor(skeleton, slot >= 2);
            VrmModelCount++;
            for (int rank = slot; rank < 500; rank += paths.Length)
            {
                for (int team = 0; team < 2; team++)
                {
                    int i = team * 500 + rank;
                    var rig = _animation.CreateInstance(model.Skeleton, baseBoundRadius: 1.5f);
                    _animation.PlayClip(rig, clips[_random.Next(clips.Length)]);
                    var world = BattlePose(i, 0);
                    int first = _instances.Count;
                    foreach (var part in parts)
                    {
                        Add(part.Mesh, part.Material, world, rig);
                    }

                    Add(gear, uniforms[team], world, rig);
                    TrackSquadMember(i, first, rig);
                }
            }
        }
        if (VrmModelCount < paths.Length)
        {
            Characters(false, missing);
        }
    }

    private Shape FieldArmor(AibouSkeleton skeleton, bool fullSuit)
    {
        var g = new SceneGeometry();
        // Model-space rest positions keep the extra rigid segments on the imported skeleton.
        Vector3 Attach(string bone, int color)
        {
            int j = Array.FindIndex(skeleton.Joints, joint => joint.HumanoidBoneName == bone);
            if (j < 0 || !Matrix4x4.Invert(skeleton.Joints[j].InverseBindMatrix, out var bind))
            {
                throw new InvalidDataException($"Missing bind transform for {bone}.");
            }

            g.Joint = (uint)j;
            g.PaletteUv = new((color + .5f) / 4, .5f);
            return bind.Translation;
        }
        var hips = Attach("hips", 0);
        var head = Attach("head", 2);
        float unit = hips.Y;
        if (fullSuit)
        {
            g.Oval(head + new Vector3(0, .124f, -.022f), new(.139f, .116f, .14f), 16, 8);
            Attach("head", 0);
            g.BeveledBox(head + new Vector3(0, .078f, .084f), new(.254f, .068f, .114f), .034f);
            Attach("head", 3);
            g.Box(head + new Vector3(0, .08f, .142f), new(.174f, .023f, .016f));
            Attach("hips", 0);
            g.BeveledBox(hips, new Vector3(.4f, .31f, .316f) * unit, .092f);
            Attach("hips", 1);
            g.BeveledBox(hips + Vector3.UnitY * .054f, new Vector3(.434f, .06f, .332f) * unit, .091f);
            var chest = Attach("chest", 2);
            g.Oval(chest + new Vector3(0, .07f, .014f), new Vector3(.233f, .214f, .202f) * unit, 14, 8);
            Attach("chest", 1);
            for (int s = -1; s <= 1; s += 2)
            {
                g.Beam(chest + new Vector3(0, .067f, .208f) * unit,
                    chest + new Vector3(s * .175f, .168f, .108f) * unit, .058f, .051f);
            }

            Attach("chest", 3);
            g.BeveledBox(chest + new Vector3(0, .065f, .222f) * unit, new(.063f, .083f, .04f), .01f);
        }
        foreach (string side in new[] { "left", "right" })
        {
            var arm = Attach(side + "UpperArm", 2);
            g.BeveledBox(arm, new(.176f, .144f, .237f), .06f);
            Attach(side + "UpperArm", 0);
            g.BeveledBox(arm, new(.184f, .046f, .241f), .061f);
            Attach(side + "UpperArm", 3);
            g.Box(arm + new Vector3(0, 0, .124f), new(.058f, .022f, .014f));
            if (!fullSuit)
            {
                continue;
            }

            var knee = Attach(side + "LowerLeg", 0);
            var hip = Attach(side + "UpperLeg", 0);
            g.Beam(hip, knee, .167f, .205f);
            var foot = Attach(side + "Foot", 0);
            g.BeveledBox(foot + new Vector3(0, -.029f, .044f), new(.168f, .15f, .282f), .036f);
            Attach(side + "LowerLeg", 1);
            g.Beam(knee, foot, .158f, .179f);
            Attach(side + "LowerLeg", 2);
            g.BeveledBox(knee, new(.17f, .147f, .215f), .042f);
            Attach(side + "LowerLeg", 0);
            g.BeveledBox(Vector3.Lerp(knee, foot, .72f), new(.173f, .065f, .194f), .032f);
            var wrist = Attach(side + "Hand", 0);
            var elbow = Attach(side + "LowerArm", 2);
            g.Beam(Vector3.Lerp(elbow, wrist, .22f), wrist, .112f, .107f);
        }
        return Mesh(g);
    }

    private AssetHandle<AibouAnimationClip>[] CombatClips(AibouSkeleton skeleton)
    {
        var joints = skeleton.Joints;
        var bind = new Quaternion[joints.Length];
        for (int j = 0; j < joints.Length; j++)
        {
            int parent = joints[j].ParentIndex;
            bind[j] = (parent < 0 ? Quaternion.Identity : bind[parent]) * joints[j].RestLocalTransform.Rotation;
        }
        var clips = new AssetHandle<AibouAnimationClip>[16];
        for (int i = 0; i < clips.Length; i++)
        {
            float period = .85f + .013f * i;
            var times = Enumerable.Range(0, 13).Select(k => k * period / 12).ToArray();
            var channels = new List<JointAnimationChannel>();
            for (int j = 0; j < joints.Length; j++)
            {
                var joint = joints[j];
                string? bone = joint.Name switch
                {
                    "robo_upper_arm.L" => "leftUpperArm",
                    "robo_forearm.L" => "leftLowerArm",
                    _ => joint.HumanoidBoneName
                };
                if (joint.PrimaryJointIndex >= 0 || bone is not ("hips" or "spine" or "head" or
                    "leftUpperArm" or "rightUpperArm" or "leftLowerArm" or "rightLowerArm" or
                    "leftUpperLeg" or "rightUpperLeg" or "leftLowerLeg" or "rightLowerLeg"))
                {
                    continue;
                }

                var rotations = new Quaternion[times.Length];
                var translations = bone == "hips" ? new Vector3[times.Length] : null;
                float side = bone.StartsWith("left", StringComparison.Ordinal) ? 1 : -1;
                var parent = joint.ParentIndex < 0 ? Quaternion.Identity : bind[joint.ParentIndex];
                for (int k = 0; k < times.Length; k++)
                {
                    float phase = MathF.Tau * (k / 12f + i / 16f);
                    float swing = side * MathF.Sin(phase);
                    float guard = MathF.Max(0, swing);
                    Quaternion delta = bone switch
                    {
                        "hips" => Quaternion.CreateFromAxisAngle(Vector3.UnitY, swing * .1f),
                        "spine" => Quaternion.CreateFromYawPitchRoll(-swing * .23f, .13f, .03f * swing),
                        "head" => Quaternion.CreateFromYawPitchRoll(swing * .17f, -.1f, 0),
                        "leftUpperArm" or "rightUpperArm" => Quaternion.CreateFromYawPitchRoll(
                            0, -.34f - .61f * swing, -side * 1.23f),
                        "leftLowerArm" or "rightLowerArm" => Quaternion.CreateFromAxisAngle(
                            Vector3.UnitY, -side * (1.12f - .68f * guard)),
                        "leftUpperLeg" or "rightUpperLeg" => Quaternion.CreateFromAxisAngle(Vector3.UnitX, swing * .38f - .16f),
                        _ => Quaternion.CreateFromAxisAngle(Vector3.UnitX, .22f + .48f * MathF.Max(0, side * MathF.Cos(phase)))
                    };
                    // VRoid uses axis-aligned joints; Seed-san has rotated local bases.
                    rotations[k] = Quaternion.Normalize(Quaternion.Conjugate(parent) * delta * bind[j]);
                    if (translations is not null)
                    {
                        translations[k] = joint.RestLocalTransform.Position + Vector3.UnitY * (.036f * swing * swing - .025f);
                    }
                }
                channels.Add(new() { JointIndex = j, Times = times, Rotations = rotations, Translations = translations });
            }
            if (channels.Count == 0)
            {
                throw new InvalidDataException($"No humanoid animation targets in {skeleton.Name}.");
            }

            clips[i] = _content.RegisterAnimationClip(new AibouAnimationClip { DurationSeconds = period, JointChannels = [.. channels] });
        }
        return clips;
    }

    private void Characters(bool knights, bool[]? missing = null)
    {
        // Rigid weights per armor segment; every actor has an independent animation instance and palette.
        Vector3[] pivots = [Vector3.Zero, new(0, 1.28f, 0), new(-.32f, 1.1f, 0), new(.32f, 1.1f, 0),
            new(-.16f, .62f, 0), new(.16f, .62f, 0)];
        var joints = new SkeletonJoint[pivots.Length];
        for (int i = 0; i < joints.Length; i++)
        {
            joints[i] = new SkeletonJoint
            {
                Name = $"Segment{i}",
                ParentIndex = i == 0 ? -1 : 0,
                InverseBindMatrix = Matrix4x4.CreateTranslation(-pivots[i]),
                RestLocalTransform = new Transform(pivots[i], Quaternion.Identity, Vector3.One)
            };
        }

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
                    JointIndex = j,
                    Times = Enumerable.Range(0, 9).Select(k => period * k / 8).ToArray(),
                    Translations = positions,
                    Rotations = rotations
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
            for (int i = -1; i <= 1; i++)
            {
                g.Box(new(i * .12f, 1.69f, .41f), new(.032f, .16f, .022f));
            }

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
        for (int team = 0; team < (knights ? 1 : 2); team++)
        {
            byte[] colors = [115, 145, 186, 255, 38, 36, 41, 255, 255, 192, 117, 255,
                202, 21, 29, 255, 223, 160, 63, 255, 214, 222, 225, 255];
            if (!knights && team == 0)
            {
                colors[0] = 138;
                colors[1] = 152;
                colors[2] = 89;
            }
            var palette = _content.RegisterTexture(new AibouTexture
            {
                Name = "Armor",
                Width = 6,
                Height = 1,
                RgbaPixels = colors,
                GenerateMips = false
            });
            var material = Mat(Vector3.One, .38f, .42f, texture: palette);
            for (int i = 0; i < (knights ? 8 : 500); i++)
            {
                int index = team * 500 + i;
                if (missing is not null && !missing[index % missing.Length])
                {
                    continue;
                }

                float yaw = MathF.Tau * i / 8;
                var world = knights ? Pose(new(-2.4f * MathF.Sin(yaw), 0, -2.4f * MathF.Cos(yaw)), Vector3.One, yaw)
                    : BattlePose(index, 0);
                var rig = _animation.CreateInstance(skeleton, baseBoundRadius: 1.25f);
                _animation.PlayClip(rig, clips[_random.Next(clips.Length)]);
                uint id = Add(body, material, world, rig);
                if (knights)
                {
                    _characters.Add((id, rig));
                }
                else
                {
                    TrackSquadMember(index, _instances.Count - 1, rig);
                }
            }
        }
    }

    private void Battle()
    {
        _scene.Camera.FovYRadians = .92f;
        _scene.FogStart = 76;
        _scene.FogEnd = 238;
        _scene.FogColor = new(.225f, .272f, .41f);
        _scene.SunLight.Direction = Vector3.Normalize(new(-.65f, -.48f, -.58f));
        _scene.SunLight.Color = new(1, .77f, .52f);
        _scene.SunLight.Intensity = 1.7f;
        _scene.Sky.Turbidity = 2.75f;
        _scene.Sky.SkyIntensity = .56f;
        _scene.Sky.IblIntensity = .42f;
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
        {
            for (int z = -4; z <= 2; z++)
            {
                terrain.Quad(new(x * 20, 0, z * 20), new(10, 0, 0), new(0, 0, -10));
            }
        }

        var hills = Static(Mat(new(.17f, .13f, .125f)));
        for (int i = 0; i < 36; i++)
        {
            hills.Oval(new(Range(-136, 136), -3, Range(-132, -74)), new(Range(21, 52), Range(18, 58), 29), 11, 7);
        }

        BattleCharacters();
        var steel = Mat(new(.105f, .135f, .16f), .32f, .77f);
        var plates = Mat(new(.57f, .49f, .36f), .4f, .48f);
        var ember = Mat(new(1, .22f, .035f), glow: 7);
        var cyan = Mat(new(.035f, .58f, 1), glow: 7);
        Battlefield(steel, plates, cyan, ember, ground);
        var deck = Static(steel);
        deck.BeveledBox(new(0, 8.7f, 52), new(11, .6f, 5.6f), .65f);
        for (int i = -6; i <= 6; i++)
        {
            deck.Box(new(.82f * i, 9.012f, 52), new(.78f, .024f, 5.4f));
        }

        for (int i = -5; i <= 5; i++)
        {
            Static(cyan).Box(new(i * .84f, 9.03f, 49.5f), new(.59f, .025f, .028f));
        }

        var mech = new SceneGeometry();
        var frame = new SceneGeometry();
        var optics = new SceneGeometry();
        var shins = new Shape[2];
        mech.BeveledBox(new(0, 2.62f, 0), new(2.15f, 1.15f, 1.85f), .42f);
        mech.BeveledBox(new(0, 3.5f, .24f), new(1.28f, .66f, 1.36f), .25f);
        frame.BeveledBox(new(0, 3.46f, .53f), new(1.32f, .3f, .97f), .22f);
        frame.Column(new(0, 1.54f, 0), .73f, .68f, .86f);
        optics.Box(new(0, 3.46f, 1.02f), new(.89f, .105f, .075f));
        for (int j = 0; j < 4; j++)
        {
            frame.Box(new(0, 2.38f + .14f * j, .96f), new(.8f, .082f, .21f));
        }

        for (int s = -1; s <= 1; s += 2)
        {
            var knee = new Vector3(s * .97f, 1.03f, .38f);
            frame.Beam(new(s * .6f, 1.85f, 0), knee, .6f, .61f);
            frame.Oval(knee, new(.45f, .44f, .47f), 14, 8);
            var shin = new SceneGeometry();
            shin.Beam(knee, new(s * 1.12f, .28f, -.17f), .68f, .7f);
            shin.BeveledBox(new(s * 1.12f, .185f, .14f), new(.95f, .37f, 1.56f), .21f);
            shins[(s + 1) / 2] = Mesh(shin);
            frame.Oval(new(s * 1.32f, 2.61f, 0), new(.58f), 16, 10);
            mech.BeveledBox(new(s * 1.48f, 3.09f, 0), new(1.04f, .7f, 1.62f), .21f);
            frame.Beam(new(s * 1.55f, 2.39f, 0), new(s * 1.73f, 1.49f, .51f), .52f, .56f);
            mech.BeveledBox(new(s * 1.73f, 1.6f, .87f), new(.66f, .7f, 1.2f), .16f);
            frame.Column(new(s * .69f, 2.38f, -1), 1.12f, .39f, .33f, 16);
            optics.Column(new(s * .69f, 2.02f, -1), .4f, .13f, .34f, 16);
            optics.Box(new(s * 1.48f, 3.13f, .82f), new(.59f, .09f, .045f));
        }
        var walker = Mesh(mech);
        var chassis = Mesh(frame);
        var visor = Mesh(optics);
        var smoke = new SceneGeometry();
        smoke.Oval(Vector3.Zero, Vector3.One, 8, 5);
        var puff = Mesh(smoke);
        var density = new byte[128 * 128 * 4];
        for (int y = 0; y < 128; y++)
        {
            for (int x = 0; x < 128; x++)
            {
                int i = (128 * y + x) * 4;
                density[i] = density[i + 1] = density[i + 2] = 255;
                // Front-facing optical thickness of a spherical puff seen along the formation axis.
                float z = MathF.Sin(x * MathF.Tau / 128) * MathF.Sin(y * MathF.PI / 128);
                density[i + 3] = (byte)(MathF.Max(0, z) * noise.Next(168, 256));
            }
        }

        var cloud = _content.RegisterTexture(new AibouTexture { Width = 128, Height = 128, RgbaPixels = density });
        var haze = Mat(new(.52f, .4f, .33f), alpha: .38f, texture: cloud);
        var fire = Mat(new(1, .38f, .08f), glow: 12);
        var streak = new SceneGeometry();
        streak.Box(Vector3.Zero, new(.055f, .055f, 1.55f));
        var trail = Mesh(streak);
        for (int i = 0; i < 16; i++)
        {
            float side = i % 2 == 0 ? -1 : 1;
            var p = new Vector3(i / 2 * 6.5f - 22.75f, 0, 7 * side);
            uint id = Add(walker, plates, Matrix4x4.Identity);
            uint joints = Add(chassis, steel, Matrix4x4.Identity);
            uint eyes = Add(visor, side > 0 ? cyan : ember, Matrix4x4.Identity);
            uint left = Add(shins[0], plates, Matrix4x4.Identity);
            uint right = Add(shins[1], plates, Matrix4x4.Identity);
            uint flash = Add(puff, fire, Matrix4x4.Identity);
            var center = p + new Vector3(0, 1.2f, -side * 2.4f);
            int light = Point(center, new(1, .45f, .15f), 20, 7);
            Particles(puff, haze, center, Vector3.One, new VfxEmitterDescriptor
            {
                Shape = VfxEmitterShape.Cone,
                ConeAngleRadians = .31f,
                MaxParticles = 20,
                MinLifetime = 3,
                MaxLifetime = 3,
                MinSize = .41f,
                MaxSize = 1.39f,
                Gravity = new(.52f, .32f, 0),
                TurbulenceStrength = .84f
            });
            _updates.Add((t, _) =>
            {
                float a = t * 3 + light * 1.77f;
                var world = Pose(p + new Vector3(MathF.Sin(a) * .24f, 0, 0), new(1, 1.26f, 1),
                    (side > 0 ? MathF.PI : 0) + .14f * MathF.Cos(a));
                float stride = .39f * MathF.Sin(a);
                var pivot = new Vector3(0, 1.03f, .38f);
                _scene.UpdateTransform(left, Matrix4x4.CreateRotationX(MathF.Max(0, stride), pivot) * world);
                _scene.UpdateTransform(right, Matrix4x4.CreateRotationX(MathF.Max(0, -stride), pivot) * world);
                _scene.UpdateTransform(id, world);
                _scene.UpdateTransform(joints, world);
                _scene.UpdateTransform(eyes, world);
                float pulse = MathF.Pow(MathF.Max(0, MathF.Cos(a * 2.2f)), 8);
                _scene.UpdateTransform(flash, Pose(center, new(.15f + pulse * 1.54f)));
                _scene.PointLights[light].Intensity = 8 + 145 * pulse;
            });
        }
        for (int i = 0; i < 160; i++)
        {
            float x = Range(-24, 24), height = Range(.6f, 4.9f), phase = Range(0, 1), speed = Range(.86f, 1.7f);
            float dir = i % 2 == 0 ? -1 : 1;
            uint id = Add(trail, dir < 0 ? cyan : ember, Matrix4x4.Identity);
            int light = Point(default, dir < 0 ? new(.1f, .62f, 1) : new(1, .4f, .09f), 5, 2.5f);
            _updates.Add((t, _) =>
            {
                float u = (t * speed + phase) % 1;
                var p = new Vector3(x, 1.1f + 4 * height * u * (1 - u), dir * (24 * u - 12));
                float slope = dir * height * (1 - 2 * u) / 6;
                _scene.UpdateTransform(id, Matrix4x4.CreateRotationX(-MathF.Atan(slope)) * Matrix4x4.CreateTranslation(p));
                _scene.PointLights[light].Position = p;
            });
        }
        _updates.Add((t, _) => Camera(new(.31f * MathF.Sin(t * .65f), 12.41f + .12f * MathF.Cos(t), 56.4f), new(0, 2, 0)));
    }

    private void Battlefield(AssetHandle<AibouMaterial> steel, AssetHandle<AibouMaterial> plates,
        AssetHandle<AibouMaterial> cyan, AssetHandle<AibouMaterial> ember, AssetHandle<AibouTexture> grit)
    {
        var iron = Static(steel);
        var armor = Static(plates);
        var stone = Static(Mat(new(.43f, .22f, .124f), .91f, texture: grit));
        var basalt = Static(Mat(new(.19f, .126f, .116f), .96f, texture: grit));
        for (int s = -1; s <= 1; s += 2)
        {
            for (int i = 0; i < 67; i++)
            {
                var p = new Vector3(s * Range(34, 101), -1, Range(-71, 28));
                float r = Range(3, 9);
                float h = Range(4, 32);
                for (int layer = 0; layer < 9; layer++)
                {
                    float radius = r * (1.06f - layer * .06f + .12f * MathF.Sin(i + layer * 4));
                    var offset = new Vector3(layer * MathF.Sin(i) * .35f, h * layer / 9, layer * .27f);
                    (layer % 3 == 2 ? basalt : stone).Column(p + offset, h / 9 + .025f, radius, radius * .88f, 7);
                }
            }
            for (int i = -12; i <= 12; i++)
            {
                var p = new Vector3(i * 2.48f, .014f, 23 * s);
                iron.BeveledBox(p, new(2.45f, .09f, 2.75f), .17f);
                Static(s < 0 ? ember : cyan).Box(p + new Vector3(0, .062f, .97f * s), new(1.91f, .038f, .075f));
            }
            for (int i = 0; i < 14; i++)
            {
                var p = new Vector3(s * 29.5f, 0, i * 4 - 25);
                iron.BeveledBox(p, new(2.55f, 3.51f, 3.94f), .41f);
                armor.BeveledBox(p + Vector3.UnitY * 1.96f, new(2.92f, .58f, 3.91f), .32f);
                if (i % 3 == 0)
                {
                    iron.Beam(p, p + new Vector3(-2 * s, 8, 0), .72f, 1.26f);
                    Static(ember).Box(p + new Vector3(-2 * s, 8, 0), new(.72f, .18f, 1.2f));
                }
            }
        }
        // The two nested, broken transit rings silhouette the far ridge.
        for (int i = 0; i < 38; i++)
        {
            if (i is 7 or 8 or 23)
            {
                continue;
            }

            static Vector3 Arc(float step, float radius)
            {
                float a = step * MathF.PI / 38;
                return new(radius * MathF.Cos(a), radius * MathF.Sin(a) - 2, -43);
            }
            iron.Beam(Arc(i, 29), Arc(i + .99f, 29), 2.1f, 3.42f);
            armor.Beam(Arc(i, 30), Arc(i + .87f, 30), .76f, 3.84f);
            Static(ember).Beam(Arc(i, 27.83f), Arc(i + .89f, 27.83f), .29f, 3.42f);
            if (i % 3 != 0)
            {
                iron.Beam(Arc(i, 26.6f), Arc(i + .94f, 26.6f), .41f, .82f);
            }
        }
    }

    private void Knights()
    {
        Characters(true);
        var tiles = Static(Mat(new(.27f, .24f, .22f)));
        for (int i = -9; i <= 9; i++)
        {
            for (int j = -9; j <= 9; j++)
            {
                tiles.Box(new(i * .8f, -.09f, j * .8f), new(.78f, .17f, .78f));
            }
        }

        var wall = Static(Mat(new(.22f, .13f, .075f)));
        wall.Box(new(0, 4, -6), new(14, 8, .3f));
        wall.Box(new(-6, 4, 0), new(.3f, 8, 12));
        wall.Box(new(6, 4, 0), new(.3f, 8, 12));
        for (int i = 0; i < 5; i++)
        {
            wall.Column(new(-4 + i * .64f, 0, -5), .96f, .31f, .31f);
        }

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
