using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Content.Exporters;

/// <summary>Assembles a glTF 2.0 scene of named, rigid parts from procedural meshes without a rendering device.</summary>
/// <remarks>
/// Meshes and materials are borrowed until writing. Reusing an object shares its data in the output.
/// Supply counterclockwise indexed triangles in model space. Only LOD zero is exported; the importer
/// regenerates runtime LODs. Skinning, morphs, textures and programmable materials are not baked.
/// </remarks>
public sealed class GltfSceneBuilder
{
    private readonly List<Node> _nodes = [];
    private sealed record Node(string Name, AibouMesh? Mesh, AibouMaterial? Material, Transform Local, int Parent);

    /// <summary>Adds a part or an empty pivot. Returns its index for use as a parent of later nodes.</summary>
    /// <param name="name">Name assigned to the node, independent of its geometry.</param>
    /// <param name="mesh">Triangle mesh, or null for a pivot.</param>
    /// <param name="material">Untextured metallic-roughness material, or null for the default material.</param>
    /// <param name="localTransform">Local scale, rotation and translation relative to the parent; defaults to identity.</param>
    /// <param name="parent">An earlier node index, or -1 for a root.</param>
    public int AddNode(string name, AibouMesh? mesh = null, AibouMaterial? material = null,
        Transform? localTransform = null, int parent = -1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(parent, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(parent, _nodes.Count);
        if (mesh is null && material is not null)
        {
            throw new ArgumentException("A pivot cannot have a material without a mesh.", nameof(material));
        }

        Transform local = localTransform ?? Transform.Identity;
        if (!Finite(local.Scale) || !Finite(local.Position) || !Unit(local.Rotation.LengthSquared()))
        {
            throw new ArgumentException($"Node '{name}' requires finite scale and translation and a unit rotation.", nameof(localTransform));
        }

        _nodes.Add(new Node(name, mesh, material, local, parent));
        return _nodes.Count - 1;
    }

    /// <summary>Writes a self-contained binary glTF 2.0 asset, leaving the destination open.</summary>
    public void WriteGlb(Stream destination) => Write(destination, binary: true);

    /// <summary>Writes readable glTF 2.0 JSON with an embedded data URI, leaving the destination open.</summary>
    public void WriteGltf(Stream destination) => Write(destination, binary: false);

    private void Write(Stream destination, bool binary)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var roots = new JsonArray();
        var nodes = new JsonArray();
        var meshes = new JsonArray();
        var materials = new JsonArray();
        var views = new JsonArray();
        var accessors = new JsonArray();
        var geometry = new Dictionary<AibouMesh, JsonObject>();
        var bindings = new Dictionary<(AibouMesh, AibouMaterial), int>();
        var palette = new Dictionary<AibouMaterial, int>();
        var fallback = new AibouMaterial { Name = "DefaultPBR" };
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.UTF8, leaveOpen: true);
        bool hasEmission = false;

        foreach (Node part in _nodes)
        {
            Transform local = part.Local;
            var node = new JsonObject { ["name"] = part.Name };
            if (local.Position != Vector3.Zero)
            {
                node["translation"] = Array3(local.Position);
            }

            if (local.Scale != Vector3.One)
            {
                node["scale"] = Array3(local.Scale);
            }

            if (local.Rotation != Quaternion.Identity)
            {
                Quaternion q = local.Rotation;
                node["rotation"] = new JsonArray(q.X, q.Y, q.Z, q.W);
            }
            if (part.Parent < 0)
            {
                Append(roots, nodes.Count);
            }
            else
            {
                JsonObject parent = nodes[part.Parent]?.AsObject()
                    ?? throw new InvalidOperationException("Parent node must be emitted before its child.");
                parent["children"] ??= new JsonArray();
                Append(parent["children"]?.AsArray()
                    ?? throw new InvalidOperationException("Parent child list must be a JSON array."), nodes.Count);
            }
            Append(nodes, node);
            if (part.Mesh is not { } mesh)
            {
                continue;
            }

            AibouMaterial material = part.Material ?? fallback;
            var key = (mesh, material);
            if (!bindings.TryGetValue(key, out int binding))
            {
                if (!geometry.TryGetValue(mesh, out JsonObject? shape))
                {
                    shape = EncodeMesh(mesh, writer, views, accessors);
                    geometry.Add(mesh, shape);
                }
                var primitive = shape.DeepClone().AsObject();
                if (!palette.TryGetValue(material, out int index))
                {
                    index = materials.Count;
                    Append(materials, EncodeMaterial(material, ref hasEmission));
                    palette.Add(material, index);
                }
                primitive["material"] = index;
                binding = meshes.Count;
                Append(meshes, new JsonObject { ["name"] = mesh.Name, ["primitives"] = new JsonArray(primitive) });
                bindings.Add(key, binding);
            }
            node["mesh"] = binding;
        }
        if (meshes.Count == 0)
        {
            throw new InvalidOperationException("Add at least one mesh before baking a scene.");
        }

