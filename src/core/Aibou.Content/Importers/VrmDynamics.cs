using System.Numerics;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Content.Importers;

internal sealed partial class VrmBindings
{
    private readonly List<AvatarSpring> _springs = [];
    private readonly List<AvatarCollider> _colliders = [];

    private static IEnumerable<(int Node, JsonProperty Rule)> Rules(JsonElement root)
    {
        int index = 0;
        foreach (var node in Items(root, "nodes"))
        {
            var extension = Get(Get(node, "extensions"), "VRMC_node_constraint");
            foreach (var rule in Fields(Get(extension, "constraint")))
            {
                if (rule.Name is "rotation" or "aim" or "roll")
                {
                    yield return (index, rule);
                }
            }
            index++;
        }
    }

    // Spring tips, centers, constraint sources and collider anchors need not appear in a skin palette.
    internal static IEnumerable<int> JointNodes(JsonElement root)
    {
        foreach (var (node, rule) in Rules(root))
        {
            yield return node;
            yield return Index(rule.Value, "source");
        }
        var extensions = Get(root, "extensions");
        if (Get(extensions, "VRMC_vrm").ValueKind == JsonValueKind.Object)
        {
            var dynamics = Get(extensions, "VRMC_springBone");
            foreach (var collider in Items(dynamics, "colliders"))
            {
                yield return Index(collider, "node");
            }
            foreach (var spring in Items(dynamics, "springs"))
            {
                int center = Index(spring, "center");
                if (center >= 0)
                {
                    yield return center;
                }
                foreach (var joint in Items(spring, "joints"))
                {
                    yield return Index(joint, "node");
                }
            }
            yield break;
        }

        var vrm = Get(extensions, "VRM");
        int first = Index(Get(vrm, "firstPerson"), "firstPersonBone");
        if (first >= 0)
        {
            yield return first;
        }
        var secondary = Get(vrm, "secondaryAnimation");
        foreach (var group in Items(secondary, "colliderGroups"))
        {
            yield return Index(group, "node");
        }
        var visited = new HashSet<int>();
        foreach (var spring in Items(secondary, "boneGroups"))
        {
            int center = Index(spring, "center");
            if (center >= 0)
            {
                yield return center;
            }
            var pending = new Stack<int>(Items(spring, "bones").Select(b => b.GetInt32()));
            while (pending.TryPop(out int node))
            {
                if (!visited.Add(node))
                {
                    continue;
                }
                if (Get(root, "nodes") is not { ValueKind: JsonValueKind.Array } nodes ||
                    (uint)node >= (uint)nodes.GetArrayLength())
                {
                    throw new InvalidDataException($"VRM spring references missing node {node}.");
                }
                yield return node;
                foreach (var child in Items(nodes[node], "children"))
                {
                    pending.Push(child.GetInt32());
                }
            }
        }
    }

    private IEnumerable<AvatarConstraint> Constraints()
    {
        foreach (var (node, rule) in Rules(_root))
        {
            AvatarConstraintKind kind = rule.Name switch
            {
                "aim" => AvatarConstraintKind.Aim,
                "roll" => AvatarConstraintKind.Roll,
                _ => AvatarConstraintKind.Rotation
            };
            Vector3 axis = Text(rule.Value, rule.Name + "Axis") switch
            {
                "X" or "PositiveX" => Vector3.UnitX,
                "NegativeX" => -Vector3.UnitX,
                "Y" or "PositiveY" => Vector3.UnitY,
                "NegativeY" => -Vector3.UnitY,
                "Z" or "PositiveZ" => Vector3.UnitZ,
                "NegativeZ" => -Vector3.UnitZ,
                _ => Vector3.Zero
            };
            yield return new(Joint(node), Joint(Index(rule.Value, "source")), kind, axis, Number(rule.Value, "weight", 1));
        }
    }

