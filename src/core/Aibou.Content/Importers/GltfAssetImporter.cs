using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using StbImageSharp;

namespace Aibou.Content.Importers;

/// <summary>
/// Imports binary glTF 2.0 (<c>.glb</c>) assets into runtime <see cref="AibouModelPackage"/> data, including PBR materials, embedded textures, skeletons, sparse morph targets, and animation clips.
/// Composable via <see cref="IGltfExtensionHandler"/> for glTF-based formats such as <see cref="VrmAssetImporter"/>.
/// </summary>
public sealed class GltfAssetImporter : IAssetImporter
{
    private const uint GlbMagic = 0x46546C67; // "glTF"
    private const uint ChunkJson = 0x4E4F534A; // "JSON"
    private const uint ChunkBin = 0x004E4942;  // "BIN\0"

    private readonly IReadOnlyList<IGltfExtensionHandler> _extensionHandlers;
    private readonly GltfSkinningOptions _skinningOptions;
    internal bool GenerateLods { get; set; } = true;

    /// <summary>Initializes a new <see cref="GltfAssetImporter"/> with no extension handlers.</summary>
    public GltfAssetImporter()
        : this(null)
    {
    }

    /// <summary>Initializes a new <see cref="GltfAssetImporter"/> with optional glTF extension handlers.</summary>
    /// <param name="extensionHandlers">Optional list of extension handlers invoked during document and material parsing.</param>
    public GltfAssetImporter(IReadOnlyList<IGltfExtensionHandler>? extensionHandlers)
        : this(extensionHandlers, null)
    {
    }

    /// <summary>Initializes an importer with extension handlers and explicit influence quality settings.</summary>
    public GltfAssetImporter(IReadOnlyList<IGltfExtensionHandler>? extensionHandlers, GltfSkinningOptions? skinningOptions)
    {
        _extensionHandlers = extensionHandlers ?? Array.Empty<IGltfExtensionHandler>();
        _skinningOptions = skinningOptions ?? new GltfSkinningOptions();
        _skinningOptions.Validate();
    }

    /// <summary>Gets the importer name.</summary>
    public string Name => "GltfBinaryImporter";

    /// <summary>Returns <see langword="true"/> for binary glTF 2.0 (<c>.glb</c>) asset URIs.</summary>
    public bool CanImport(string uri) =>
        uri.EndsWith(".glb", StringComparison.OrdinalIgnoreCase);

    /// <summary>Loads and imports a model asynchronously, returning the imported asset when complete.</summary>
    public async Task<AibouModelPackage> ImportModelAsync(string uri, Stream stream, CancellationToken cancellationToken = default) =>
        (await ImportModelWithDiagnosticsAsync(uri, stream, cancellationToken).ConfigureAwait(false)).Package;

    /// <summary>Imports a model and returns influence-reduction diagnostics scoped to that import.</summary>
    public async Task<ModelImportResult> ImportModelWithDiagnosticsAsync(
        string uri,
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        var (jsonBytes, binBytes) = await ReadGlbAsync(uri, stream, cancellationToken).ConfigureAwait(false);
        var skinningDiagnostics = new List<SkinInfluenceReductionDiagnostic>();
        AibouModelPackage package = ImportModel(uri, jsonBytes, binBytes, skinningDiagnostics);
        return new ModelImportResult(package, skinningDiagnostics.ToArray());
    }

