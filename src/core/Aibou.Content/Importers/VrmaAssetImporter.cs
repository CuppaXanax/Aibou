using System.Numerics;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Content.Importers;

/// <summary>Imports binary VRMC_vrm_animation 1.0 motion as a meshless model with a source skeleton and clips.</summary>
public sealed class VrmaAssetImporter : IAssetImporter
{
    /// <summary>Prefix of virtual joints whose translation X carries the named expression weight.</summary>
    public const string ExpressionPrefix = "vrma:expression:";

    /// <summary>Virtual joint whose local rotation carries gaze and rest position carries the head-relative origin.</summary>
    public const string LookAtJoint = "vrma:lookAt";

    /// <inheritdoc/>
    public string Name => nameof(VrmaAssetImporter);

    /// <inheritdoc/>
    public bool CanImport(string uri) => uri.EndsWith(".vrma", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public async Task<AibouModelPackage> ImportModelAsync(string uri, Stream stream, CancellationToken cancellationToken = default)
    {
        try
        {
            var (json, bin) = await GltfAssetImporter.ReadGlbAsync(uri, stream, cancellationToken).ConfigureAwait(false);
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("extensions", out var extensions) ||
                !extensions.TryGetProperty("VRMC_vrm_animation", out var motion) ||
                !motion.TryGetProperty("specVersion", out var version) || version.GetString() != "1.0")
            {
                throw new InvalidDataException($"'{uri}' requires VRMC_vrm_animation 1.0.");
            }

            var package = new AibouModelPackage { Name = Path.GetFileNameWithoutExtension(uri) };
            package.Skeleton = ReadSkeleton(root.GetProperty("nodes"), motion, package.Name, out int[] indices);
            foreach (var animation in root.GetProperty("animations").EnumerateArray())
            {
                cancellationToken.ThrowIfCancellationRequested();
                package.Animations.Add(ReadClip(root, animation, bin.Span, package.Skeleton, indices));
            }
            if (package.Animations.Count == 0)
            {
                throw new InvalidDataException($"'{uri}' contains no animations.");
            }
            return package;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException
            or IndexOutOfRangeException or ArgumentOutOfRangeException or FormatException or OverflowException)
        {
            throw new InvalidDataException($"Malformed VRMC_vrm_animation data in '{uri}'.", e);
        }
    }