    private void ReadSprings()
    {
        var dynamics = _legacy ? Get(_vrm, "secondaryAnimation") : Get(Get(_root, "extensions"), "VRMC_springBone");
        var groups = new List<int[]>();
        foreach (var collider in Items(dynamics, "colliders"))
        {
            var shape = Get(collider, "shape");
            var capsule = Get(shape, "capsule");
            bool elongated = capsule.ValueKind == JsonValueKind.Object;
            var source = elongated ? capsule : Get(shape, "sphere");
            Vector3 offset = Vector(Get(source, "offset"));
            _colliders.Add(new(Joint(Index(collider, "node")), offset,
                elongated ? Vector(Get(source, "tail")) : offset, Number(source, "radius")));
        }
        foreach (var group in Items(dynamics, "colliderGroups"))
        {
            if (!_legacy)
            {
                groups.Add(Items(group, "colliders").Select(c => c.GetInt32()).ToArray());
                continue;
            }
            int first = _colliders.Count;
            foreach (var sphere in Items(group, "colliders"))
            {
                Vector3 offset = Direction(Get(sphere, "offset"));
                _colliders.Add(new(Joint(Index(group, "node")), offset, offset, Number(sphere, "radius")));
            }
            groups.Add(Enumerable.Range(first, _colliders.Count - first).ToArray());
        }

        List<SkeletonJoint> skeleton = _legacy && _package.Skeleton != null ? [.. _package.Skeleton.Joints] : [];
        foreach (var spring in Items(dynamics, _legacy ? "boneGroups" : "springs"))
        {
            int center = Index(spring, "center");
            int[] colliders = Items(spring, "colliderGroups").Select(c => c.GetInt32())
                .Where(i => (uint)i < (uint)groups.Count).SelectMany(i => groups[i])
                .Where(i => (uint)i < (uint)_colliders.Count).Distinct().ToArray();
            void Add(AvatarSpringJoint[] chain)
            {
                if (chain.Length >= 2)
                {
                    _springs.Add(new AvatarSpring
                    {
                        Name = Text(spring, _legacy ? "comment" : "name"),
                        CenterJointIndex = center < 0 ? -1 : Joint(center),
                        ColliderIndices = colliders,
                        Joints = chain
                    });
                }
            }
            AvatarSpringJoint Settings(JsonElement source, int joint) => new(joint, Number(source, "hitRadius"),
                Number(source, _legacy ? "stiffiness" : "stiffness", Number(source, "stiffness", 1)),
                Number(source, "gravityPower"), Direction(Get(source, "gravityDir"), -Vector3.UnitY), Number(source, "dragForce", 0.5f));
            if (!_legacy)
            {
                Add(Items(spring, "joints").Select(j => Settings(j, Joint(Index(j, "node")))).ToArray());
                continue;
            }

            foreach (var root in Items(spring, "bones"))
            {
                foreach (var chain in LegacyChains(root.GetInt32(), skeleton))
                {
                    Add(chain.Select(j => Settings(spring, j)).ToArray());
                }
            }
        }
        if (_package.Skeleton is { } original && skeleton.Count > original.Joints.Length)
        {
            _package.Skeleton = new AibouSkeleton { Name = original.Name, HeadBoneIndex = original.HeadBoneIndex, Joints = skeleton.ToArray() };
        }
    }

    private IEnumerable<int[]> LegacyChains(int root, List<SkeletonJoint> skeleton)
    {
        var nodes = _root.GetProperty("nodes");
        var pending = new Stack<(int Node, int Depth)>();
        var visited = new HashSet<int>();
        var path = new List<int>();
        pending.Push((root, 0));
        while (pending.TryPop(out var next))
        {
            if (!visited.Add(next.Node))
            {
                throw new InvalidDataException("A VRM spring hierarchy must be a tree.");
            }
            path.RemoveRange(next.Depth, path.Count - next.Depth);
            int joint = Joint(next.Node);
            path.Add(joint);
            bool leaf = true;
            foreach (var child in Items(nodes[next.Node], "children"))
            {
                pending.Push((child.GetInt32(), path.Count));
                leaf = false;
            }
            if (!leaf)
            {
                continue;
            }
            // VRM0 simulates the leaf itself, unlike VRM1 where the last node is the tip.
            Transform rest = skeleton[joint].RestLocalTransform;
            Vector3 axis = rest.Position.LengthSquared() > 1e-10f
                ? Vector3.Transform(Vector3.Normalize(rest.Position), Quaternion.Inverse(rest.Rotation)) : -Vector3.UnitY;
            path.Add(skeleton.Count);
            skeleton.Add(new SkeletonJoint
            {
                Name = skeleton[joint].Name + "_tip",
                ParentIndex = joint,
                RestLocalTransform = new Transform(axis * 0.07f, Quaternion.Identity, Vector3.One)
            });
            yield return path.ToArray();
        }
    }
}
