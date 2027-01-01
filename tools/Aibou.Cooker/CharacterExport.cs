using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aibou.Animation.Humanoid;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Exporters;
using Aibou.Rendering.Anime;

namespace Aibou.Cooker;

internal static class CharacterExport
{
    public static void Write(AnimeCharacter character, CharacterModelAttribute options, string directory)
    {
        Directory.CreateDirectory(directory);
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data);
        var views = new JsonArray();
        var accessors = new JsonArray();
        var mesh = character.Mesh;
        var joints = character.Skeleton.Joints;
        var vertices = mesh.Vertices;
        if (mesh.SkinInfluences.Length != 0)
        {
            throw new NotSupportedException("Character export supports four weights per vertex.");
        }
        // Vertex alpha controls outline width, not opacity. Shader-only rows have no PBR equivalent.
        var surface = new AibouMesh { Name = mesh.Name, Vertices = [.. vertices], Indices = mesh.Indices, Lods = mesh.Lods };
        foreach (ref var v in surface.Vertices.AsSpan())
        {
            v.Color = Vector4.Clamp(v.Color with { W = 1 }, Vector4.Zero, Vector4.One);
            v.Tangent = Vector4.Zero;
            v.TexCoord1 = Vector2.Zero;
        }
        var primitive = GltfSceneBuilder.EncodeMesh(surface, writer, views, accessors, skinned: true);
        var attributes = primitive["attributes"]!;
        attributes["JOINTS_0"] = Add("VEC4", vertices.Length, 8, 5123);
        foreach (ref readonly var v in vertices.AsSpan())
        {
            writer.Write(checked((ushort)v.BoneIndex0));
            writer.Write(checked((ushort)v.BoneIndex1));
            writer.Write(checked((ushort)v.BoneIndex2));
            writer.Write(checked((ushort)v.BoneIndex3));
        }
        attributes["WEIGHTS_0"] = Add("VEC4", vertices.Length, 16);
        foreach (ref readonly var v in vertices.AsSpan())
        {
            writer.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in v.BoneWeights)));
        }
        var nodes = new JsonArray();
        var palette = new JsonArray();
        var roots = new JsonArray();
        int bind = Add("MAT4", joints.Length, 64);
        for (int i = 0; i < joints.Length; i++)
        {
            var joint = joints[i];
            Append(palette, i);
            var t = joint.RestLocalTransform;
            var q = t.Rotation;
            var node = new JsonObject
            {
                ["name"] = joint.Name, ["translation"] = Vec(t.Position), ["scale"] = Vec(t.Scale),
                ["rotation"] = new JsonArray(q.X, q.Y, q.Z, q.W)
            };
            Append(nodes, node);
            if (joint.ParentIndex < 0)
            {
                Append(roots, i);
            }
            else
            {
                var parent = nodes[joint.ParentIndex]!;
                Append((parent["children"] ??= new JsonArray()).AsArray(), i);
            }
            writer.Write(MemoryMarshal.AsBytes<Matrix4x4>([joint.InverseBindMatrix]));
        }
        int model = nodes.Count;
        Append(nodes, new JsonObject { ["mesh"] = 0, ["skin"] = 0, ["name"] = mesh.Name });
        Append(roots, model);
        var shape = new JsonObject { ["name"] = mesh.Name, ["primitives"] = new JsonArray(primitive) };
        var expressions = new JsonObject();
        if (mesh.MorphTargets.Length > 0)
        {
            var targets = new JsonArray();
            var labels = new JsonArray();
            foreach (var morph in mesh.MorphTargets)
            {
                int id = Add("VEC3", vertices.Length, 12);
                var min = new Vector3(float.MaxValue);
                var max = new Vector3(float.MinValue);
                foreach (var delta in morph.PositionDeltas)
                {
                    min = Vector3.Min(min, delta);
                    max = Vector3.Max(max, delta);
                }
                accessors[id]!["min"] = Vec(min);
                accessors[id]!["max"] = Vec(max);
                writer.Write(MemoryMarshal.AsBytes(morph.PositionDeltas.AsSpan()));
                var target = new JsonObject { ["POSITION"] = id };
                if (morph.NormalDeltas.Length != 0)
                {
                    target["NORMAL"] = Add("VEC3", vertices.Length, 12);
                    writer.Write(MemoryMarshal.AsBytes(morph.NormalDeltas.AsSpan()));
                }
                expressions[morph.Name] = new JsonObject
                {
                    ["morphTargetBinds"] = new JsonArray(new JsonObject { ["node"] = model, ["index"] = targets.Count, ["weight"] = 1 })
                };
                Append(targets, target);
                Append(labels, morph.Name);
            }
            primitive["targets"] = targets;
            shape["extras"] = new JsonObject { ["targetNames"] = labels };
        }
        primitive["material"] = 0;
        var root = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "Aibou" },
            ["nodes"] = nodes, ["scene"] = 0, ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = roots }),
            ["meshes"] = new JsonArray(shape),
            ["materials"] = new JsonArray(new JsonObject
            {
                ["doubleSided"] = true, ["pbrMetallicRoughness"] = new JsonObject { ["metallicFactor"] = 0 }
            }),
            ["skins"] = new JsonArray(new JsonObject { ["joints"] = palette, ["inverseBindMatrices"] = bind }),
            ["accessors"] = accessors, ["bufferViews"] = views,
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = data.Length })
        };
        if (options.Glb) { Save(".glb"); }
        if (options.Vrm)
        {
            AddAvatar(root, character, options, expressions);
            Save(".vrm");
        }

        void Save(string extension)
        {
            using var file = File.Create(Path.Combine(directory, options.Name + extension));
            using var json = new MemoryStream();
            using (var utf8 = new Utf8JsonWriter(json)) { root.WriteTo(utf8); }
            GlbContainer.Write(file, json.ToArray(), data.GetBuffer().AsSpan(0, (int)data.Length));
        }

        int Add(string type, int count, int stride, int component = 5126)
        {
            int id = accessors.Count;
            Append(accessors, new JsonObject
            {
                ["bufferView"] = views.Count, ["componentType"] = component, ["count"] = count, ["type"] = type
            });
            Append(views, new JsonObject { ["buffer"] = 0, ["byteOffset"] = data.Position, ["byteLength"] = checked(count * stride) });
            return id;
        }
    }

    private static JsonArray Vec(Vector3 v) => new(v.X, v.Y, v.Z);

    private static void Append(JsonArray array, JsonNode value) => array.Add(value);

    private static void AddAvatar(JsonObject root, AnimeCharacter character, CharacterModelAttribute options, JsonObject expressions)
    {
        var joints = character.Skeleton.Joints;
        var roles = new JsonObject();
        for (int i = 0; i < joints.Length; i++)
        {
            string role = joints[i].HumanoidBoneName ?? joints[i].Name;
            if (Enum.TryParse<HumanoidBone>(role, true, out var bone) && Enum.IsDefined(bone))
            {
                role = bone.ToString();
                roles.Add(char.ToLowerInvariant(role[0]) + role[1..], new JsonObject { ["node"] = i });
            }
        }
        var extensions = new JsonObject
        {
            ["VRMC_vrm"] = new JsonObject
            {
                ["specVersion"] = "1.0",
                ["meta"] = new JsonObject
                {
                    ["name"] = options.Name, ["authors"] = new JsonArray(options.Author),
                    ["licenseUrl"] = "https://vrm.dev/licenses/1.0/", ["otherLicenseUrl"] = options.License
                },
                ["humanoid"] = new JsonObject { ["humanBones"] = roles },
                ["expressions"] = new JsonObject { ["custom"] = expressions }
            }
        };
        var used = new JsonArray("VRMC_vrm");
        if (character.Springs.Length > 0)
        {
            Append(used, "VRMC_springBone");
            var springs = new JsonArray();
            foreach (var spring in character.Springs)
            {
                int child = Array.FindIndex(joints, j => j.ParentIndex == spring.JointIndex);
                if (child < 0) { throw new InvalidDataException("VRM springs require a child tip joint."); }
                Append(springs, new JsonObject
                {
                    ["name"] = joints[spring.JointIndex].Name,
                    ["joints"] = new JsonArray(new JsonObject
                    {
                        ["node"] = spring.JointIndex, ["dragForce"] = spring.Drag, ["stiffness"] = spring.Stiffness,
                        ["hitRadius"] = spring.HitRadius, ["gravityPower"] = spring.GravityPower,
                        ["gravityDir"] = Vec(spring.GravityDirection == default ? -Vector3.UnitY : spring.GravityDirection)
                    }, new JsonObject { ["node"] = child })
                });
            }
            extensions["VRMC_springBone"] = new JsonObject { ["specVersion"] = "1.0", ["springs"] = springs };
        }
        root["extensionsUsed"] = used;
        root["extensions"] = extensions;
    }
}
