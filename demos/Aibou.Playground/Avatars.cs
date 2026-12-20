using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering;
using static System.Numerics.Matrix4x4;

namespace Aibou.Playground;

enum Avatar { Mannequin, Seed, Orion, Fem, Masc }

sealed class Avatars : IDeformationProvider
{
    public static readonly string AssetRoot = FindAssets();
    static readonly string[] Files =
    [
        "", "Seed-san.vrm", Path.Combine("vrm-samples", "Avatar_Orion.vrm"),
        Path.Combine("vrm-samples", "fem_vroid.vrm"), Path.Combine("vrm-samples", "masc_vroid.vrm")
    ];

    static string FindAssets()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string folder = Path.Combine(dir.FullName, "assets");
            if (Directory.Exists(folder))
            {
                return folder;
            }
        }
        return Path.Combine(Environment.CurrentDirectory, "assets");
    }

    public static bool Available(Avatar avatar) => File.Exists(Path.Combine(AssetRoot, Files[(int)avatar]));

    sealed record Rig(AibouModel Model, Matrix4x4[] Bind, int[] Bodies);

    sealed class Pose(Rig rig, DeformationHandle handle)
    {
        public readonly Rig Rig = rig;
        public readonly DeformationHandle Handle = handle;
        public readonly Matrix4x4[] Current = new Matrix4x4[rig.Bind.Length];
        public readonly Matrix4x4[] Previous = new Matrix4x4[rig.Bind.Length];
        public readonly List<uint> Instances = [];
        public readonly List<uint> Twins = [];
        public ulong Version;
    }

    readonly Dictionary<Avatar, Rig?> rigs = [];
    readonly Dictionary<Prop, Pose> byActor = [];
    readonly Dictionary<DeformationHandle, Pose> poses = [];
    readonly List<Prop> retired = [];
    ContentManager content = null!;
    RenderScene scene = null!;
    uint next;
    public int Count => poses.Count;

    public void Initialize(ContentManager manager, RenderScene target)
    {
        content = manager;
        scene = target;
    }

    Rig? Load(Avatar avatar)
    {
        if (!Available(avatar))
        {
            return null;
        }

        try
        {
            string file = Files[(int)avatar];
            var handle = content.LoadModelAsync(file).GetAwaiter().GetResult();
            if (!content.TryGetModel(handle, out var model) || model == null ||
                !content.TryGetSkeleton(model.Skeleton, out var skeleton) || skeleton == null ||
                skeleton.Joints.Length is 0 or > 512 || model.Primitives.Length == 0)
            {
                return null;
            }

            var joints = skeleton.Joints;
            var rest = new Matrix4x4[joints.Length];
            var bind = new Matrix4x4[joints.Length];
            var bodies = new int[joints.Length];
            var roots = new int[joints.Length];
            for (int i = 0; i < joints.Length; ++i)
            {
                var j = joints[i];
                rest[i] = j.RestLocalTransform.ToMatrix() * (j.ParentIndex >= 0 ? rest[j.ParentIndex] : Identity);
                int side = rest[i].Translation.X < 0 ? 0 : 2;
                int body = j.HumanoidBoneName switch
                {
                    "head" or "neck" => 1,
                    "leftUpperArm" or "rightUpperArm" => 2 + side,
                    "leftUpperLeg" or "rightUpperLeg" => 3 + side,
                    _ => -1
                };
                bodies[i] = body >= 0 ? body : j.ParentIndex >= 0 ? bodies[j.ParentIndex] : 0;
                roots[i] = body >= 0 || j.ParentIndex < 0 ? i : roots[j.ParentIndex];
            }
            int head = Array.FindIndex(joints, j => j.HumanoidBoneName == "head");
            if (head < 0 || rest[head].Translation.Y < .1f || bodies.Distinct().Count() != 6)
            {
                return null;
            }

            float scale = 1.64f / rest[head].Translation.Y;
            // Convert each skin binding into the local frame of its Jolt part.
            // Descendants (hair, eyes, fingers, etc.) follow that same rigid frame.
            for (int i = 0; i < joints.Length; i++)
            {
                int body = bodies[i];
                var part = Doll.RestOffset(body);
                var pivot = rest[roots[i]].Translation;
                var fit = CreateScale(scale) * CreateTranslation(0, -.99f, 0);
                if (body is 2 or 4)
                {
                    var shoulder = Vector3.Transform(pivot, fit);
                    fit *= CreateTranslation(-shoulder) * CreateRotationZ(body == 2 ? 1.37f : -1.37f) * CreateTranslation(shoulder);
                }
                bind[i] = joints[i].InverseBindMatrix * rest[i] * fit * CreateTranslation(-part);
            }
            Console.WriteLine($"{file}: {joints.Length} joints, {model.Primitives.Length} primitives, 6 Jolt drivers");
            return new(model, bind, bodies);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            Console.WriteLine($"{avatar}: using mannequin ({e.Message})");
            return null;
        }
    }

    public bool IsSkinned(Prop actor) => byActor.ContainsKey(actor);

    public void Update(Playground game)
    {
        foreach (var actor in byActor.Keys)
        {
            if (!game.Props.Contains(actor))
            {
                retired.Add(actor);
            }
        }

        foreach (var actor in retired)
        {
            var old = byActor[actor];
            foreach (var instance in old.Instances)
            {
                scene.RemoveInstance(instance);
            }

            foreach (var instance in old.Twins)
            {
                scene.RemoveInstance(instance);
            }

            poses.Remove(old.Handle);
            byActor.Remove(actor);
        }
        retired.Clear();
        Span<Matrix4x4> parts = stackalloc Matrix4x4[6];
        foreach (var actor in game.Props)
        {
            if (actor.Avatar == Avatar.Mannequin)
            {
                continue;
            }

            if (!rigs.TryGetValue(actor.Avatar, out var rig))
            {
                rigs[actor.Avatar] = rig = Load(actor.Avatar);
            }

            if (rig == null)
            {
                continue;
            }

            var origin = game.Position(actor.Root);
            var world = CreateTranslation(origin);
            if (!byActor.TryGetValue(actor, out var pose))
            {
                pose = new(rig, new(++next));
                poses.Add(pose.Handle, pose);
                byActor.Add(actor, pose);
                foreach (var primitive in rig.Model.Primitives)
                {
                    pose.Instances.Add(scene.AddInstance(primitive.Mesh, primitive.Material, world, pose.Handle, viewMask: Studio.World));
                }
            }
            else
            {
                foreach (uint instance in pose.Instances)
                {
                    scene.UpdateTransform(instance, world);
                }
            }

            if (actor.Twin is { } twin)
            {
                // Share the six-body deformation palette; only the world frame differs.
                var ghost = world * twin.Matrix;
                var realMask = Studio.HalfMask(twin.Entry, scene.Camera.Position);
                var twinMask = Studio.HalfMask(twin.Exit, scene.Camera.Position);
                foreach (uint instance in pose.Instances)
                {
                    scene.SetViewMask(instance, realMask);
                }

                if (pose.Twins.Count == 0)
                {
                    foreach (var primitive in rig.Model.Primitives)
                    {
                        pose.Twins.Add(scene.AddInstance(primitive.Mesh, primitive.Material, ghost, pose.Handle, viewMask: twinMask));
                    }
                }
                else
                {
                    foreach (uint instance in pose.Twins)
                    {
                        scene.UpdateTransform(instance, ghost);
                        scene.SetViewMask(instance, twinMask);
                    }
                }
            }
            else if (pose.Twins.Count != 0)
            {
                foreach (uint instance in pose.Twins)
                {
                    scene.RemoveInstance(instance);
                }

                pose.Twins.Clear();
                foreach (uint instance in pose.Instances)
                {
                    scene.SetViewMask(instance, Studio.World);
                }
            }
            foreach (var part in actor.Parts)
            {
                parts[part.Index] = CreateFromQuaternion(game.Rotation(part)) * CreateTranslation(game.Position(part) - origin);
            }

            pose.Current.CopyTo(pose.Previous, 0);
            for (int i = 0; i < rig.Bind.Length; i++)
            {
                pose.Current[i] = rig.Bind[i] * parts[rig.Bodies[i]];
            }

            if (pose.Version++ == 0)
            {
                pose.Current.CopyTo(pose.Previous, 0);
            }
        }
    }

    public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
    {
        if (poses.TryGetValue(handle, out var pose))
        {
            data = new(pose.Current, pose.Previous, [], [], new BoundingSphere(Vector3.Zero, 2.3f), pose.Version);
            return true;
        }
        data = default;
        return false;
    }
}