    private static AibouSkeleton ReadSkeleton(JsonElement nodes, JsonElement motion, string name, out int[] indices)
    {
        int count = nodes.GetArrayLength();
        var bones = new string?[count];
        var tracks = new string?[count];
        var roles = new HashSet<string>(StringComparer.Ordinal);

        void Bind(JsonProperty binding, bool expression)
        {
            int node = binding.Value.GetProperty("node").GetInt32();
            string role = expression ? ExpressionPrefix + binding.Name : binding.Name;
            if ((uint)node >= (uint)count || bones[node] != null || tracks[node] != null ||
                string.IsNullOrWhiteSpace(binding.Name) || !char.IsLetter(role[0]) || !roles.Add(role))
            {
                throw new InvalidDataException($"Invalid or duplicate VRMA binding '{role}' on node {node}.");
            }
            if (expression)
            {
                tracks[node] = role;
            }
            else
            {
                bones[node] = role;
            }
        }

        if (motion.TryGetProperty("humanoid", out var humanoid))
        {
            foreach (var bone in humanoid.GetProperty("humanBones").EnumerateObject())
            {
                Bind(bone, false);
            }
        }
        if (motion.TryGetProperty("expressions", out var expressions))
        {
            foreach (var group in expressions.EnumerateObject())
            {
                if (group.Name is "preset" or "custom")
                {
                    foreach (var expression in group.Value.EnumerateObject())
                    {
                        Bind(expression, true);
                    }
                }
            }
        }
        Vector3 offset = default;
        if (motion.TryGetProperty("lookAt", out var lookAt) && lookAt.TryGetProperty("node", out var gazeNode))
        {
            int node = gazeNode.GetInt32();
            if ((uint)node >= (uint)count || bones[node] != null || tracks[node] != null)
            {
                throw new InvalidDataException($"Invalid VRMA lookAt node {node}.");
            }
            tracks[node] = LookAtJoint;
            if (lookAt.TryGetProperty("offsetFromHeadBone", out var xyz))
            {
                offset = new Vector3(xyz[0].GetSingle(), xyz[1].GetSingle(), xyz[2].GetSingle());
            }
        }

        var parents = new int[count];
        Array.Fill(parents, -1);
        for (int node = 0; node < count; node++)
        {
            if (!nodes[node].TryGetProperty("children", out var children))
            {
                continue;
            }
            foreach (var child in children.EnumerateArray())
            {
                int index = child.GetInt32();
                if ((uint)index >= (uint)count || parents[index] != -1)
                {
                    throw new InvalidDataException($"Invalid or multiply parented VRMA node {index}.");
                }
                parents[index] = node;
            }
        }

        // Pose evaluation expects parent-first order, even when the GLB lists children first.
        var queue = new Queue<int>();
        for (int node = 0; node < count; node++)
        {
            if (parents[node] == -1)
            {
                queue.Enqueue(node);
            }
        }
        indices = new int[count];
        var joints = new SkeletonJoint[count];
        int head = -1;
        int next = 0;
        while (queue.TryDequeue(out int node))
        {
            indices[node] = next;
            if (bones[node] == "head")
            {
                head = next;
            }
            // Namespace helper nodes to prevent name-based mapping from overriding the extension.
            string jointName = tracks[node] ?? bones[node] ?? $"vrma:node:{node}";
            Transform local = GltfAssetImporter.ReadLocalTransform(nodes[node], jointName);
            if (jointName == LookAtJoint)
            {
                local.Position = offset;
            }
            joints[next++] = new SkeletonJoint
            {
                Name = jointName,
                HumanoidBoneName = bones[node],
                ParentIndex = parents[node] < 0 ? -1 : indices[parents[node]],
                RestLocalTransform = local
            };
            if (nodes[node].TryGetProperty("children", out var children))
            {
                foreach (var child in children.EnumerateArray())
                {
                    queue.Enqueue(child.GetInt32());
                }
            }
        }
        if (next != count)
        {
            throw new InvalidDataException("Cycle in VRMA node hierarchy.");
        }
        return new AibouSkeleton { Name = name, Joints = joints, HeadBoneIndex = head };
    }