    internal static async Task<(ReadOnlyMemory<byte> Json, ReadOnlyMemory<byte> Bin)> ReadGlbAsync(
        string uri, Stream stream, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReadOnlyMemory<byte> bytes;
        if (stream is MemoryStream memory && memory.TryGetBuffer(out var segment))
        {
            bytes = segment.AsMemory((int)memory.Position);
            memory.Position = memory.Length;
        }
        else
        {
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
            bytes = ms.GetBuffer().AsMemory(0, (int)ms.Length);
        }

        if (bytes.Length < 20)
        {
            throw new InvalidDataException($"Asset '{uri}' is too small to be a valid GLB file.");
        }

        uint magic = BitConverter.ToUInt32(bytes.Span);
        if (magic != GlbMagic)
        {
            throw new InvalidDataException($"Asset '{uri}' does not start with GLB magic header.");
        }

        int pos = 12;
        ReadOnlyMemory<byte> jsonBytes = default;
        ReadOnlyMemory<byte> binBytes = default;

        while (pos + 8 <= bytes.Length)
        {
            uint chunkLen = BitConverter.ToUInt32(bytes.Span[pos..]);
            uint chunkType = BitConverter.ToUInt32(bytes.Span[(pos + 4)..]);
            pos += 8;
            if (pos + chunkLen > bytes.Length)
            {
                break;
            }

            if (chunkType == ChunkJson)
            {
                jsonBytes = bytes.Slice(pos, (int)chunkLen);
            }
            else if (chunkType == ChunkBin)
            {
                binBytes = bytes.Slice(pos, (int)chunkLen);
            }

            pos += (int)chunkLen;
        }

        return (jsonBytes, binBytes);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "StbImageSharp throws System.Exception on malformed embedded glTF images; skip gracefully.")]
    private AibouModelPackage ImportModel(
        string uri,
        ReadOnlyMemory<byte> jsonBytes,
        ReadOnlyMemory<byte> binBytes,
        List<SkinInfluenceReductionDiagnostic> skinningDiagnostics)
    {
        using JsonDocument doc = JsonDocument.Parse(jsonBytes);
        JsonElement root = doc.RootElement;
        var pkg = new AibouModelPackage { Name = Path.GetFileNameWithoutExtension(uri) };
        bool rotateRoot180Y = false;
        for (int h = 0; h < _extensionHandlers.Count; h++)
        {
            if (_extensionHandlers[h].ShouldRotateRoot180Y(root))
            {
                rotateRoot180Y = true;
                break;
            }
        }

        // 0. Parse Embedded Images & Textures (PNG/JPEG -> RGBA8 via StbImageSharp)
        var imageIndexToTexIndex = new Dictionary<int, int>();
        if (root.TryGetProperty("images", out var imagesEl) && root.TryGetProperty("bufferViews", out var bvEl))
        {
            int imgIdx = 0;
            foreach (var img in imagesEl.EnumerateArray())
            {
                if (img.TryGetProperty("bufferView", out var imgBvProp))
                {
                    var bv = bvEl[imgBvProp.GetInt32()];
                    int offset = bv.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0;
                    int length = bv.GetProperty("byteLength").GetInt32();
                    if (offset + length <= binBytes.Length)
                    {
                        try
                        {
                            byte[] imgData = binBytes.Slice(offset, length).ToArray();
                            var decoded = ImageResult.FromMemory(imgData, ColorComponents.RedGreenBlueAlpha);
                            string imgName = img.TryGetProperty("name", out var iname) ? iname.GetString() ?? $"Tex_{imgIdx}" : $"Tex_{imgIdx}";
                            imageIndexToTexIndex[imgIdx] = pkg.Textures.Count;
                            pkg.Textures.Add(new AibouTexture
                            {
                                Name = imgName,
                                Width = (uint)decoded.Width,
                                Height = (uint)decoded.Height,
                                RgbaPixels = decoded.Data,
                                IsSrgb = true
                            });
                        }
                        catch { /* skip malformed embedded image */ }
                    }
                }
                imgIdx++;
            }
        }

        var textureIndexToPkgIndex = new Dictionary<int, int>();
        if (root.TryGetProperty("textures", out var texturesEl))
        {
            int tIdx = 0;
            foreach (var tex in texturesEl.EnumerateArray())
            {
                if (tex.TryGetProperty("source", out var srcProp) && imageIndexToTexIndex.TryGetValue(srcProp.GetInt32(), out int pkgTexIdx))
                {
                    textureIndexToPkgIndex[tIdx] = pkgTexIdx;
                }
                tIdx++;
            }
        }

        // 1. Parse Materials (PBR + baseColorTexture + extension handlers)
        if (root.TryGetProperty("materials", out var matsEl))
        {
            foreach (var mat in matsEl.EnumerateArray())
            {
                AibouMaterial parsedMat = ParseMaterial(mat, textureIndexToPkgIndex, out var materialTextures);
                for (int h = 0; h < _extensionHandlers.Count; h++)
                {
                    parsedMat = _extensionHandlers[h].OnMaterialParsed(mat, parsedMat);
                }
                pkg.Materials.Add(parsedMat);
                pkg.MaterialTextureIndices.Add(materialTextures);
            }
        }
        if (pkg.Materials.Count == 0)
        {
            pkg.Materials.Add(new AibouMaterial { Name = "DefaultPBR" });
            pkg.MaterialTextureIndices.Add(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        }

        // 2. Parse Meshes (Vertices, Indices, Skinning attributes, Morph targets, per-primitive material)
        if (root.TryGetProperty("meshes", out var meshesEl))
        {
            int meshIdx = 0;
            foreach (var meshEl in meshesEl.EnumerateArray())
            {
                string meshName = meshEl.TryGetProperty("name", out var mn) ? mn.GetString() ?? $"Mesh_{meshIdx}" : $"Mesh_{meshIdx}";
                if (meshEl.TryGetProperty("primitives", out var primsEl))
                {
                    int primIdx = 0;
                    foreach (var prim in primsEl.EnumerateArray())
                    {
                        int matIdx = prim.TryGetProperty("material", out var matProp) ? matProp.GetInt32() : 0;
                        pkg.Meshes.Add(ParsePrimitive(
                            $"{meshName}_p{primIdx}",
                            root,
                            prim,
                            binBytes.Span,
                            rotateRoot180Y,
                            skinningDiagnostics));
                        pkg.MeshMaterialIndices.Add(matIdx);
                        primIdx++;
                    }
                }
                meshIdx++;
            }
        }

        // 3. Run document-level extension handlers (e.g., humanoid bone maps, facial expressions)
        var humanoidMap = new Dictionary<int, string>();
        for (int h = 0; h < _extensionHandlers.Count; h++)
        {
            _extensionHandlers[h].OnDocumentParsed(root, pkg, humanoidMap);
        }

        // 4. Parse Skeleton / Skins
        Dictionary<int, int>? nodeToJoint = null;
        Dictionary<(int Skin, int Node), int>? skinJointBindings = null;
        var bindings = _extensionHandlers.OfType<IGltfBindingHandler>().ToArray();
        var additionalJoints = bindings.SelectMany(handler => handler.GetAdditionalJoints(root))
            .Concat(humanoidMap.Keys).Distinct().ToArray();
        if ((root.TryGetProperty("skins", out var skinsEl) && skinsEl.GetArrayLength() > 0) || additionalJoints.Length != 0)
        {
            pkg.Skeleton = ParseSkeleton(root, skinsEl, binBytes.Span, humanoidMap, rotateRoot180Y, additionalJoints,
                out nodeToJoint, out skinJointBindings);
            if (root.TryGetProperty("nodes", out var nodes))
            {
                var remappedMeshes = new HashSet<int>();
                var meshSkins = new Dictionary<int, int>();
                int headNode = -1;
                foreach (var joint in nodeToJoint)
                {
                    if (joint.Value == pkg.Skeleton.HeadBoneIndex)
                    {
                        headNode = joint.Key;
                        break;
                    }
                }

                foreach (var node in nodes.EnumerateArray())
                {
                    if (!node.TryGetProperty("mesh", out var meshProp) ||
                        !node.TryGetProperty("skin", out var skinProp))
                    {
                        continue;
                    }

                    int meshIndex = meshProp.GetInt32();
                    int skinIndex = skinProp.GetInt32();
                    if (!root.TryGetProperty("meshes", out var meshDefs) ||
                        (uint)meshIndex >= (uint)meshDefs.GetArrayLength() ||
                        skinsEl.ValueKind != JsonValueKind.Array || (uint)skinIndex >= (uint)skinsEl.GetArrayLength())
                    {
                        continue;
                    }

                    if (meshSkins.TryGetValue(meshIndex, out int previousSkin) && previousSkin != skinIndex)
                    {
                        throw new InvalidDataException($"Mesh {meshIndex} is referenced by multiple skins with different joint orders.");
                    }

                    meshSkins[meshIndex] = skinIndex;
                    int primitiveStart = 0;
                    for (int i = 0; i < meshIndex; i++)
                    {
                        primitiveStart += meshDefs[i].GetProperty("primitives").GetArrayLength();
                    }

                    int primitiveCount = meshDefs[meshIndex].GetProperty("primitives").GetArrayLength();
                    for (int i = primitiveStart; i < primitiveStart + primitiveCount; i++)
                    {
                        var mesh = pkg.Meshes[i];
                        mesh.HeadBoneIndex = headNode >= 0 &&
                            skinJointBindings.TryGetValue((skinIndex, headNode), out int headBinding)
                            ? headBinding : pkg.Skeleton.HeadBoneIndex;
                        if (!remappedMeshes.Add(i))
                        {
                            continue;
                        }

                        var skinJoints = skinsEl[skinIndex].GetProperty("joints");
                        var localToUnified = new uint[skinJoints.GetArrayLength()];
                        for (int j = 0; j < localToUnified.Length; j++)
                        {
                            localToUnified[j] = (uint)skinJointBindings[(skinIndex, skinJoints[j].GetInt32())];
                        }

                        for (int v = 0; v < mesh.Vertices.Length; v++)
                        {
                            ref var vertex = ref mesh.Vertices[v];
                            vertex.BoneIndex0 = RemapJoint(vertex.BoneIndex0, localToUnified);
                            vertex.BoneIndex1 = RemapJoint(vertex.BoneIndex1, localToUnified);
                            vertex.BoneIndex2 = RemapJoint(vertex.BoneIndex2, localToUnified);
                            vertex.BoneIndex3 = RemapJoint(vertex.BoneIndex3, localToUnified);
                        }
                        foreach (ref var influence in mesh.SkinInfluences.AsSpan())
                        {
                            influence.BoneIndex = RemapJoint(influence.BoneIndex, localToUnified);
                        }
                    }
                }
            }
        }

        foreach (var handler in bindings)
        {
            handler.ResolveBindings(root, pkg, nodeToJoint ?? new Dictionary<int, int>(), textureIndexToPkgIndex);
        }

        if (pkg.Skeleton is null && !rotateRoot180Y && pkg.Meshes.Count != 0)
        {
            ReadRigidScene(root, pkg);
        }

        // 5. Parse Animations (skeletal TRS + morph weights)
        if (root.TryGetProperty("animations", out var animsEl))
        {
            foreach (var animEl in animsEl.EnumerateArray())
            {
                pkg.Animations.Add(ParseAnimation(root, animEl, binBytes.Span, rotateRoot180Y, nodeToJoint, skinJointBindings));
            }
        }

        return pkg;
    }

    private static void ReadRigidScene(JsonElement root, AibouModelPackage package)
    {
        if (!root.TryGetProperty("scenes", out var scenes) || scenes.GetArrayLength() == 0 ||
            !root.TryGetProperty("nodes", out var nodes))
        {
            return;
        }

        int scene = root.TryGetProperty("scene", out var selected) ? selected.GetInt32() : 0;
        if ((uint)scene >= (uint)scenes.GetArrayLength())
        {
            throw new InvalidDataException("Invalid default scene index.");
        }

        if (!scenes[scene].TryGetProperty("nodes", out var roots))
        {
            return;
        }

        // Each glTF mesh maps to one or more consecutive primitive definitions in the package.
        JsonElement meshes = root.GetProperty("meshes");
        var offsets = new int[meshes.GetArrayLength() + 1];
        for (int i = 0; i < offsets.Length - 1; ++i)
        {
            offsets[i + 1] = offsets[i] + meshes[i].GetProperty("primitives").GetArrayLength();
        }

        var pending = new Queue<(int Index, int Parent)>();
        var visited = new bool[nodes.GetArrayLength()];
        foreach (var index in roots.EnumerateArray())
        {
            pending.Enqueue((index.GetInt32(), -1));
        }

        while (pending.TryDequeue(out var entry))
        {
            if ((uint)entry.Index >= (uint)visited.Length || visited[entry.Index])
            {
                throw new InvalidDataException($"Missing or repeated rigid node {entry.Index}.");
            }

            visited[entry.Index] = true;
            JsonElement node = nodes[entry.Index];
            string name = node.TryGetProperty("name", out var label) ? label.GetString() ?? string.Empty : $"Node_{entry.Index}";
            int first = -1, count = 0;
            if (node.TryGetProperty("mesh", out var reference))
            {
                int mesh = reference.GetInt32();
                if ((uint)mesh >= (uint)meshes.GetArrayLength())
                {
                    throw new InvalidDataException($"Node '{name}' references missing mesh {mesh}.");
                }

                first = offsets[mesh];
                count = offsets[mesh + 1] - first;
            }
            int parent = package.Nodes.Count;
            package.Nodes.Add(new ModelNode(name, entry.Parent, ReadLocalTransform(node, name), first, count));
            if (node.TryGetProperty("children", out var children))
            {
                foreach (var child in children.EnumerateArray())
                {
                    pending.Enqueue((child.GetInt32(), parent));
                }
            }
        }
        if (!package.Nodes.Exists(static node => node.PrimitiveCount > 0))
        {
            package.Nodes.Clear();
        }
    }

    internal static Transform ReadLocalTransform(JsonElement node, string name)
    {
        Vector3 t = Vector3.Zero;
        Quaternion r = Quaternion.Identity;
        Vector3 s = Vector3.One;
        if (node.TryGetProperty("translation", out var te) && te.GetArrayLength() == 3)
        {
            t = new Vector3(te[0].GetSingle(), te[1].GetSingle(), te[2].GetSingle());
        }

        if (node.TryGetProperty("rotation", out var re) && re.GetArrayLength() == 4)
        {
            r = new Quaternion(re[0].GetSingle(), re[1].GetSingle(), re[2].GetSingle(), re[3].GetSingle());
        }

        if (node.TryGetProperty("scale", out var se) && se.GetArrayLength() == 3)
        {
            s = new Vector3(se[0].GetSingle(), se[1].GetSingle(), se[2].GetSingle());
        }

        if (node.TryGetProperty("matrix", out var m) && m.GetArrayLength() == 16)
        {
            Matrix4x4 matrix = new(
                m[0].GetSingle(), m[1].GetSingle(), m[2].GetSingle(), m[3].GetSingle(),
                m[4].GetSingle(), m[5].GetSingle(), m[6].GetSingle(), m[7].GetSingle(),
                m[8].GetSingle(), m[9].GetSingle(), m[10].GetSingle(), m[11].GetSingle(),
                m[12].GetSingle(), m[13].GetSingle(), m[14].GetSingle(), m[15].GetSingle());
            if (!Matrix4x4.Decompose(matrix, out s, out r, out t))
            {
                throw new InvalidDataException($"Node '{name}' has a non-decomposable transform.");
            }
        }
        return new Transform(t, r, s);
    }

    private static AibouMaterial ParseMaterial(JsonElement mat, Dictionary<int, int> textureIndexToPkgIndex, out Dictionary<string, int> materialTextures)
    {
        materialTextures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        string name = mat.TryGetProperty("name", out var n) ? n.GetString() ?? "Material" : "Material";
        Vector4 baseColor = Vector4.One;
        float metallic = 0.0f;
        float roughness = 0.8f;
        float alphaCutoff = 0.0f;
        MaterialBlendMode blendMode = MaterialBlendMode.Opaque;
        bool doubleSided = mat.TryGetProperty("doubleSided", out var ds) && ds.GetBoolean();

        if (mat.TryGetProperty("alphaMode", out var am))
        {
            string? mode = am.GetString();
            if (string.Equals(mode, "MASK", StringComparison.OrdinalIgnoreCase))
            {
                alphaCutoff = mat.TryGetProperty("alphaCutoff", out var ac) ? ac.GetSingle() : 0.5f;
            }
            else if (string.Equals(mode, "BLEND", StringComparison.OrdinalIgnoreCase))
            {
                blendMode = MaterialBlendMode.AlphaBlend;
            }
        }

        if (mat.TryGetProperty("pbrMetallicRoughness", out var pbr))
        {
            if (pbr.TryGetProperty("baseColorFactor", out var bcf) && bcf.GetArrayLength() == 4)
            {
                baseColor = new Vector4(bcf[0].GetSingle(), bcf[1].GetSingle(), bcf[2].GetSingle(), bcf[3].GetSingle());
            }
            if (pbr.TryGetProperty("metallicFactor", out var mf))
            {
                metallic = mf.GetSingle();
            }

            if (pbr.TryGetProperty("roughnessFactor", out var rf))
            {
                roughness = rf.GetSingle();
            }

            if (pbr.TryGetProperty("baseColorTexture", out var bct) &&
                bct.TryGetProperty("index", out var bctIdx) &&
                textureIndexToPkgIndex.TryGetValue(bctIdx.GetInt32(), out int resolvedTex))
            {
                materialTextures[MaterialParameterNames.BaseColor] = resolvedTex;
            }
            if (pbr.TryGetProperty("metallicRoughnessTexture", out var mrt) &&
                mrt.TryGetProperty("index", out var mrtIdx) &&
                textureIndexToPkgIndex.TryGetValue(mrtIdx.GetInt32(), out int metalRoughTex))
            {
                materialTextures[MaterialParameterNames.MetalRough] = metalRoughTex;
            }
        }
        if (mat.TryGetProperty("normalTexture", out var nt) &&
            nt.TryGetProperty("index", out var ntIdx) &&
            textureIndexToPkgIndex.TryGetValue(ntIdx.GetInt32(), out int normalTex))
        {
            materialTextures[MaterialParameterNames.Normal] = normalTex;
        }

        if (mat.TryGetProperty("emissiveTexture", out var et) &&
            et.TryGetProperty("index", out var etIdx) &&
            textureIndexToPkgIndex.TryGetValue(etIdx.GetInt32(), out int emissiveTex))
        {
            materialTextures[MaterialParameterNames.Emissive] = emissiveTex;
        }

        if (mat.TryGetProperty("occlusionTexture", out var ot) &&
            ot.TryGetProperty("index", out var otIdx) &&
            textureIndexToPkgIndex.TryGetValue(otIdx.GetInt32(), out int occlusionTex))
        {
            materialTextures[MaterialParameterNames.Occlusion] = occlusionTex;
        }

        float normalScale = mat.TryGetProperty("normalTexture", out var normalInfo) &&
            normalInfo.TryGetProperty("scale", out var scale) ? scale.GetSingle() : 1f;
        float occlusionStrength = mat.TryGetProperty("occlusionTexture", out var occlusionInfo) &&
            occlusionInfo.TryGetProperty("strength", out var strength) ? strength.GetSingle() : 1f;
        Vector4 emissiveColor = Vector4.Zero;
        if (mat.TryGetProperty("emissiveFactor", out var emissiveFactor) && emissiveFactor.GetArrayLength() == 3)
        {
            emissiveColor = new Vector4(emissiveFactor[0].GetSingle(), emissiveFactor[1].GetSingle(), emissiveFactor[2].GetSingle(), 0f);
        }

        MaterialShadingModel shadingModel = MaterialShadingModel.PbrMetallicRoughness;
        Vector4 shadeColor = new(baseColor.X * 0.65f, baseColor.Y * 0.6f, baseColor.Z * 0.72f, 1f);
        float shadingShift = -0.1f;
        float shadingToony = 0.85f;
        Vector3 rimColor = new(0.85f, 0.9f, 1.0f);
        float rimPower = 3.0f;
        float outlineWidth = 0.0f;
        float emissiveStrength = 1f;

        if (mat.TryGetProperty("extensions", out var ext) &&
            ext.TryGetProperty("KHR_materials_emissive_strength", out var emissiveExtension) &&
            emissiveExtension.TryGetProperty("emissiveStrength", out var emission))
        {
            emissiveStrength = emission.GetSingle();
        }

        return new AibouMaterial
        {
            Name = name,
            ShadingModel = shadingModel,
            BlendMode = blendMode,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = baseColor,
                [MaterialParameterNames.ShadeColor] = shadeColor,
                [MaterialParameterNames.RimColor] = new Vector4(rimColor, 0f),
                [MaterialParameterNames.Emissive] = emissiveColor
            },
            Scalars = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.Metallic] = metallic,
                [MaterialParameterNames.Roughness] = roughness,
                [MaterialParameterNames.NormalScale] = normalScale,
                [MaterialParameterNames.OcclusionStrength] = occlusionStrength,
                [MaterialParameterNames.EmissiveStrength] = emissiveStrength,
                [MaterialParameterNames.ShadeShift] = shadingShift,
                [MaterialParameterNames.Toony] = shadingToony,
                [MaterialParameterNames.RimPower] = rimPower,
                [MaterialParameterNames.OutlineWidth] = outlineWidth
            },
            AlphaCutoff = alphaCutoff,
            DoubleSided = doubleSided
        };
    }

    private AibouMesh ParsePrimitive(
        string meshName,
        JsonElement root,
        JsonElement prim,
        ReadOnlySpan<byte> bin,
        bool normalizeVrm0,
        List<SkinInfluenceReductionDiagnostic> skinningDiagnostics)
    {
        var attrs = prim.GetProperty("attributes");
        Vector3[] positions = ReadVec3Array(root, attrs.GetProperty("POSITION").GetInt32(), bin);
        Vector3[] normals = attrs.TryGetProperty("NORMAL", out var normAcc)
            ? ReadVec3Array(root, normAcc.GetInt32(), bin)
            : CreateDefaultNormals(positions.Length);
        Vector4[]? tangents = attrs.TryGetProperty("TANGENT", out var tangentAcc)
            ? ReadVec4Array(root, tangentAcc.GetInt32(), bin) : null;
        Vector2[] uvs = attrs.TryGetProperty("TEXCOORD_0", out var uvAcc)
            ? ReadTexCoordArray(root, uvAcc.GetInt32(), bin)
            : new Vector2[positions.Length];
        Vector2[]? uvs1 = attrs.TryGetProperty("TEXCOORD_1", out var uv1Acc)
            ? ReadTexCoordArray(root, uv1Acc.GetInt32(), bin)
            : null;
        Vector4[]? colors = attrs.TryGetProperty("COLOR_0", out var colorAcc)
            ? ReadColorArray(root, colorAcc.GetInt32(), bin)
            : null;

        var jointSets = new List<uint[]>();
        var weightSets = new List<Vector4[]>();
        for (int set = 0; ; set++)
        {
            bool hasJoints = attrs.TryGetProperty($"JOINTS_{set}", out var jointAccessor);
            bool hasWeights = attrs.TryGetProperty($"WEIGHTS_{set}", out var weightAccessor);
            if (!hasJoints && !hasWeights)
            {
                bool hasLaterSet = attrs.EnumerateObject().Any(p =>
                    (p.Name.StartsWith("JOINTS_", StringComparison.Ordinal) || p.Name.StartsWith("WEIGHTS_", StringComparison.Ordinal))
                    && int.TryParse(p.Name.AsSpan(p.Name.IndexOf('_', StringComparison.Ordinal) + 1), out int parsed) && parsed > set);
                if (hasLaterSet)
                {
                    throw new InvalidDataException($"Mesh '{meshName}' has a gap in its JOINTS_n/WEIGHTS_n attribute sets.");
                }
                break;
            }
            if (!hasJoints || !hasWeights)
            {
                throw new InvalidDataException($"Mesh '{meshName}' must provide both JOINTS_{set} and WEIGHTS_{set}.");
            }
            uint[] jointValues = ReadJointsUInt4(root, jointAccessor.GetInt32(), bin);
            Vector4[] weightValues = ReadSkinWeights(root, weightAccessor.GetInt32(), bin);
            if (jointValues.Length != positions.Length * 4 || weightValues.Length != positions.Length)
            {
                throw new InvalidDataException($"Mesh '{meshName}' skin attributes do not match its vertex count.");
            }
            jointSets.Add(jointValues);
            weightSets.Add(weightValues);
        }

        var vertices = new AibouVertex[positions.Length];
        var allInfluences = new List<AibouSkinInfluence>[positions.Length];
        int reducedVertices = 0;
        float maxDiscardedWeight = 0f;
        float totalDiscardedWeight = 0f;
        for (int i = 0; i < positions.Length; i++)
        {
            var influences = new List<AibouSkinInfluence>(System.Math.Max(1, jointSets.Count * 4));
            for (int set = 0; set < jointSets.Count; set++)
            {
                Vector4 setWeights = weightSets[set][i];
                for (int lane = 0; lane < 4; lane++)
                {
                    float weight = setWeights[lane];
                    if (!float.IsFinite(weight) || weight < 0f)
                    {
                        throw new InvalidDataException($"Mesh '{meshName}' vertex {i} has a non-finite or negative skin weight.");
                    }
                    if (weight > 0f)
                    {
                        influences.Add(new AibouSkinInfluence
                        {
                            BoneIndex = jointSets[set][i * 4 + lane],
                            Weight = weight
                        });
                    }
                }
            }
            if (influences.Count == 0)
            {
                influences.Add(new AibouSkinInfluence { Weight = 1f });
            }
            if (influences.Count > _skinningOptions.MaximumInfluences)
            {
                if (_skinningOptions.ReductionPolicy == SkinInfluenceReductionPolicy.Reject)
                {
                    throw new InvalidDataException($"Mesh '{meshName}' vertex {i} has {influences.Count} skin influences; maximum is {_skinningOptions.MaximumInfluences}.");
                }
                influences.Sort(static (a, b) => b.Weight.CompareTo(a.Weight));
                double originalWeightSum = 0d;
                foreach (AibouSkinInfluence influence in influences)
                {
                    originalWeightSum += influence.Weight;
                }
                for (int dropped = _skinningOptions.MaximumInfluences; dropped < influences.Count; dropped++)
                {
                    float discarded = (float)(influences[dropped].Weight / originalWeightSum);
                    maxDiscardedWeight = MathF.Max(maxDiscardedWeight, discarded);
                    totalDiscardedWeight += discarded;
                }
                influences.RemoveRange(_skinningOptions.MaximumInfluences, influences.Count - _skinningOptions.MaximumInfluences);
                reducedVertices++;
            }
            double sum = 0d;
            foreach (AibouSkinInfluence influence in influences)
            {
                sum += influence.Weight;
            }
            float inverseSum = sum > 1e-20d ? (float)(1d / sum) : 1f;
            for (int j = 0; j < influences.Count; j++)
            {
                AibouSkinInfluence influence = influences[j];
                influence.Weight *= inverseSum;
                influences[j] = influence;
            }
            allInfluences[i] = influences;

            vertices[i] = new AibouVertex
            {
                Position = normalizeVrm0 ? RotateYHalfTurn(positions[i]) : positions[i],
                Normal = normalizeVrm0 ? RotateYHalfTurn(normals[i]) : normals[i],
                TexCoord = uvs[i],
                Tangent = tangents is not null
                    ? (normalizeVrm0 ? new Vector4(RotateYHalfTurn(new Vector3(tangents[i].X, tangents[i].Y,
                        tangents[i].Z)), tangents[i].W) : tangents[i])
                    : new Vector4(normalizeVrm0 ? -1f : 1f, 0f, 0f, 1f),
                BoneIndex0 = influences.Count > 0 ? influences[0].BoneIndex : 0,
                BoneIndex1 = influences.Count > 1 ? influences[1].BoneIndex : 0,
                BoneIndex2 = influences.Count > 2 ? influences[2].BoneIndex : 0,
                BoneIndex3 = influences.Count > 3 ? influences[3].BoneIndex : 0,
                BoneWeights = new Vector4(
                    influences.Count > 0 ? influences[0].Weight : 0f,
                    influences.Count > 1 ? influences[1].Weight : 0f,
                    influences.Count > 2 ? influences[2].Weight : 0f,
                    influences.Count > 3 ? influences[3].Weight : 0f),
                Color = colors != null ? colors[i] : Vector4.One,
                TexCoord1 = uvs1 != null ? uvs1[i] : Vector2.Zero
            };
        }

        uint[] indices = prim.TryGetProperty("indices", out var idxAcc)
            ? ReadIndexArray(root, idxAcc.GetInt32(), bin)
            : CreateSequentialIndices(positions.Length);

        var morphs = new List<AibouMorphTarget>();
        if (prim.TryGetProperty("targets", out var targetsEl))
        {
            int mIdx = 0;
            foreach (var target in targetsEl.EnumerateArray())
            {
                Vector3[] posDeltas = target.TryGetProperty("POSITION", out var tpAcc)
                    ? ReadVec3Array(root, tpAcc.GetInt32(), bin)
                    : new Vector3[positions.Length];
                Vector3[] normalDeltas = target.TryGetProperty("NORMAL", out var tnAcc)
                    ? ReadVec3Array(root, tnAcc.GetInt32(), bin)
                    : new Vector3[positions.Length];
                if (normalizeVrm0)
                {
                    for (int i = 0; i < positions.Length; i++)
                    {
                        posDeltas[i] = RotateYHalfTurn(posDeltas[i]);
                        normalDeltas[i] = RotateYHalfTurn(normalDeltas[i]);
                    }
                }

                morphs.Add(new AibouMorphTarget
                {
                    Name = $"Morph_{mIdx++}",
                    PositionDeltas = posDeltas,
                    NormalDeltas = normalDeltas
                });
            }
        }

        bool hasExtraInfluences = allInfluences.Any(influences => influences.Count > 4);
        AibouSkinInfluence[] packedInfluences = [];
        AibouSkinInfluenceRange[] influenceRanges = [];
        if (hasExtraInfluences)
        {
            influenceRanges = new AibouSkinInfluenceRange[vertices.Length];
            var packed = new List<AibouSkinInfluence>();
            for (int i = 0; i < allInfluences.Length; i++)
            {
                List<AibouSkinInfluence> influences = allInfluences[i];
                influenceRanges[i] = new AibouSkinInfluenceRange
                {
                    Offset = (uint)packed.Count,
                    Count = (uint)Math.Max(0, influences.Count - 4)
                };
                for (int j = 4; j < influences.Count; j++)
                {
                    packed.Add(influences[j]);
                }
            }
            packedInfluences = packed.ToArray();
        }
        if (reducedVertices > 0)
        {
            skinningDiagnostics.Add(new SkinInfluenceReductionDiagnostic(
                meshName, reducedVertices, maxDiscardedWeight, totalDiscardedWeight));
        }
        AibouMesh meshResult = GeometryPreprocessor.BuildLodsAndMeshlets(meshName, vertices, indices, morphs.ToArray(), GenerateLods);
        return new AibouMesh
        {
            Name = meshResult.Name,
            Vertices = meshResult.Vertices,
            Indices = meshResult.Indices,
            Lods = meshResult.Lods,
            Bounds = meshResult.Bounds,
            MorphTargets = meshResult.MorphTargets,
            SmoothedNormals = meshResult.SmoothedNormals,
            SkinInfluences = packedInfluences,
            SkinInfluenceRanges = influenceRanges
        };
    }

    private static uint RemapJoint(uint localIndex, uint[] localToUnified) =>
        localIndex < (uint)localToUnified.Length ? localToUnified[localIndex]
            : throw new InvalidDataException($"Skin joint index {localIndex} exceeds the skin's joint count.");

    private static AibouSkeleton ParseSkeleton(JsonElement root, JsonElement skinsEl, ReadOnlySpan<byte> bin,
        Dictionary<int, string> humanoidMap, bool normalizeVrm0, int[] additionalJoints, out Dictionary<int, int> nodeToJointIndex,
        out Dictionary<(int Skin, int Node), int> skinJointBindings)
    {
        var jointNodeIndices = new List<int>();
        var inverseBindMatrices = new List<Matrix4x4>();
        var nodeBindings = new Dictionary<int, List<int>>();
        skinJointBindings = new Dictionary<(int Skin, int Node), int>();
        nodeToJointIndex = new Dictionary<int, int>();
        int skinIndex = 0;
        IEnumerable<JsonElement> skins = skinsEl.ValueKind == JsonValueKind.Array ? skinsEl.EnumerateArray() : [];
        foreach (var skinEl in skins)
        {
            var jointsEl = skinEl.GetProperty("joints");
            Matrix4x4[] skinBind = skinEl.TryGetProperty("inverseBindMatrices", out var ibmAcc)
                ? ReadMat4Array(root, ibmAcc.GetInt32(), bin)
                : Enumerable.Repeat(Matrix4x4.Identity, jointsEl.GetArrayLength()).ToArray();
            if (skinBind.Length != jointsEl.GetArrayLength())
            {
                throw new InvalidDataException("A skin's inverse bind matrix count must match its joint count.");
            }

            for (int i = 0; i < jointsEl.GetArrayLength(); i++)
            {
                int nodeIdx = jointsEl[i].GetInt32();
                Matrix4x4 bind = normalizeVrm0 ? RotateYHalfTurn(skinBind[i]) : skinBind[i];
                if (!nodeBindings.TryGetValue(nodeIdx, out var bindings))
                {
                    bindings = new List<int>();
                    nodeBindings.Add(nodeIdx, bindings);
                }
                int slot = -1;
                foreach (int candidate in bindings)
                {
                    if (!BindMatricesDiffer(inverseBindMatrices[candidate], bind))
                    {
                        slot = candidate;
                        break;
                    }
                }
                if (slot < 0)
                {
                    slot = jointNodeIndices.Count;
                    bindings.Add(slot);
                    jointNodeIndices.Add(nodeIdx);
                    inverseBindMatrices.Add(bind);
                    nodeToJointIndex.TryAdd(nodeIdx, slot);
                }
                skinJointBindings[(skinIndex, nodeIdx)] = slot;
            }
            skinIndex++;
        }

        var nodesEl = root.GetProperty("nodes");
        foreach (int index in additionalJoints)
        {
            if ((uint)index >= (uint)nodesEl.GetArrayLength())
            {
                throw new InvalidDataException($"Avatar joint references missing node {index}.");
            }
            if (nodeToJointIndex.TryAdd(index, jointNodeIndices.Count))
            {
                jointNodeIndices.Add(index);
                inverseBindMatrices.Add(Matrix4x4.Identity);
            }
        }
        var parentOfNode = new Dictionary<int, int>();
        int nodeIdxCounter = 0;
        foreach (var node in nodesEl.EnumerateArray())
        {
            if (node.TryGetProperty("children", out var childrenEl))
            {
                foreach (var ch in childrenEl.EnumerateArray())
                {
                    parentOfNode[ch.GetInt32()] = nodeIdxCounter;
                }
            }
            nodeIdxCounter++;
        }

        // A skin lists palette entries, not necessarily every transform between them.
        // Keep intervening nodes (e.g. unweighted palms) so their children inherit
        // both the bind pose and animation, without pulling in unrelated scene roots.
        var bridge = new List<int>();
        int bindingCount = jointNodeIndices.Count;
        for (int i = 0; i < bindingCount; i++)
        {
            bridge.Clear();
            int node = jointNodeIndices[i];
            while (parentOfNode.TryGetValue(node, out int parent) && !nodeToJointIndex.ContainsKey(parent))
            {
                if (bridge.Count >= nodesEl.GetArrayLength())
                {
                    throw new InvalidDataException("Skeleton contains a cycle in its joint hierarchy.");
                }

                bridge.Add(parent);
                node = parent;
            }
            if (!parentOfNode.ContainsKey(node))
            {
                continue;
            }

            foreach (int helper in bridge)
            {
                nodeToJointIndex.Add(helper, jointNodeIndices.Count);
                jointNodeIndices.Add(helper);
                inverseBindMatrices.Add(Matrix4x4.Identity);
            }
        }

        var joints = new SkeletonJoint[jointNodeIndices.Count];
        for (int i = 0; i < joints.Length; i++)
        {
            int nodeIdx = jointNodeIndices[i];
            var node = nodesEl[nodeIdx];
            string jName = node.TryGetProperty("name", out var jn) ? jn.GetString() ?? $"Joint_{i}" : $"Joint_{i}";

            Transform local = ReadLocalTransform(node, jName);
            if (normalizeVrm0)
            {
                local.Position = RotateYHalfTurn(local.Position);
                local.Rotation = RotateYHalfTurn(local.Rotation);
            }

            int parentJoint = parentOfNode.TryGetValue(nodeIdx, out int pNode) && nodeToJointIndex.TryGetValue(pNode, out int pj)
                ? pj
                : -1;

            humanoidMap.TryGetValue(nodeIdx, out string? humanoidName);
            joints[i] = new SkeletonJoint
            {
                Name = jName,
                ParentIndex = parentJoint,
                PrimaryJointIndex = nodeToJointIndex[nodeIdx] == i ? -1 : nodeToJointIndex[nodeIdx],
                InverseBindMatrix = inverseBindMatrices[i],
                RestLocalTransform = local,
                HumanoidBoneName = humanoidName
            };
        }

        var sorted = new SkeletonJoint[joints.Length];
        var oldToNew = new int[joints.Length];
        var states = new byte[joints.Length];
        int next = 0;
        for (int start = 0; start < joints.Length; start++)
        {
            var path = new Stack<int>();
            int current = start;
            while (current >= 0 && states[current] == 0)
            {
                states[current] = 1;
                path.Push(current);
                current = joints[current].ParentIndex;
            }
            if (current >= 0 && states[current] == 1)
            {
                throw new InvalidDataException("Skeleton contains a cycle in its joint hierarchy.");
            }

            while (path.Count > 0)
            {
                int oldIndex = path.Pop();
                SkeletonJoint joint = joints[oldIndex];
                sorted[next] = new SkeletonJoint
                {
                    Name = joint.Name,
                    ParentIndex = joint.ParentIndex < 0 ? -1 : oldToNew[joint.ParentIndex],
                    PrimaryJointIndex = joint.PrimaryJointIndex < 0 ? -1 : oldToNew[joint.PrimaryJointIndex],
                    InverseBindMatrix = joint.InverseBindMatrix,
                    RestLocalTransform = joint.RestLocalTransform,
                    HumanoidBoneName = joint.HumanoidBoneName
                };
                oldToNew[oldIndex] = next++;
                states[oldIndex] = 2;
            }
        }
        joints = sorted;
        foreach (int node in nodeToJointIndex.Keys.ToArray())
        {
            nodeToJointIndex[node] = oldToNew[nodeToJointIndex[node]];
        }

        foreach (var binding in skinJointBindings.Keys.ToArray())
        {
            skinJointBindings[binding] = oldToNew[skinJointBindings[binding]];
        }

        for (int i = 0; i < joints.Length; i++)
        {
            if (joints[i].ParentIndex >= i)
            {
                throw new InvalidDataException($"Joint {i} has invalid parent index {joints[i].ParentIndex}; parents must precede children.");
            }
        }

        int headBoneIndex = -1;
        for (int i = 0; i < joints.Length; i++)
        {
            if (string.Equals(joints[i].HumanoidBoneName, "head", StringComparison.OrdinalIgnoreCase))
            {
                headBoneIndex = i;
                break;
            }
            if (headBoneIndex < 0 && (string.Equals(joints[i].Name, "head", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(joints[i].Name, "j_bip_c_head", StringComparison.OrdinalIgnoreCase)))
            {
                headBoneIndex = i;
            }
        }
        return new AibouSkeleton { Name = "Skeleton", Joints = joints, HeadBoneIndex = headBoneIndex };
    }

    private static bool BindMatricesDiffer(Matrix4x4 left, Matrix4x4 right)
    {
        ReadOnlySpan<float> a = MemoryMarshal.CreateReadOnlySpan(ref left.M11, 16);
        ReadOnlySpan<float> b = MemoryMarshal.CreateReadOnlySpan(ref right.M11, 16);
        for (int i = 0; i < 16; i++)
        {
            if (MathF.Abs(a[i] - b[i]) > 1e-4f)
            {
                return true;
            }
        }

        return false;
    }

    private static AibouAnimationClip ParseAnimation(JsonElement root, JsonElement animEl, ReadOnlySpan<byte> bin,
        bool normalizeVrm0, Dictionary<int, int>? nodeToJoint,
        Dictionary<(int Skin, int Node), int>? skinJointBindings)
    {
        string name = animEl.TryGetProperty("name", out var n) ? n.GetString() ?? "Clip" : "Clip";
        var samplers = animEl.GetProperty("samplers");
        var channels = animEl.GetProperty("channels");

        var jointChannels = new List<JointAnimationChannel>();
        var morphChannels = new List<MorphAnimationChannel>();
        float maxDuration = 0f;

        foreach (var ch in channels.EnumerateArray())
        {
            var sampler = samplers[ch.GetProperty("sampler").GetInt32()];
            var target = ch.GetProperty("target");
            int nodeIdx = target.GetProperty("node").GetInt32();
            string path = target.GetProperty("path").GetString() ?? "";

            float[] times = ReadFloatArray(root, sampler.GetProperty("input").GetInt32(), bin);
            if (times.Length > 0 && times[^1] > maxDuration)
            {
                maxDuration = times[^1];
            }

            int outAcc = sampler.GetProperty("output").GetInt32();
            if (path == "weights")
            {
                float[] allWeights = ReadFloatArray(root, outAcc, bin);
                int morphCount = times.Length > 0 ? System.Math.Max(1, allWeights.Length / times.Length) : 1;
                for (int m = 0; m < morphCount; m++)
                {
                    var w = new float[times.Length];
                    for (int k = 0; k < times.Length; k++)
                    {
                        w[k] = allWeights[k * morphCount + m];
                    }

                    morphChannels.Add(new MorphAnimationChannel { MorphTargetIndex = m, Times = times, Weights = w });
                }
            }
            else if (nodeToJoint is not null && nodeToJoint.TryGetValue(nodeIdx, out int jointIdx))
            {
                int firstChannel = jointChannels.Count;
                if (path == "rotation")
                {
                    Vector4[] qv = ReadVec4Array(root, outAcc, bin);
                    var rots = new Quaternion[qv.Length];
                    for (int i = 0; i < qv.Length; i++)
                    {
                        Quaternion q = new(qv[i].X, qv[i].Y, qv[i].Z, qv[i].W);
                        rots[i] = normalizeVrm0 ? RotateYHalfTurn(q) : q;
                    }
                    jointChannels.Add(new JointAnimationChannel { JointIndex = jointIdx, Times = times, Rotations = rots });
                }
                else if (path == "translation")
                {
                    Vector3[] translations = ReadVec3Array(root, outAcc, bin);
                    if (normalizeVrm0)
                    {
                        for (int i = 0; i < translations.Length; i++)
                        {
                            translations[i] = RotateYHalfTurn(translations[i]);
                        }
                    }

                    jointChannels.Add(new JointAnimationChannel { JointIndex = jointIdx, Times = times, Translations = translations });
                }
                else if (path == "scale")
                {
                    jointChannels.Add(new JointAnimationChannel { JointIndex = jointIdx, Times = times, Scales = ReadVec3Array(root, outAcc, bin) });
                }
                if (jointChannels.Count > firstChannel && skinJointBindings is not null)
                {
                    JointAnimationChannel source = jointChannels[firstChannel];
                    var added = new HashSet<int> { jointIdx };
                    foreach (var binding in skinJointBindings)
                    {
                        if (binding.Key.Node != nodeIdx || !added.Add(binding.Value))
                        {
                            continue;
                        }

                        jointChannels.Add(new JointAnimationChannel
                        {
                            JointIndex = binding.Value,
                            Times = source.Times,
                            Rotations = source.Rotations,
                            Translations = source.Translations,
                            Scales = source.Scales
                        });
                    }
                }
            }
        }

        return new AibouAnimationClip
        {
            Name = name,
            DurationSeconds = maxDuration > 0f ? maxDuration : 1.0f,
            JointChannels = jointChannels.ToArray(),
            MorphChannels = morphChannels.ToArray()
        };
    }

    private static Vector3 RotateYHalfTurn(Vector3 value) => new(-value.X, value.Y, -value.Z);

    private static Quaternion RotateYHalfTurn(Quaternion value) =>
        new(-value.X, value.Y, -value.Z, value.W);

    private static Matrix4x4 RotateYHalfTurn(Matrix4x4 value)
    {
        var rotation = new Matrix4x4(-1f, 0f, 0f, 0f,
            0f, 1f, 0f, 0f, 0f, 0f, -1f, 0f,
            0f, 0f, 0f, 1f);
        return rotation * value * rotation;
    }

    private static ReadOnlySpan<byte> GetAccessorSlice(JsonElement root, int accessorIndex, ReadOnlySpan<byte> bin, out int count, out int componentType, out int byteStride)
    {
        var acc = root.GetProperty("accessors")[accessorIndex];
        count = acc.GetProperty("count").GetInt32();
        componentType = acc.GetProperty("componentType").GetInt32();
        if (!acc.TryGetProperty("bufferView", out var bvIdxProp))
        {
            byteStride = 0;
            return ReadOnlySpan<byte>.Empty;
        }

        int bvIdx = bvIdxProp.GetInt32();
        int accOffset = acc.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0;

        var bv = root.GetProperty("bufferViews")[bvIdx];
        int bvOffset = bv.TryGetProperty("byteOffset", out var bvo) ? bvo.GetInt32() : 0;
        int bvLength = bv.GetProperty("byteLength").GetInt32();
        byteStride = bv.TryGetProperty("byteStride", out var bs) ? bs.GetInt32() : 0;
        return bin.Slice(bvOffset + accOffset, bvLength - accOffset);
    }

    internal static float[] ReadFloatArray(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out _, out int stride);
        if (stride == 0 || stride == 4)
        {
            return MemoryMarshal.Cast<byte, float>(slice)[..count].ToArray();
        }

        var res = new float[count];
        for (int i = 0; i < count; i++)
        {
            res[i] = MemoryMarshal.Read<float>(slice.Slice(i * stride, 4));
        }

        return res;
    }

    private static Vector2[] ReadVec2Array(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out _, out int stride);
        if (stride == 0 || stride == 8)
        {
            return MemoryMarshal.Cast<byte, Vector2>(slice)[..count].ToArray();
        }

        var res = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            res[i] = MemoryMarshal.Read<Vector2>(slice.Slice(i * stride, 8));
        }

        return res;
    }

    internal static Vector3[] ReadVec3Array(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out _, out int stride);
        Vector3[] res;
        if (slice.IsEmpty)
        {
            res = new Vector3[count];
        }
        else if (stride == 0 || stride == 12)
        {
            res = MemoryMarshal.Cast<byte, Vector3>(slice)[..count].ToArray();
        }
        else
        {
            res = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                res[i] = MemoryMarshal.Read<Vector3>(slice.Slice(i * stride, 12));
            }
        }

        // Apply glTF sparse accessor overrides (common for VRM 1.0 facial morph targets)
        var acc = root.GetProperty("accessors")[accIdx];
        if (acc.TryGetProperty("sparse", out var sparse))
        {
            int sparseCount = sparse.GetProperty("count").GetInt32();
            var idxEl = sparse.GetProperty("indices");
            int idxBv = idxEl.GetProperty("bufferView").GetInt32();
            int idxCompType = idxEl.GetProperty("componentType").GetInt32();
            int idxOff = idxEl.TryGetProperty("byteOffset", out var io) ? io.GetInt32() : 0;
            var idxBvEl = root.GetProperty("bufferViews")[idxBv];
            int idxBvOff = idxBvEl.TryGetProperty("byteOffset", out var ibo) ? ibo.GetInt32() : 0;
            var idxBytes = bin.Slice(idxBvOff + idxOff);

            var valEl = sparse.GetProperty("values");
            int valBv = valEl.GetProperty("bufferView").GetInt32();
            int valOff = valEl.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0;
            var valBvEl = root.GetProperty("bufferViews")[valBv];
            int valBvOff = valBvEl.TryGetProperty("byteOffset", out var vbo) ? vbo.GetInt32() : 0;
            var vals = MemoryMarshal.Cast<byte, Vector3>(bin.Slice(valBvOff + valOff));

            for (int i = 0; i < sparseCount; i++)
            {
                int targetIndex = idxCompType switch
                {
                    5121 => idxBytes[i],
                    5123 => MemoryMarshal.Read<ushort>(idxBytes.Slice(i * 2, 2)),
                    _ => (int)MemoryMarshal.Read<uint>(idxBytes.Slice(i * 4, 4))
                };
                if ((uint)targetIndex < (uint)res.Length)
                {
                    res[targetIndex] = vals[i];
                }
            }
        }
        return res;
    }

    internal static Vector4[] ReadVec4Array(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out _, out int stride);
        if (stride == 0 || stride == 16)
        {
            return MemoryMarshal.Cast<byte, Vector4>(slice)[..count].ToArray();
        }

        var res = new Vector4[count];
        for (int i = 0; i < count; i++)
        {
            res[i] = MemoryMarshal.Read<Vector4>(slice.Slice(i * stride, 16));
        }

        return res;
    }

    private static Vector4[] ReadSkinWeights(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out int componentType, out int stride);
        if (componentType == 5126)
        {
            return ReadVec4Array(root, accIdx, bin);
        }
        JsonElement accessor = root.GetProperty("accessors")[accIdx];
        if (!accessor.TryGetProperty("normalized", out JsonElement normalized) || !normalized.GetBoolean())
        {
            throw new InvalidDataException("Integer glTF skin weights must be normalized.");
        }

        var result = new Vector4[count];
        if (componentType == 5121)
        {
            int step = stride > 0 ? stride : 4;
            const float scale = 1f / byte.MaxValue;
            for (int i = 0; i < count; i++)
            {
                int offset = i * step;
                result[i] = new Vector4(slice[offset] * scale, slice[offset + 1] * scale,
                    slice[offset + 2] * scale, slice[offset + 3] * scale);
            }
            return result;
        }
        if (componentType == 5123)
        {
            int step = stride > 0 ? stride : 8;
            const float scale = 1f / ushort.MaxValue;
            for (int i = 0; i < count; i++)
            {
                int offset = i * step;
                result[i] = new Vector4(
                    MemoryMarshal.Read<ushort>(slice.Slice(offset, 2)) * scale,
                    MemoryMarshal.Read<ushort>(slice.Slice(offset + 2, 2)) * scale,
                    MemoryMarshal.Read<ushort>(slice.Slice(offset + 4, 2)) * scale,
                    MemoryMarshal.Read<ushort>(slice.Slice(offset + 6, 2)) * scale);
            }
            return result;
        }
        throw new InvalidDataException($"Unsupported glTF skin weight component type {componentType}.");
    }

    private static Vector2[] ReadTexCoordArray(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out int compType, out int stride);
        if (compType == 5126) // FLOAT
        {
            if (stride == 0 || stride == 8)
            {
                return MemoryMarshal.Cast<byte, Vector2>(slice)[..count].ToArray();
            }

            var res = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                res[i] = MemoryMarshal.Read<Vector2>(slice.Slice(i * stride, 8));
            }

            return res;
        }

        var result = new Vector2[count];
        if (compType == 5121) // UNSIGNED_BYTE (normalized 0..255)
        {
            int step = stride > 0 ? stride : 2;
            const float inv = 1.0f / 255.0f;
            for (int i = 0; i < count; i++)
            {
                int o = i * step;
                result[i] = new Vector2(slice[o] * inv, slice[o + 1] * inv);
            }
            return result;
        }

        if (compType == 5123) // UNSIGNED_SHORT (normalized 0..65535)
        {
            int step = stride > 0 ? stride : 4;
            const float inv = 1.0f / 65535.0f;
            for (int i = 0; i < count; i++)
            {
                int o = i * step;
                ushort u = MemoryMarshal.Read<ushort>(slice.Slice(o, 2));
                ushort v = MemoryMarshal.Read<ushort>(slice.Slice(o + 2, 2));
                result[i] = new Vector2(u * inv, v * inv);
            }
            return result;
        }

        throw new InvalidDataException($"Unsupported glTF TEXCOORD componentType {compType}.");
    }

    private static Vector4[] ReadColorArray(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var acc = root.GetProperty("accessors")[accIdx];
        string accType = acc.GetProperty("type").GetString() ?? "VEC4";
        bool isVec3 = string.Equals(accType, "VEC3", StringComparison.Ordinal);
        int components = isVec3 ? 3 : 4;

        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out int compType, out int stride);
        var result = new Vector4[count];

        if (compType == 5126) // FLOAT
        {
            if (!isVec3 && (stride == 0 || stride == 16))
            {
                return MemoryMarshal.Cast<byte, Vector4>(slice)[..count].ToArray();
            }

            int elemBytes = components * 4;
            int step = stride > 0 ? stride : elemBytes;
            for (int i = 0; i < count; i++)
            {
                int o = i * step;
                float r = MemoryMarshal.Read<float>(slice.Slice(o, 4));
                float g = MemoryMarshal.Read<float>(slice.Slice(o + 4, 4));
                float b = MemoryMarshal.Read<float>(slice.Slice(o + 8, 4));
                float a = isVec3 ? 1.0f : MemoryMarshal.Read<float>(slice.Slice(o + 12, 4));
                result[i] = new Vector4(r, g, b, a);
            }
            return result;
        }

        if (compType == 5121) // UNSIGNED_BYTE (normalized 0..255)
        {
            int step = stride > 0 ? stride : components;
            const float inv = 1.0f / 255.0f;
            for (int i = 0; i < count; i++)
            {
                int o = i * step;
                float r = slice[o] * inv;
                float g = slice[o + 1] * inv;
                float b = slice[o + 2] * inv;
                float a = isVec3 ? 1.0f : slice[o + 3] * inv;
                result[i] = new Vector4(r, g, b, a);
            }
            return result;
        }

        if (compType == 5123) // UNSIGNED_SHORT (normalized 0..65535)
        {
            int step = stride > 0 ? stride : components * 2;
            const float inv = 1.0f / 65535.0f;
            for (int i = 0; i < count; i++)
            {
                int o = i * step;
                float r = MemoryMarshal.Read<ushort>(slice.Slice(o, 2)) * inv;
                float g = MemoryMarshal.Read<ushort>(slice.Slice(o + 2, 2)) * inv;
                float b = MemoryMarshal.Read<ushort>(slice.Slice(o + 4, 2)) * inv;
                float a = isVec3 ? 1.0f : MemoryMarshal.Read<ushort>(slice.Slice(o + 6, 2)) * inv;
                result[i] = new Vector4(r, g, b, a);
            }
            return result;
        }

        throw new InvalidDataException($"Unsupported glTF COLOR_0 componentType {compType}.");
    }

    private static Matrix4x4[] ReadMat4Array(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out _, out int stride);
        if (stride == 0 || stride == 64)
        {
            return MemoryMarshal.Cast<byte, Matrix4x4>(slice)[..count].ToArray();
        }

        var res = new Matrix4x4[count];
        for (int i = 0; i < count; i++)
        {
            res[i] = MemoryMarshal.Read<Matrix4x4>(slice.Slice(i * stride, 64));
        }

        return res;
    }

    private static uint[] ReadJointsUInt4(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out int compType, out int stride);
        var result = new uint[count * 4];
        if (compType == 5121) // UNSIGNED_BYTE
        {
            int step = stride > 0 ? stride : 4;
            for (int i = 0; i < count; i++)
            {
                int o = i * step;
                result[i * 4 + 0] = slice[o + 0];
                result[i * 4 + 1] = slice[o + 1];
                result[i * 4 + 2] = slice[o + 2];
                result[i * 4 + 3] = slice[o + 3];
            }
        }
        else // UNSIGNED_SHORT
        {
            int step = stride > 0 ? stride : 8;
            for (int i = 0; i < count; i++)
            {
                var s = MemoryMarshal.Cast<byte, ushort>(slice.Slice(i * step, 8));
                result[i * 4 + 0] = s[0];
                result[i * 4 + 1] = s[1];
                result[i * 4 + 2] = s[2];
                result[i * 4 + 3] = s[3];
            }
        }
        return result;
    }

    private static uint[] ReadIndexArray(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out int compType, out _);
        if (compType == 5125) // UNSIGNED_INT
        {
            return MemoryMarshal.Cast<byte, uint>(slice)[..count].ToArray();
        }

        if (compType == 5121) // UNSIGNED_BYTE
        {
            var r = new uint[count];
            for (int i = 0; i < count; i++)
            {
                r[i] = slice[i];
            }

            return r;
        }

        var shorts = MemoryMarshal.Cast<byte, ushort>(slice);
        var result = new uint[count];
        for (int i = 0; i < count; i++)
        {
            result[i] = shorts[i];
        }

        return result;
    }

    private static Vector3[] CreateDefaultNormals(int count)
    {
        var n = new Vector3[count];
        Array.Fill(n, Vector3.UnitY);
        return n;
    }

    private static uint[] CreateSequentialIndices(int count)
    {
        var idx = new uint[count];
        for (int i = 0; i < count; i++)
        {
            idx[i] = (uint)i;
        }

        return idx;
    }
}