        var buffer = new JsonObject { ["byteLength"] = data.Length };
        ReadOnlySpan<byte> bytes = data.GetBuffer().AsSpan(0, checked((int)data.Length));
        if (!binary)
        {
            buffer["uri"] = "data:application/octet-stream;base64," + Convert.ToBase64String(bytes);
        }

        var root = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "Aibou" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = roots }),
            ["nodes"] = nodes,
            ["meshes"] = meshes,
            ["materials"] = materials,
            ["buffers"] = new JsonArray(buffer),
            ["bufferViews"] = views,
            ["accessors"] = accessors
        };
        if (hasEmission)
        {
            root["extensionsUsed"] = new JsonArray(EmissionExtension);
        }

        using var json = new MemoryStream();
        using (var utf8 = new Utf8JsonWriter(binary ? json : destination, new JsonWriterOptions { Indented = !binary }))
        {
            root.WriteTo(utf8);
        }

        if (binary)
        {
            GlbContainer.Write(destination, json.GetBuffer().AsSpan(0, (int)json.Length), bytes);
        }
    }

    internal static JsonObject EncodeMesh(AibouMesh mesh, BinaryWriter writer, JsonArray views, JsonArray accessors, bool skinned = false)
    {
        if (!skinned && (mesh.MorphTargets.Length > 0 || mesh.HeadBoneIndex >= 0))
        {
            throw new NotSupportedException($"Mesh '{mesh.Name}' must be rigid. Bake a static pose first.");
        }

        AibouVertex[] vertices = mesh.Vertices;
        MeshLod? lod = mesh.Lods.Length == 0 ? null : Array.Find(mesh.Lods, static l => l.LodIndex == 0)
            ?? throw new InvalidDataException($"Mesh '{mesh.Name}' has no LOD zero.");
        uint start = lod?.IndexOffset ?? 0;
        uint count = lod?.IndexCount ?? (uint)mesh.Indices.Length;
        if (vertices.Length == 0 || count == 0 || count % 3 != 0 || (long)start + count > mesh.Indices.Length)
        {
            throw new InvalidDataException($"Mesh '{mesh.Name}' requires a nonempty, in-range LOD zero triangle list.");
        }

        bool normals = vertices[0].Normal != Vector3.Zero;
        bool tangents = vertices[0].Tangent != Vector4.Zero;
        bool colors = false, uv1 = false;
        BoundingBox bounds = BoundingBox.Empty;
        for (int i = 0; i < vertices.Length; ++i)
        {
            ref readonly AibouVertex v = ref vertices[i];
            if (!skinned && (v.BoneIndex0 != 0 || v.BoneIndex1 != 0 || v.BoneIndex2 != 0 || v.BoneIndex3 != 0 ||
                (v.BoneWeights != Vector4.Zero && v.BoneWeights != Vector4.UnitX)))
            {
                throw new NotSupportedException($"Mesh '{mesh.Name}' vertex {i} has skin weights. Bake a static pose first.");
            }

            if (!Finite(v.Position) || !Finite(v.TexCoord) || !Finite(v.TexCoord1) || !InRange(v.Color))
            {
                throw new InvalidDataException($"Mesh '{mesh.Name}' vertex {i} requires finite coordinates and color in [0,1].");
            }

            if (normals ? !Unit(v.Normal.LengthSquared()) : v.Normal != Vector3.Zero)
            {
                throw new InvalidDataException($"Mesh '{mesh.Name}' vertex {i}: supply unit normals or omit all normals.");
            }

            Vector4 t = v.Tangent;
            if (tangents ? !normals || MathF.Abs(t.W) != 1 || !Unit(new Vector3(t.X, t.Y, t.Z).LengthSquared()) : t != Vector4.Zero)
            {
                throw new InvalidDataException($"Mesh '{mesh.Name}' vertex {i}: tangents need normals, unit XYZ and W of +1 or -1.");
            }

            bounds.Encapsulate(v.Position);
            colors |= v.Color != Vector4.One;
            uv1 |= v.TexCoord1 != Vector2.Zero;
        }

        // Each view is tightly packed and consists entirely of four-byte components.
        var attributes = new JsonObject();
        int position = AddAccessor("VEC3", 12, vertices.Length);
        attributes["POSITION"] = position;
        accessors[position]!["min"] = Array3(bounds.Min);
        accessors[position]!["max"] = Array3(bounds.Max);
        foreach (ref readonly var v in vertices.AsSpan())
        {
            Write3(writer, v.Position);
        }

        if (normals)
        {
            attributes["NORMAL"] = AddAccessor("VEC3", 12, vertices.Length);
            foreach (ref readonly var v in vertices.AsSpan())
            {
                Write3(writer, v.Normal);
            }
        }
        if (tangents)
        {
            attributes["TANGENT"] = AddAccessor("VEC4", 16, vertices.Length);
            foreach (ref readonly var v in vertices.AsSpan())
            {
                Write4(writer, v.Tangent);
            }
        }
        attributes["TEXCOORD_0"] = AddAccessor("VEC2", 8, vertices.Length);
        foreach (ref readonly var v in vertices.AsSpan())
        {
            Write2(writer, v.TexCoord);
        }

        if (uv1)
        {
            attributes["TEXCOORD_1"] = AddAccessor("VEC2", 8, vertices.Length);
            foreach (ref readonly var v in vertices.AsSpan())
            {
                Write2(writer, v.TexCoord1);
            }
        }
        if (colors)
        {
            attributes["COLOR_0"] = AddAccessor("VEC4", 16, vertices.Length);
            foreach (ref readonly var v in vertices.AsSpan())
            {
                Write4(writer, v.Color);
            }
        }
        int indices = AddAccessor("SCALAR", 4, (int)count, index: true);
        foreach (uint i in mesh.Indices.AsSpan((int)start, (int)count))
        {
            if (i >= vertices.Length)
            {
                throw new InvalidDataException($"Mesh '{mesh.Name}' references missing vertex {i}.");
            }

            writer.Write(i);
        }
        return new JsonObject { ["attributes"] = attributes, ["indices"] = indices };

        int AddAccessor(string type, int stride, int length, bool index = false)
        {
            int id = accessors.Count;
            Append(views, new JsonObject
            {
                ["buffer"] = 0,
                ["byteOffset"] = writer.BaseStream.Position,
                ["byteLength"] = checked(length * stride),
                ["target"] = index ? 34963 : 34962
            });
            Append(accessors, new JsonObject
            {
                ["bufferView"] = id,
                ["componentType"] = index ? 5125 : 5126,
                ["count"] = length,
                ["type"] = type
            });
            return id;
        }
    }

    private const string EmissionExtension = "KHR_materials_emissive_strength";

    private static JsonObject EncodeMaterial(AibouMaterial material, ref bool hasEmission)
    {
        if (material.ShadingModel != MaterialShadingModel.PbrMetallicRoughness || material.ShaderTemplate is not null ||
            material.Textures.Count > 0 || material.BlendMode == MaterialBlendMode.Additive || material.CullMode == MaterialCullMode.Front)
        {
            throw new NotSupportedException($"Material '{material.Name}' needs an untextured metallic-roughness fallback.");
        }

        var color = material.GetVector(MaterialParameterNames.BaseColor, Vector4.One);
        float metallic = material.GetScalar(MaterialParameterNames.Metallic, 0);
        float roughness = material.GetScalar(MaterialParameterNames.Roughness, .8f);
        var glow = material.GetVector(MaterialParameterNames.Emissive);
        float strength = material.GetScalar(MaterialParameterNames.EmissiveStrength, 1);
        var rgb = new Vector3(glow.X, glow.Y, glow.Z);
        if (!InRange(color) || !InRange(metallic) || !InRange(roughness) || !InRange(material.AlphaCutoff) ||
            !Finite(rgb) || rgb.X < 0 || rgb.Y < 0 || rgb.Z < 0 || !float.IsFinite(strength) || strength < 0)
        {
            throw new InvalidDataException($"Material '{material.Name}' has invalid color, alpha or surface factors.");
        }

        var result = new JsonObject
        {
            ["name"] = material.Name,
            ["doubleSided"] = material.DoubleSided || material.CullMode == MaterialCullMode.None,
            ["pbrMetallicRoughness"] = new JsonObject
            {
                ["baseColorFactor"] = new JsonArray(color.X, color.Y, color.Z, color.W),
                ["metallicFactor"] = metallic,
                ["roughnessFactor"] = roughness
            }
        };
        if (material.BlendMode == MaterialBlendMode.AlphaBlend)
        {
            result["alphaMode"] = "BLEND";
        }
        else if (material.AlphaCutoff > 0)
        {
            result["alphaMode"] = "MASK";
            result["alphaCutoff"] = material.AlphaCutoff;
        }
        if (rgb != Vector3.Zero)
        {
            float scale = MathF.Max(1, MathF.Max(rgb.X, MathF.Max(rgb.Y, rgb.Z)));
            result["emissiveFactor"] = Array3(rgb / scale);
            strength *= scale;
            if (!float.IsFinite(strength))
            {
                throw new InvalidDataException($"Material '{material.Name}' emission overflows.");
            }

            if (strength != 1)
            {
                hasEmission = true;
                result["extensions"] = new JsonObject { [EmissionExtension] = new JsonObject { ["emissiveStrength"] = strength } };
            }
        }
        return result;
    }

    // Bind the JsonNode overload rather than the reflection-based generic Add<T>.
    private static void Append(JsonArray array, JsonNode item) => array.Add(item);
    private static bool Unit(float squaredLength) => MathF.Abs(squaredLength - 1) < .0001f;
    private static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);
    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    private static bool InRange(float x) => x is >= 0 and <= 1;
    private static bool InRange(Vector4 v) => InRange(v.X) && InRange(v.Y) && InRange(v.Z) && InRange(v.W);
    private static JsonArray Array3(Vector3 v) => new(v.X, v.Y, v.Z);
    private static void Write2(BinaryWriter writer, Vector2 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
    }
    private static void Write3(BinaryWriter writer, Vector3 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
    }
    private static void Write4(BinaryWriter writer, Vector4 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
        writer.Write(v.W);
    }
}