    private static AibouAnimationClip ReadClip(JsonElement root, JsonElement animation, ReadOnlySpan<byte> bin,
        AibouSkeleton skeleton, int[] indices)
    {
        var channels = new List<JointAnimationChannel>();
        var targets = new HashSet<(int, string?)>();
        var samplers = animation.GetProperty("samplers");
        float duration = 0;
        foreach (var channel in animation.GetProperty("channels").EnumerateArray())
        {
            var target = channel.GetProperty("target");
            int index = indices[target.GetProperty("node").GetInt32()];
            SkeletonJoint joint = skeleton.Joints[index];
            string? path = target.GetProperty("path").GetString();
            bool expression = joint.Name.StartsWith(ExpressionPrefix, StringComparison.Ordinal);
            if (!expression && joint.HumanoidBoneName == null && joint.Name != LookAtJoint)
            {
                continue;
            }
            bool rotation = path == "rotation";
            if (!targets.Add((index, path)) || joint.HumanoidBoneName is "leftEye" or "rightEye" ||
                !(rotation && !expression || path == "translation" && (expression || joint.HumanoidBoneName == "hips")))
            {
                throw new InvalidDataException($"Invalid or duplicate VRMA {path} channel for '{joint.Name}'.");
            }

            var sampler = samplers[channel.GetProperty("sampler").GetInt32()];
            string? interpolation = sampler.TryGetProperty("interpolation", out var mode) ? mode.GetString() : "LINEAR";
            if (interpolation is not ("LINEAR" or "STEP"))
            {
                throw new NotSupportedException($"Unsupported VRMA interpolation '{interpolation}'.");
            }
            int input = sampler.GetProperty("input").GetInt32();
            int output = sampler.GetProperty("output").GetInt32();
            int count = ValidateAccessor(root, input, "SCALAR", 4, bin.Length);
            if (ValidateAccessor(root, output, rotation ? "VEC4" : "VEC3", rotation ? 16 : 12, bin.Length) != count)
            {
                throw new InvalidDataException("VRMA sampler input and output counts differ.");
            }
            float[] times = GltfAssetImporter.ReadFloatArray(root, input, bin);
            for (int i = 0; i < count; i++)
            {
                if (!float.IsFinite(times[i]) || times[i] < 0 || (i > 0 && times[i] <= times[i - 1]))
                {
                    throw new InvalidDataException("VRMA times must be finite, nonnegative and strictly increasing.");
                }
            }
            duration = MathF.Max(duration, times[^1]);
            if (rotation)
            {
                Vector4[] values = GltfAssetImporter.ReadVec4Array(root, output, bin);
                var rotations = new Quaternion[count];
                for (int i = 0; i < count; i++)
                {
                    Vector4 q = values[i];
                    if (!float.IsFinite(q.LengthSquared()) || q.LengthSquared() < 1e-12f)
                    {
                        throw new InvalidDataException("Invalid VRMA quaternion.");
                    }
                    rotations[i] = Quaternion.Normalize(new Quaternion(q.X, q.Y, q.Z, q.W));
                }
                if (interpolation == "STEP")
                {
                    ExpandSteps(ref times, ref rotations);
                }
                channels.Add(new JointAnimationChannel { JointIndex = index, Times = times, Rotations = rotations });
            }
            else
            {
                Vector3[] positions = GltfAssetImporter.ReadVec3Array(root, output, bin);
                foreach (Vector3 position in positions)
                {
                    if (!float.IsFinite(position.LengthSquared()))
                    {
                        throw new InvalidDataException("Invalid VRMA translation.");
                    }
                }
                if (interpolation == "STEP")
                {
                    ExpandSteps(ref times, ref positions);
                }
                channels.Add(new JointAnimationChannel { JointIndex = index, Times = times, Translations = positions });
            }
        }
        if (channels.Count == 0)
        {
            throw new InvalidDataException("VRMA clip has no mapped animation channels.");
        }
        return new AibouAnimationClip
        {
            Name = animation.TryGetProperty("name", out var name) ? name.GetString() ?? skeleton.Name : skeleton.Name,
            DurationSeconds = duration,
            JointChannels = channels.ToArray()
        };
    }

    private static int ValidateAccessor(JsonElement root, int index, string type, int size, int binLength)
    {
        var accessor = root.GetProperty("accessors")[index];
        var view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
        int count = accessor.GetProperty("count").GetInt32();
        int length = view.GetProperty("byteLength").GetInt32();
        int start = view.TryGetProperty("byteOffset", out var v) ? v.GetInt32() : 0;
        int offset = accessor.TryGetProperty("byteOffset", out var a) ? a.GetInt32() : 0;
        int stride = view.TryGetProperty("byteStride", out var s) ? s.GetInt32() : size;
        if (accessor.GetProperty("type").GetString() != type || accessor.GetProperty("componentType").GetInt32() != 5126 ||
            accessor.TryGetProperty("sparse", out _) || view.GetProperty("buffer").GetInt32() != 0 ||
            count <= 0 || stride < size || start < 0 || offset < 0 || (long)start + length > binLength ||
            offset + (count - 1L) * stride + size > length)
        {
            throw new InvalidDataException($"Invalid VRMA float {type} accessor {index}.");
        }
        return count;
    }

    // Hold the preceding key until the last representable instant before the next one.
    private static void ExpandSteps<T>(ref float[] times, ref T[] values)
    {
        var expandedTimes = new List<float> { times[0] };
        var expandedValues = new List<T> { values[0] };
        for (int i = 1; i < times.Length; i++)
        {
            float before = MathF.BitDecrement(times[i]);
            if (before > times[i - 1])
            {
                expandedTimes.Add(before);
                expandedValues.Add(values[i - 1]);
            }
            expandedTimes.Add(times[i]);
            expandedValues.Add(values[i]);
        }
        times = expandedTimes.ToArray();
        values = expandedValues.ToArray();
    }
}
