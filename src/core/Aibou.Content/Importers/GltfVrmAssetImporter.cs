using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using StbImageSharp;

namespace Aibou.Content.Importers;

/// <summary>
/// Imports binary glTF 2.0 (<c>.glb</c>) and VRM 1.0 (<c>.vrm</c>) assets into runtime <see cref="AibouModelPackage"/> data, including PBR and MToon materials, embedded textures, skeletons, sparse morph targets, and animation clips.
/// </summary>
public sealed class GltfVrmAssetImporter : IAssetImporter
{
    private const uint GlbMagic = 0x46546C67; // "glTF"
    private const uint ChunkJson = 0x4E4F534A; // "JSON"
    private const uint ChunkBin = 0x004E4942;  // "BIN\0"

    /// <summary>Gets the name.</summary>
    public string Name => "GltfVrmBinaryImporter";

    /// <summary>Performs the can import operation.</summary>
    public bool CanImport(string uri) =>
        uri.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) ||
        uri.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase) ||
        uri.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase);

    /// <summary>Performs the import model async operation.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "StbImageSharp throws System.Exception on malformed embedded glTF images; skip gracefully.")]
    public async Task<AibouModelPackage> ImportModelAsync(string uri, Stream stream, CancellationToken cancellationToken = default)
    {
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        byte[] bytes = ms.ToArray();

        if (bytes.Length < 20)
            throw new InvalidDataException($"Asset '{uri}' is too small to be a valid GLB/VRM file.");

        uint magic = BitConverter.ToUInt32(bytes, 0);
        if (magic != GlbMagic)
            throw new InvalidDataException($"Asset '{uri}' does not start with GLB magic header.");

        int pos = 12;
        ReadOnlyMemory<byte> jsonBytes = default;
        ReadOnlyMemory<byte> binBytes = default;

        while (pos + 8 <= bytes.Length)
        {
            uint chunkLen = BitConverter.ToUInt32(bytes, pos);
            uint chunkType = BitConverter.ToUInt32(bytes, pos + 4);
            pos += 8;
            if (pos + chunkLen > bytes.Length) break;

            if (chunkType == ChunkJson) jsonBytes = bytes.AsMemory(pos, (int)chunkLen);
            else if (chunkType == ChunkBin) binBytes = bytes.AsMemory(pos, (int)chunkLen);
            pos += (int)chunkLen;
        }

        using JsonDocument doc = JsonDocument.Parse(jsonBytes);
        JsonElement root = doc.RootElement;
        var pkg = new AibouModelPackage { Name = Path.GetFileNameWithoutExtension(uri) };
        bool normalizeVrm0 = root.TryGetProperty("extensions", out var facingExtensions) &&
            facingExtensions.TryGetProperty("VRM", out _) &&
            !facingExtensions.TryGetProperty("VRMC_vrm", out _);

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

        // 1. Parse Materials (PBR + VRMC_materials_mtoon + baseColorTexture)
        if (root.TryGetProperty("materials", out var matsEl))
        {
            foreach (var mat in matsEl.EnumerateArray())
            {
                pkg.Materials.Add(ParseMaterial(mat, textureIndexToPkgIndex, out var materialTextures));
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
                        pkg.Meshes.Add(ParsePrimitive($"{meshName}_p{primIdx}", root, prim, binBytes.Span, normalizeVrm0));
                        pkg.MeshMaterialIndices.Add(matIdx);
                        primIdx++;
                    }
                }
                meshIdx++;
            }
        }

        // 3. Parse VRM 1.0 metadata (VRMC_vrm humanoid bones & expressions)
        var humanoidMap = new Dictionary<int, string>();
        if (root.TryGetProperty("extensions", out var extEl) &&
            extEl.TryGetProperty("VRMC_vrm", out var vrmEl))
        {
            if (vrmEl.TryGetProperty("humanoid", out var humEl) &&
                humEl.TryGetProperty("humanBones", out var bonesEl))
            {
                foreach (var prop in bonesEl.EnumerateObject())
                {
                    if (prop.Value.TryGetProperty("node", out var nodeIdxEl))
                    {
                        humanoidMap[nodeIdxEl.GetInt32()] = prop.Name;
                    }
                }
            }

            if (vrmEl.TryGetProperty("expressions", out var exprEl) &&
                exprEl.TryGetProperty("preset", out var presetEl))
            {
                foreach (var prop in presetEl.EnumerateObject())
                {
                    if (prop.Value.TryGetProperty("morphTargetBinds", out var bindsEl) && bindsEl.GetArrayLength() > 0)
                    {
                        var firstBind = bindsEl[0];
                        if (firstBind.TryGetProperty("index", out var morphIdxEl))
                        {
                            pkg.ExpressionMorphMap[prop.Name] = morphIdxEl.GetInt32();
                        }
                    }
                }
            }
        }
        if (normalizeVrm0 && root.TryGetProperty("extensions", out var vrmExtensions) &&
            vrmExtensions.TryGetProperty("VRM", out var vrm0El) &&
            vrm0El.TryGetProperty("humanoid", out var vrm0Humanoid) &&
            vrm0Humanoid.TryGetProperty("humanBones", out var vrm0Bones))
        {
            foreach (var bone in vrm0Bones.EnumerateArray())
                if (bone.TryGetProperty("node", out var node) && bone.TryGetProperty("bone", out var name))
                    humanoidMap[node.GetInt32()] = name.GetString() ?? string.Empty;
        }

        // 4. Parse Skeleton / Skins
        Dictionary<int, int>? nodeToJoint = null;
        Dictionary<(int Skin, int Node), int>? skinJointBindings = null;
        if (root.TryGetProperty("skins", out var skinsEl) && skinsEl.GetArrayLength() > 0)
        {
            pkg.Skeleton = ParseSkeleton(root, skinsEl, binBytes.Span, humanoidMap, normalizeVrm0,
                out nodeToJoint, out skinJointBindings);
            if (root.TryGetProperty("nodes", out var nodes))
            {
                var remappedMeshes = new HashSet<int>();
                var meshSkins = new Dictionary<int, int>();
                int headNode = -1;
                foreach (var joint in nodeToJoint)
                    if (joint.Value == pkg.Skeleton.HeadBoneIndex)
                    {
                        headNode = joint.Key;
                        break;
                    }
                foreach (var node in nodes.EnumerateArray())
                {
                    if (!node.TryGetProperty("mesh", out var meshProp) ||
                        !node.TryGetProperty("skin", out var skinProp))
                        continue;
                    int meshIndex = meshProp.GetInt32();
                    int skinIndex = skinProp.GetInt32();
                    if (!root.TryGetProperty("meshes", out var meshDefs) ||
                        (uint)meshIndex >= (uint)meshDefs.GetArrayLength() ||
                        (uint)skinIndex >= (uint)skinsEl.GetArrayLength())
                        continue;
                    if (meshSkins.TryGetValue(meshIndex, out int previousSkin) && previousSkin != skinIndex)
                        throw new InvalidDataException($"Mesh {meshIndex} is referenced by multiple skins with different joint orders.");
                    meshSkins[meshIndex] = skinIndex;
                    int primitiveStart = 0;
                    for (int i = 0; i < meshIndex; i++)
                        primitiveStart += meshDefs[i].GetProperty("primitives").GetArrayLength();
                    int primitiveCount = meshDefs[meshIndex].GetProperty("primitives").GetArrayLength();
                    for (int i = primitiveStart; i < primitiveStart + primitiveCount; i++)
                    {
                        var mesh = pkg.Meshes[i];
                        mesh.HeadBoneIndex = headNode >= 0 &&
                            skinJointBindings.TryGetValue((skinIndex, headNode), out int headBinding)
                            ? headBinding : pkg.Skeleton.HeadBoneIndex;
                        if (!remappedMeshes.Add(i)) continue;
                        var skinJoints = skinsEl[skinIndex].GetProperty("joints");
                        var localToUnified = new uint[skinJoints.GetArrayLength()];
                        for (int j = 0; j < localToUnified.Length; j++)
                            localToUnified[j] = (uint)skinJointBindings[(skinIndex, skinJoints[j].GetInt32())];
                        for (int v = 0; v < mesh.Vertices.Length; v++)
                        {
                            ref var vertex = ref mesh.Vertices[v];
                            vertex.BoneIndex0 = RemapJoint(vertex.BoneIndex0, localToUnified);
                            vertex.BoneIndex1 = RemapJoint(vertex.BoneIndex1, localToUnified);
                            vertex.BoneIndex2 = RemapJoint(vertex.BoneIndex2, localToUnified);
                            vertex.BoneIndex3 = RemapJoint(vertex.BoneIndex3, localToUnified);
                        }
                    }
                }
            }
        }

        // 5. Parse Animations (skeletal TRS + morph weights)
        if (root.TryGetProperty("animations", out var animsEl))
        {
            foreach (var animEl in animsEl.EnumerateArray())
            {
                pkg.Animations.Add(ParseAnimation(root, animEl, binBytes.Span, normalizeVrm0, nodeToJoint, skinJointBindings));
            }
        }

        return pkg;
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
            if (pbr.TryGetProperty("metallicFactor", out var mf)) metallic = mf.GetSingle();
            if (pbr.TryGetProperty("roughnessFactor", out var rf)) roughness = rf.GetSingle();
            if (pbr.TryGetProperty("baseColorTexture", out var bct) &&
                bct.TryGetProperty("index", out var bctIdx) &&
                textureIndexToPkgIndex.TryGetValue(bctIdx.GetInt32(), out int resolvedTex))
            {
                materialTextures[MaterialParameterNames.BaseColor] = resolvedTex;
            }
            if (pbr.TryGetProperty("metallicRoughnessTexture", out var mrt) &&
                mrt.TryGetProperty("index", out var mrtIdx) &&
                textureIndexToPkgIndex.TryGetValue(mrtIdx.GetInt32(), out int metalRoughTex))
                materialTextures[MaterialParameterNames.MetalRough] = metalRoughTex;
        }
        if (mat.TryGetProperty("normalTexture", out var nt) &&
            nt.TryGetProperty("index", out var ntIdx) &&
            textureIndexToPkgIndex.TryGetValue(ntIdx.GetInt32(), out int normalTex))
            materialTextures[MaterialParameterNames.Normal] = normalTex;
        if (mat.TryGetProperty("emissiveTexture", out var et) &&
            et.TryGetProperty("index", out var etIdx) &&
            textureIndexToPkgIndex.TryGetValue(etIdx.GetInt32(), out int emissiveTex))
            materialTextures[MaterialParameterNames.Emissive] = emissiveTex;

        float normalScale = mat.TryGetProperty("normalTexture", out var normalInfo) &&
            normalInfo.TryGetProperty("scale", out var scale) ? scale.GetSingle() : 1f;
        float occlusionStrength = mat.TryGetProperty("occlusionTexture", out var occlusionInfo) &&
            occlusionInfo.TryGetProperty("strength", out var strength) ? strength.GetSingle() : 1f;
        Vector4 emissiveColor = Vector4.Zero;
        if (mat.TryGetProperty("emissiveFactor", out var emissiveFactor) && emissiveFactor.GetArrayLength() == 3)
            emissiveColor = new Vector4(emissiveFactor[0].GetSingle(), emissiveFactor[1].GetSingle(), emissiveFactor[2].GetSingle(), 0f);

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
            emissiveStrength = emission.GetSingle();

        if (mat.TryGetProperty("extensions", out ext) &&
            ext.TryGetProperty("VRMC_materials_mtoon", out var mtoon))
        {
            shadingModel = MaterialShadingModel.MToon;
            if (mtoon.TryGetProperty("shadeColorFactor", out var scf) && scf.GetArrayLength() >= 3)
                shadeColor = new Vector4(scf[0].GetSingle(), scf[1].GetSingle(), scf[2].GetSingle(), 1f);
            if (mtoon.TryGetProperty("shadingShiftFactor", out var ssf)) shadingShift = ssf.GetSingle();
            if (mtoon.TryGetProperty("shadingToonyFactor", out var stf)) shadingToony = stf.GetSingle();
            if (mtoon.TryGetProperty("parametricRimColorFactor", out var rcf) && rcf.GetArrayLength() >= 3)
                rimColor = new Vector3(rcf[0].GetSingle(), rcf[1].GetSingle(), rcf[2].GetSingle());
            if (mtoon.TryGetProperty("parametricRimFresnelPowerFactor", out var rpf)) rimPower = rpf.GetSingle();
            string? outlineMode = mtoon.TryGetProperty("outlineWidthMode", out var owm) ? owm.GetString() : null;
            if (!string.Equals(outlineMode, "none", StringComparison.OrdinalIgnoreCase) &&
                mtoon.TryGetProperty("outlineWidthFactor", out var owf))
            {
                float rawWidth = owf.GetSingle();
                outlineWidth = string.Equals(outlineMode, "screenCoordinates", StringComparison.OrdinalIgnoreCase)
                    ? rawWidth * 0.005f
                    : rawWidth;
            }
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

    private static AibouMesh ParsePrimitive(string meshName, JsonElement root, JsonElement prim, ReadOnlySpan<byte> bin, bool normalizeVrm0)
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

        uint[]? joints = attrs.TryGetProperty("JOINTS_0", out var jAcc)
            ? ReadJointsUInt4(root, jAcc.GetInt32(), bin)
            : null;
        Vector4[]? weights = attrs.TryGetProperty("WEIGHTS_0", out var wAcc)
            ? ReadVec4Array(root, wAcc.GetInt32(), bin)
            : null;

        var vertices = new AibouVertex[positions.Length];
        for (int i = 0; i < positions.Length; i++)
        {
            vertices[i] = new AibouVertex
            {
                Position = normalizeVrm0 ? RotateYHalfTurn(positions[i]) : positions[i],
                Normal = normalizeVrm0 ? RotateYHalfTurn(normals[i]) : normals[i],
                TexCoord = uvs[i],
                Tangent = tangents is not null
                    ? (normalizeVrm0 ? new Vector4(RotateYHalfTurn(new Vector3(tangents[i].X, tangents[i].Y,
                        tangents[i].Z)), tangents[i].W) : tangents[i])
                    : new Vector4(normalizeVrm0 ? -1f : 1f, 0f, 0f, 1f),
                BoneIndex0 = joints != null ? joints[i * 4 + 0] : 0,
                BoneIndex1 = joints != null ? joints[i * 4 + 1] : 0,
                BoneIndex2 = joints != null ? joints[i * 4 + 2] : 0,
                BoneIndex3 = joints != null ? joints[i * 4 + 3] : 0,
                BoneWeights = weights != null ? weights[i] : new Vector4(1, 0, 0, 0),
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
                    for (int i = 0; i < positions.Length; i++)
                    {
                        posDeltas[i] = RotateYHalfTurn(posDeltas[i]);
                        normalDeltas[i] = RotateYHalfTurn(normalDeltas[i]);
                    }
                morphs.Add(new AibouMorphTarget
                {
                    Name = $"Morph_{mIdx++}",
                    PositionDeltas = posDeltas,
                    NormalDeltas = normalDeltas
                });
            }
        }

        return GeometryPreprocessor.BuildLodsAndMeshlets(meshName, vertices, indices, morphs.ToArray());
    }

    private static uint RemapJoint(uint localIndex, uint[] localToUnified) =>
        localIndex < (uint)localToUnified.Length ? localToUnified[localIndex]
            : throw new InvalidDataException($"Skin joint index {localIndex} exceeds the skin's joint count.");

    private static AibouSkeleton ParseSkeleton(JsonElement root, JsonElement skinsEl, ReadOnlySpan<byte> bin,
        Dictionary<int, string> humanoidMap, bool normalizeVrm0, out Dictionary<int, int> nodeToJointIndex,
        out Dictionary<(int Skin, int Node), int> skinJointBindings)
    {
        var jointNodeIndices = new List<int>();
        var inverseBindMatrices = new List<Matrix4x4>();
        var nodeBindings = new Dictionary<int, List<int>>();
        skinJointBindings = new Dictionary<(int Skin, int Node), int>();
        nodeToJointIndex = new Dictionary<int, int>();
        int skinIndex = 0;
        foreach (var skinEl in skinsEl.EnumerateArray())
        {
            var jointsEl = skinEl.GetProperty("joints");
            Matrix4x4[] skinBind = skinEl.TryGetProperty("inverseBindMatrices", out var ibmAcc)
                ? ReadMat4Array(root, ibmAcc.GetInt32(), bin)
                : Enumerable.Repeat(Matrix4x4.Identity, jointsEl.GetArrayLength()).ToArray();
            if (skinBind.Length != jointsEl.GetArrayLength())
                throw new InvalidDataException("A skin's inverse bind matrix count must match its joint count.");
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

        var joints = new SkeletonJoint[jointNodeIndices.Count];
        for (int i = 0; i < joints.Length; i++)
        {
            int nodeIdx = jointNodeIndices[i];
            var node = nodesEl[nodeIdx];
            string jName = node.TryGetProperty("name", out var jn) ? jn.GetString() ?? $"Joint_{i}" : $"Joint_{i}";

            Vector3 t = Vector3.Zero;
            Quaternion r = Quaternion.Identity;
            Vector3 s = Vector3.One;
            if (node.TryGetProperty("translation", out var te) && te.GetArrayLength() == 3)
                t = new Vector3(te[0].GetSingle(), te[1].GetSingle(), te[2].GetSingle());
            if (node.TryGetProperty("rotation", out var re) && re.GetArrayLength() == 4)
                r = new Quaternion(re[0].GetSingle(), re[1].GetSingle(), re[2].GetSingle(), re[3].GetSingle());
            if (node.TryGetProperty("scale", out var se) && se.GetArrayLength() == 3)
                s = new Vector3(se[0].GetSingle(), se[1].GetSingle(), se[2].GetSingle());
            if (node.TryGetProperty("matrix", out var matrixEl) && matrixEl.GetArrayLength() == 16)
            {
                Matrix4x4 matrix = new(
                    matrixEl[0].GetSingle(), matrixEl[1].GetSingle(), matrixEl[2].GetSingle(), matrixEl[3].GetSingle(),
                    matrixEl[4].GetSingle(), matrixEl[5].GetSingle(), matrixEl[6].GetSingle(), matrixEl[7].GetSingle(),
                    matrixEl[8].GetSingle(), matrixEl[9].GetSingle(), matrixEl[10].GetSingle(), matrixEl[11].GetSingle(),
                    matrixEl[12].GetSingle(), matrixEl[13].GetSingle(), matrixEl[14].GetSingle(), matrixEl[15].GetSingle());
                if (!Matrix4x4.Decompose(matrix, out s, out r, out t))
                    throw new InvalidDataException($"Joint '{jName}' has a non-decomposable transform.");
            }
            if (normalizeVrm0)
            {
                t = RotateYHalfTurn(t);
                r = RotateYHalfTurn(r);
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
                RestLocalTransform = new Transform(t, r, s),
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
                throw new InvalidDataException("Skeleton contains a cycle in its joint hierarchy.");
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
            nodeToJointIndex[node] = oldToNew[nodeToJointIndex[node]];
        foreach (var binding in skinJointBindings.Keys.ToArray())
            skinJointBindings[binding] = oldToNew[skinJointBindings[binding]];
        for (int i = 0; i < joints.Length; i++)
            if (joints[i].ParentIndex >= i)
                throw new InvalidDataException($"Joint {i} has invalid parent index {joints[i].ParentIndex}; parents must precede children.");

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
                headBoneIndex = i;
        }
        return new AibouSkeleton { Name = "Skeleton", Joints = joints, HeadBoneIndex = headBoneIndex };
    }

    private static bool BindMatricesDiffer(Matrix4x4 left, Matrix4x4 right)
    {
        ReadOnlySpan<float> a = MemoryMarshal.CreateReadOnlySpan(ref left.M11, 16);
        ReadOnlySpan<float> b = MemoryMarshal.CreateReadOnlySpan(ref right.M11, 16);
        for (int i = 0; i < 16; i++)
            if (MathF.Abs(a[i] - b[i]) > 1e-4f) return true;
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
            if (times.Length > 0 && times[^1] > maxDuration) maxDuration = times[^1];

            int outAcc = sampler.GetProperty("output").GetInt32();
            if (path == "weights")
            {
                float[] allWeights = ReadFloatArray(root, outAcc, bin);
                int morphCount = times.Length > 0 ? System.Math.Max(1, allWeights.Length / times.Length) : 1;
                for (int m = 0; m < morphCount; m++)
                {
                    var w = new float[times.Length];
                    for (int k = 0; k < times.Length; k++)
                        w[k] = allWeights[k * morphCount + m];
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
                        for (int i = 0; i < translations.Length; i++)
                            translations[i] = RotateYHalfTurn(translations[i]);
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
                        if (binding.Key.Node != nodeIdx || !added.Add(binding.Value)) continue;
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

    private static float[] ReadFloatArray(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out _, out int stride);
        if (stride == 0 || stride == 4) return MemoryMarshal.Cast<byte, float>(slice)[..count].ToArray();
        var res = new float[count];
        for (int i = 0; i < count; i++) res[i] = MemoryMarshal.Read<float>(slice.Slice(i * stride, 4));
        return res;
    }

    private static Vector2[] ReadVec2Array(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out _, out int stride);
        if (stride == 0 || stride == 8) return MemoryMarshal.Cast<byte, Vector2>(slice)[..count].ToArray();
        var res = new Vector2[count];
        for (int i = 0; i < count; i++) res[i] = MemoryMarshal.Read<Vector2>(slice.Slice(i * stride, 8));
        return res;
    }

    private static Vector3[] ReadVec3Array(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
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
            for (int i = 0; i < count; i++) res[i] = MemoryMarshal.Read<Vector3>(slice.Slice(i * stride, 12));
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
                    res[targetIndex] = vals[i];
            }
        }
        return res;
    }

    private static Vector4[] ReadVec4Array(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out _, out int stride);
        if (stride == 0 || stride == 16) return MemoryMarshal.Cast<byte, Vector4>(slice)[..count].ToArray();
        var res = new Vector4[count];
        for (int i = 0; i < count; i++) res[i] = MemoryMarshal.Read<Vector4>(slice.Slice(i * stride, 16));
        return res;
    }

    private static Vector2[] ReadTexCoordArray(JsonElement root, int accIdx, ReadOnlySpan<byte> bin)
    {
        var slice = GetAccessorSlice(root, accIdx, bin, out int count, out int compType, out int stride);
        if (compType == 5126) // FLOAT
        {
            if (stride == 0 || stride == 8) return MemoryMarshal.Cast<byte, Vector2>(slice)[..count].ToArray();
            var res = new Vector2[count];
            for (int i = 0; i < count; i++) res[i] = MemoryMarshal.Read<Vector2>(slice.Slice(i * stride, 8));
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
        if (stride == 0 || stride == 64) return MemoryMarshal.Cast<byte, Matrix4x4>(slice)[..count].ToArray();
        var res = new Matrix4x4[count];
        for (int i = 0; i < count; i++) res[i] = MemoryMarshal.Read<Matrix4x4>(slice.Slice(i * stride, 64));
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
            return MemoryMarshal.Cast<byte, uint>(slice)[..count].ToArray();
        if (compType == 5121) // UNSIGNED_BYTE
        {
            var r = new uint[count];
            for (int i = 0; i < count; i++) r[i] = slice[i];
            return r;
        }

        var shorts = MemoryMarshal.Cast<byte, ushort>(slice);
        var result = new uint[count];
        for (int i = 0; i < count; i++) result[i] = shorts[i];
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
        for (int i = 0; i < count; i++) idx[i] = (uint)i;
        return idx;
    }
}
