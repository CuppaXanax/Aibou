using System.Numerics;
using System.Text;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using StbImageSharp;

namespace Aibou.Content.Importers;

/// <summary>
/// Imports binary PMX 2.0 and 2.1 (<c>.pmx</c>) models into runtime <see cref="AibouModelPackage"/> data,
/// including coordinate-system conversion, multi-material mesh splitting, MToon parameters, external textures,
/// hierarchy-sorted skeletons, and vertex, bone, material and group expressions.
/// </summary>
public sealed class PmxAssetImporter : IAssetImporter
{
    private const uint PmxMagic = 0x20584D50; // "PMX " in little-endian
    private const float PmxToMetersScale = 0.08f;
    private const float EdgeSizeToMetersScale = 0.002f;

    /// <summary>
    /// Gets the display name of this importer.
    /// </summary>
    public string Name => "PmxBinaryImporter";

    /// <summary>
    /// Determines whether this importer supports the specified asset URI.
    /// </summary>
    /// <param name="uri">The asset URI or file path to inspect.</param>
    /// <returns><see langword="true"/> when <paramref name="uri"/> ends with <c>.pmx</c>; otherwise <see langword="false"/>.</returns>
    public bool CanImport(string uri) =>
        !string.IsNullOrEmpty(uri) && uri.EndsWith(".pmx", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads external texture paths declared in a binary PMX source for cooker dependency tracking.</summary>
    public static string[] GetExternalTexturePaths(ReadOnlySpan<byte> sourceBytes)
    {
        using var stream = new MemoryStream(sourceBytes.ToArray(), writable: false);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != PmxMagic)
        {
            throw new InvalidDataException("PMX source does not start with the expected magic header.");
        }

        float version = reader.ReadSingle();
        if (MathF.Abs(version - 2.0f) > 0.01f && MathF.Abs(version - 2.1f) > 0.01f)
        {
            throw new InvalidDataException($"Unsupported PMX version {version:F1}; only 2.0 and 2.1 are supported.");
        }

        byte globalsCount = reader.ReadByte();
        if (globalsCount < 8)
        {
            throw new InvalidDataException($"PMX source declares {globalsCount} global bytes; at least 8 are required.");
        }

        byte[] globalBytes = reader.ReadBytes(globalsCount);
        if (globalBytes.Length != globalsCount)
        {
            throw new EndOfStreamException("Unexpected end of stream while reading PMX globals.");
        }

        var globals = new PmxGlobals(
            Encoding: globalBytes[0],
            AdditionalVec4Count: globalBytes[1],
            VertexIndexSize: globalBytes[2],
            TextureIndexSize: globalBytes[3],
            MaterialIndexSize: globalBytes[4],
            BoneIndexSize: globalBytes[5],
            MorphIndexSize: globalBytes[6],
            RigidBodyIndexSize: globalBytes[7]);
        ValidateGlobals(globals, "PMX source");
        _ = ReadPmxString(reader, globals.Encoding);
        _ = ReadPmxString(reader, globals.Encoding);
        _ = ReadPmxString(reader, globals.Encoding);
        _ = ReadPmxString(reader, globals.Encoding);
        _ = ReadVertices(reader, globals);
        _ = ReadSurfaceIndices(reader, globals);
        return ReadTextureTable(reader, globals);
    }

    /// <summary>
    /// Parses a binary PMX 2.0 or 2.1 stream into a runtime <see cref="AibouModelPackage"/>.
    /// </summary>
    /// <param name="uri">The source URI or file path used for naming and resolving sibling texture files.</param>
    /// <param name="stream">The readable binary PMX stream.</param>
    /// <param name="cancellationToken">A token that cancels the asynchronous read operation.</param>
    /// <returns>The imported <see cref="AibouModelPackage"/>.</returns>
    public async Task<AibouModelPackage> ImportModelAsync(string uri, Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        ms.Position = 0;

        if (ms.Length < 17)
        {
            throw new InvalidDataException($"Asset '{uri}' is too small to be a valid PMX file.");
        }

        using var reader = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);

        // 1. Header & Globals
        uint magic = reader.ReadUInt32();
        if (magic != PmxMagic)
        {
            throw new InvalidDataException($"Asset '{uri}' does not start with PMX magic header.");
        }

        float version = reader.ReadSingle();
        if (MathF.Abs(version - 2.0f) > 0.01f && MathF.Abs(version - 2.1f) > 0.01f)
        {
            throw new InvalidDataException($"Unsupported PMX version {version:F1} in asset '{uri}'. Only PMX 2.0 and 2.1 are supported.");
        }

        byte globalsCount = reader.ReadByte();
        if (globalsCount < 8)
        {
            throw new InvalidDataException($"PMX asset '{uri}' declares {globalsCount} global bytes; at least 8 are required.");
        }

        byte[] globalBytes = reader.ReadBytes(globalsCount);
        if (globalBytes.Length < globalsCount)
        {
            throw new EndOfStreamException($"Unexpected end of stream while reading PMX globals in '{uri}'.");
        }

        var globals = new PmxGlobals(
            Encoding: globalBytes[0],
            AdditionalVec4Count: globalBytes[1],
            VertexIndexSize: globalBytes[2],
            TextureIndexSize: globalBytes[3],
            MaterialIndexSize: globalBytes[4],
            BoneIndexSize: globalBytes[5],
            MorphIndexSize: globalBytes[6],
            RigidBodyIndexSize: globalBytes[7]);

        ValidateGlobals(globals, uri);

        string modelNameLocal = ReadPmxString(reader, globals.Encoding);
        string modelNameEnglish = ReadPmxString(reader, globals.Encoding);
        string comment = ReadPmxString(reader, globals.Encoding);
        string commentEnglish = ReadPmxString(reader, globals.Encoding);

        string packageName = !string.IsNullOrWhiteSpace(modelNameEnglish)
            ? modelNameEnglish
            : !string.IsNullOrWhiteSpace(modelNameLocal)
                ? modelNameLocal
                : Path.GetFileNameWithoutExtension(uri ?? string.Empty);

        var pkg = new AibouModelPackage { Name = packageName };

        // 2. Vertices
        AibouVertex[] globalVertices = ReadVertices(reader, globals);

        // 3. Surfaces (Triangle Indices)
        uint[] globalIndices = ReadSurfaceIndices(reader, globals);

        // 4. Textures
        string[] texturePaths = ReadTextureTable(reader, globals);
        Dictionary<int, int> pmxTexToPkgTex = LoadExternalTextures(uri, texturePaths, pkg);

        // 5. Materials
        PmxMaterialData[] pmxMaterials = ReadMaterials(reader, globals);

        // 6. Bones (Skeleton)
        int[] oldToNewBone = [];
        PmxBoneData[] pmxBones = [];
        if (ms.Position + 4 <= ms.Length)
        {
            pmxBones = ReadBones(reader, globals);
            if (pmxBones.Length > 0)
            {
                pkg.Skeleton = BuildSkeleton(pmxBones, out oldToNewBone);
                RemapVertexBones(globalVertices, oldToNewBone);
            }
        }

        // 7. Morphs
        List<PmxMorph> morphs = [];
        if (ms.Position + 4 <= ms.Length)
        {
            morphs = ReadMorphs(reader, globals, oldToNewBone);
        }

        // 8. Build Materials & Per-Material Meshes (with compacted vertices, tangents, morphs, LODs, and meshlets)
        BuildMaterialsAndMeshes(pkg, globalVertices, globalIndices, pmxMaterials, pmxTexToPkgTex, morphs);
        var constraints = new List<AvatarConstraint>();
        for (int i = 0; i < pmxBones.Length; i++)
        {
            var bone = pmxBones[i];
            if ((uint)bone.RotationSource < (uint)oldToNewBone.Length)
            {
                constraints.Add(new(oldToNewBone[i], oldToNewBone[bone.RotationSource],
                    AvatarConstraintKind.Rotation, Vector3.Zero, bone.Influence));
            }
        }
        pkg.Avatar = new AvatarDefinition
        {
            Metadata = new AvatarMetadata
            {
                Format = "PMX",
                Name = packageName,
                Version = version.ToString("F1", System.Globalization.CultureInfo.InvariantCulture),
                References = new[] { comment, commentEnglish }.Where(s => s.Length > 0).ToArray()
            },
            Expressions = ResolveExpressions(morphs, pkg.Materials),
            Constraints = constraints.ToArray()
        };

        return pkg;
    }

    private static void ValidateGlobals(PmxGlobals globals, string? uri)
    {
        if (globals.Encoding is not (0 or 1))
        {
            throw new InvalidDataException($"Invalid PMX text encoding {globals.Encoding} in '{uri}'.");
        }

        if (globals.AdditionalVec4Count > 4)
        {
            throw new InvalidDataException($"Invalid PMX additional Vec4 count {globals.AdditionalVec4Count} in '{uri}'.");
        }

        ValidateIndexSize(globals.VertexIndexSize, "vertex", uri);
        ValidateIndexSize(globals.TextureIndexSize, "texture", uri);
        ValidateIndexSize(globals.MaterialIndexSize, "material", uri);
        ValidateIndexSize(globals.BoneIndexSize, "bone", uri);
        ValidateIndexSize(globals.MorphIndexSize, "morph", uri);
        ValidateIndexSize(globals.RigidBodyIndexSize, "rigidBody", uri);
    }

    private static void ValidateIndexSize(byte size, string kind, string? uri)
    {
        if (size is not (1 or 2 or 4))
        {
            throw new InvalidDataException($"Invalid PMX {kind} index size {size} in '{uri}'.");
        }
    }

    private static string ReadPmxString(BinaryReader reader, byte encoding)
    {
        int byteLength = reader.ReadInt32();
        if (byteLength <= 0)
        {
            return string.Empty;
        }

        byte[] bytes = reader.ReadBytes(byteLength);
        if (bytes.Length < byteLength)
        {
            throw new EndOfStreamException("Unexpected end of stream while reading PMX string.");
        }

        return encoding == 0
            ? Encoding.Unicode.GetString(bytes)
            : Encoding.UTF8.GetString(bytes);
    }

    private static uint ReadUnsignedIndex(BinaryReader reader, byte size) => size switch
    {
        1 => reader.ReadByte(),
        2 => reader.ReadUInt16(),
        4 => reader.ReadUInt32(),
        _ => throw new InvalidDataException($"Unsupported PMX unsigned index size {size}.")
    };

    private static int ReadSignedIndex(BinaryReader reader, byte size) => size switch
    {
        1 => reader.ReadSByte(),
        2 => reader.ReadInt16(),
        4 => reader.ReadInt32(),
        _ => throw new InvalidDataException($"Unsupported PMX signed index size {size}.")
    };

    private static Vector2 ReadVector2(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle());

    private static Vector3 ReadVector3(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static Vector4 ReadVector4(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static Vector3 ConvertPmxPosition(Vector3 pmxPos) =>
        new(pmxPos.X * PmxToMetersScale, pmxPos.Y * PmxToMetersScale, -pmxPos.Z * PmxToMetersScale);

    private static Vector3 ConvertPmxNormal(Vector3 pmxNormal)
    {
        var flipped = new Vector3(pmxNormal.X, pmxNormal.Y, -pmxNormal.Z);
        return flipped.LengthSquared() > 1e-8f ? Vector3.Normalize(flipped) : Vector3.UnitY;
    }

    private static AibouVertex[] ReadVertices(BinaryReader reader, PmxGlobals globals)
    {
        int vertexCount = reader.ReadInt32();
        if (vertexCount < 0)
        {
            throw new InvalidDataException($"Invalid PMX vertex count {vertexCount}.");
        }

        var vertices = new AibouVertex[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            Vector3 position = ConvertPmxPosition(ReadVector3(reader));
            Vector3 normal = ConvertPmxNormal(ReadVector3(reader));
            Vector2 uv = ReadVector2(reader);

            Vector2 uv1 = Vector2.Zero;
            for (int a = 0; a < globals.AdditionalVec4Count; a++)
            {
                Vector4 extra = ReadVector4(reader);
                if (a == 0)
                {
                    uv1 = new Vector2(extra.X, extra.Y);
                }
            }

            byte weightType = reader.ReadByte();
            uint b0 = 0;
            uint b1 = 0;
            uint b2 = 0;
            uint b3 = 0;
            Vector4 weights;

            switch (weightType)
            {
                case 0: // BDEF1
                    {
                        int idx0 = ReadSignedIndex(reader, globals.BoneIndexSize);
                        b0 = idx0 >= 0 ? (uint)idx0 : 0u;
                        weights = new Vector4(1f, 0f, 0f, 0f);
                        break;
                    }
                case 1: // BDEF2
                    {
                        int idx0 = ReadSignedIndex(reader, globals.BoneIndexSize);
                        int idx1 = ReadSignedIndex(reader, globals.BoneIndexSize);
                        float w0 = reader.ReadSingle();
                        float w1 = 1f - w0;
                        NormalizeTwoBoneWeights(idx0, idx1, w0, w1, out b0, out b1, out weights);
                        break;
                    }
                case 2: // BDEF4
                case 4: // QDEF (PMX 2.1)
                    {
                        int idx0 = ReadSignedIndex(reader, globals.BoneIndexSize);
                        int idx1 = ReadSignedIndex(reader, globals.BoneIndexSize);
                        int idx2 = ReadSignedIndex(reader, globals.BoneIndexSize);
                        int idx3 = ReadSignedIndex(reader, globals.BoneIndexSize);
                        float w0 = reader.ReadSingle();
                        float w1 = reader.ReadSingle();
                        float w2 = reader.ReadSingle();
                        float w3 = reader.ReadSingle();
                        NormalizeFourBoneWeights(idx0, idx1, idx2, idx3, w0, w1, w2, w3,
                            out b0, out b1, out b2, out b3, out weights);
                        break;
                    }
                case 3: // SDEF -> converted to normalized 2-bone LBS weights
                    {
                        int idx0 = ReadSignedIndex(reader, globals.BoneIndexSize);
                        int idx1 = ReadSignedIndex(reader, globals.BoneIndexSize);
                        float w0 = reader.ReadSingle();
                        _ = ReadVector3(reader); // C
                        _ = ReadVector3(reader); // R0
                        _ = ReadVector3(reader); // R1
                        NormalizeTwoBoneWeights(idx0, idx1, w0, 1f - w0, out b0, out b1, out weights);
                        break;
                    }
                default:
                    throw new InvalidDataException($"Unsupported PMX vertex weight deform type {weightType}.");
            }

            float edgeScale = reader.ReadSingle();

            vertices[i] = new AibouVertex
            {
                Position = position,
                Normal = normal,
                TexCoord = uv,
                Tangent = new Vector4(1f, 0f, 0f, 1f),
                BoneIndex0 = b0,
                BoneIndex1 = b1,
                BoneIndex2 = b2,
                BoneIndex3 = b3,
                BoneWeights = weights,
                Color = new Vector4(1f, 1f, 1f, edgeScale),
                TexCoord1 = uv1
            };
        }

        return vertices;
    }

    private static void NormalizeTwoBoneWeights(
        int idx0, int idx1, float w0, float w1,
        out uint b0, out uint b1, out Vector4 weights)
    {
        if (idx0 < 0)
        {
            idx0 = 0;
            w0 = 0f;
        }
        if (idx1 < 0)
        {
            idx1 = 0;
            w1 = 0f;
        }
        w0 = MathF.Max(0f, w0);
        w1 = MathF.Max(0f, w1);

        b0 = (uint)idx0;
        b1 = (uint)idx1;

        float sum = w0 + w1;
        weights = sum > 1e-6f
            ? new Vector4(w0 / sum, w1 / sum, 0f, 0f)
            : new Vector4(1f, 0f, 0f, 0f);
    }

    private static void NormalizeFourBoneWeights(
        int idx0, int idx1, int idx2, int idx3,
        float w0, float w1, float w2, float w3,
        out uint b0, out uint b1, out uint b2, out uint b3,
        out Vector4 weights)
    {
        if (idx0 < 0)
        {
            idx0 = 0;
            w0 = 0f;
        }
        if (idx1 < 0)
        {
            idx1 = 0;
            w1 = 0f;
        }
        if (idx2 < 0)
        {
            idx2 = 0;
            w2 = 0f;
        }
        if (idx3 < 0)
        {
            idx3 = 0;
            w3 = 0f;
        }

        w0 = MathF.Max(0f, w0);
        w1 = MathF.Max(0f, w1);
        w2 = MathF.Max(0f, w2);
        w3 = MathF.Max(0f, w3);

        b0 = (uint)idx0;
        b1 = (uint)idx1;
        b2 = (uint)idx2;
        b3 = (uint)idx3;

        float sum = w0 + w1 + w2 + w3;
        weights = sum > 1e-6f
            ? new Vector4(w0 / sum, w1 / sum, w2 / sum, w3 / sum)
            : new Vector4(1f, 0f, 0f, 0f);
    }

    private static uint[] ReadSurfaceIndices(BinaryReader reader, PmxGlobals globals)
    {
        int indexCount = reader.ReadInt32();
        if (indexCount < 0)
        {
            throw new InvalidDataException($"Invalid PMX surface index count {indexCount}.");
        }

        var indices = new uint[indexCount];
        for (int i = 0; i < indexCount; i++)
        {
            indices[i] = ReadUnsignedIndex(reader, globals.VertexIndexSize);
        }

        return indices;
    }

    private static string[] ReadTextureTable(BinaryReader reader, PmxGlobals globals)
    {
        int textureCount = reader.ReadInt32();
        if (textureCount < 0)
        {
            throw new InvalidDataException($"Invalid PMX texture count {textureCount}.");
        }

        var paths = new string[textureCount];
        for (int i = 0; i < textureCount; i++)
        {
            paths[i] = ReadPmxString(reader, globals.Encoding);
        }

        return paths;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "StbImageSharp and file I/O may throw on malformed or unsupported external PMX textures; skip gracefully.")]
    private static Dictionary<int, int> LoadExternalTextures(string? uri, string[] texturePaths, AibouModelPackage pkg)
    {
        var pmxToPkg = new Dictionary<int, int>();
        if (texturePaths.Length == 0 || string.IsNullOrWhiteSpace(uri) || uri.Contains("://", StringComparison.Ordinal))
        {
            return pmxToPkg;
        }

        string? baseDir = Path.GetDirectoryName(uri);
        if (string.IsNullOrEmpty(baseDir) || !Directory.Exists(baseDir))
        {
            return pmxToPkg;
        }

        for (int i = 0; i < texturePaths.Length; i++)
        {
            string rawPath = texturePaths[i];
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            string ext = Path.GetExtension(rawPath);
            if (string.Equals(ext, ".spa", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(ext, ".sph", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string normalized = rawPath
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            string fullPath = Path.Combine(baseDir, normalized);
            if (!File.Exists(fullPath))
            {
                continue;
            }

            try
            {
                byte[] imageBytes = File.ReadAllBytes(fullPath);
                ImageResult decoded = ImageResult.FromMemory(imageBytes, ColorComponents.RedGreenBlueAlpha);
                pmxToPkg[i] = pkg.Textures.Count;
                pkg.Textures.Add(new AibouTexture
                {
                    Name = Path.GetFileName(rawPath),
                    Width = (uint)decoded.Width,
                    Height = (uint)decoded.Height,
                    RgbaPixels = decoded.Data,
                    IsSrgb = true
                });
            }
            catch
            {
                // Skip unsupported or corrupt sibling textures gracefully.
            }
        }

        return pmxToPkg;
    }

    private static PmxMaterialData[] ReadMaterials(BinaryReader reader, PmxGlobals globals)
    {
        int materialCount = reader.ReadInt32();
        if (materialCount < 0)
        {
            throw new InvalidDataException($"Invalid PMX material count {materialCount}.");
        }

        var materials = new PmxMaterialData[materialCount];
        for (int i = 0; i < materialCount; i++)
        {
            string nameLocal = ReadPmxString(reader, globals.Encoding);
            string nameEnglish = ReadPmxString(reader, globals.Encoding);
            Vector4 diffuse = ReadVector4(reader);
            Vector3 specular = ReadVector3(reader);
            float specularPower = reader.ReadSingle();
            Vector3 ambient = ReadVector3(reader);
            byte drawingFlags = reader.ReadByte();
            Vector4 edgeColor = ReadVector4(reader);
            float edgeSize = reader.ReadSingle();
            int textureIndex = ReadSignedIndex(reader, globals.TextureIndexSize);
            _ = ReadSignedIndex(reader, globals.TextureIndexSize); // environment texture index
            _ = reader.ReadByte(); // environment blend mode
            byte toonReference = reader.ReadByte();
            int toonTextureIndex = toonReference == 0
                ? ReadSignedIndex(reader, globals.TextureIndexSize)
                : reader.ReadByte();
            _ = ReadPmxString(reader, globals.Encoding); // memo
            int surfaceCount = reader.ReadInt32();

            materials[i] = new PmxMaterialData(
                NameLocal: nameLocal,
                NameEnglish: nameEnglish,
                Diffuse: diffuse,
                Specular: specular,
                SpecularPower: specularPower,
                Ambient: ambient,
                DrawingFlags: drawingFlags,
                EdgeColor: edgeColor,
                EdgeSize: edgeSize,
                TextureIndex: textureIndex,
                ToonReference: toonReference,
                ToonTextureIndex: toonTextureIndex,
                SurfaceCount: surfaceCount);
        }

        return materials;
    }

    private static PmxBoneData[] ReadBones(BinaryReader reader, PmxGlobals globals)
    {
        int boneCount = reader.ReadInt32();
        if (boneCount < 0)
        {
            throw new InvalidDataException($"Invalid PMX bone count {boneCount}.");
        }

        var bones = new PmxBoneData[boneCount];
        for (int i = 0; i < boneCount; i++)
        {
            string nameLocal = ReadPmxString(reader, globals.Encoding);
            string nameEnglish = ReadPmxString(reader, globals.Encoding);
            Vector3 worldPos = ConvertPmxPosition(ReadVector3(reader));
            int parentIndex = ReadSignedIndex(reader, globals.BoneIndexSize);
            _ = reader.ReadInt32(); // deform layer
            ushort flags = reader.ReadUInt16();

            // Tail position: bone index (0x0001) or Vector3 offset
            if ((flags & 0x0001) != 0)
            {
                _ = ReadSignedIndex(reader, globals.BoneIndexSize);
            }
            else
            {
                _ = ReadVector3(reader);
            }

            // Inherit rotation (0x0100) or inherit translation (0x0200)
            int source = -1;
            float influence = 0;
            if ((flags & (0x0100 | 0x0200)) != 0)
            {
                source = ReadSignedIndex(reader, globals.BoneIndexSize);
                influence = reader.ReadSingle();
            }

            // Fixed axis (0x0400)
            if ((flags & 0x0400) != 0)
            {
                _ = ReadVector3(reader);
            }

            // Local coordinate axes (0x0800)
            if ((flags & 0x0800) != 0)
            {
                _ = ReadVector3(reader);
                _ = ReadVector3(reader);
            }

            // External parent deform (0x2000)
            if ((flags & 0x2000) != 0)
            {
                _ = reader.ReadInt32();
            }

            // IK (0x0020)
            if ((flags & 0x0020) != 0)
            {
                _ = ReadSignedIndex(reader, globals.BoneIndexSize); // IK target
                _ = reader.ReadInt32(); // loop count
                _ = reader.ReadSingle(); // angle limit in radians
                int linkCount = reader.ReadInt32();
                for (int l = 0; l < linkCount; l++)
                {
                    _ = ReadSignedIndex(reader, globals.BoneIndexSize);
                    byte hasAngleLimit = reader.ReadByte();
                    if (hasAngleLimit != 0)
                    {
                        _ = ReadVector3(reader); // limit min
                        _ = ReadVector3(reader); // limit max
                    }
                }
            }

            bones[i] = new PmxBoneData(nameLocal, nameEnglish, worldPos, parentIndex,
                (flags & 0x0100) != 0 ? source : -1, influence);
        }

        return bones;
    }

    private static AibouSkeleton BuildSkeleton(PmxBoneData[] pmxBones, out int[] oldToNew)
    {
        int count = pmxBones.Length;
        var parentIndices = new int[count];
        for (int i = 0; i < count; i++)
        {
            int p = pmxBones[i].ParentIndex;
            parentIndices[i] = p >= 0 && p < count && p != i ? p : -1;
        }

        // Topological sort so every parent precedes its children.
        var sortedOrder = new int[count];
        oldToNew = new int[count];
        var states = new byte[count];
        int next = 0;
        var path = new Stack<int>();

        for (int start = 0; start < count; start++)
        {
            int current = start;
            while (current >= 0 && states[current] == 0)
            {
                states[current] = 1;
                path.Push(current);
                current = parentIndices[current];
            }

            if (current >= 0 && states[current] == 1)
            {
                throw new InvalidDataException("PMX skeleton contains a cycle in its bone hierarchy.");
            }

            while (path.Count > 0)
            {
                int oldIdx = path.Pop();
                oldToNew[oldIdx] = next;
                sortedOrder[next] = oldIdx;
                states[oldIdx] = 2;
                next++;
            }
        }

        var joints = new SkeletonJoint[count];
        int headBoneIndex = -1;

        for (int newIdx = 0; newIdx < count; newIdx++)
        {
            int oldIdx = sortedOrder[newIdx];
            PmxBoneData bone = pmxBones[oldIdx];
            int oldParent = parentIndices[oldIdx];
            int newParent = oldParent >= 0 ? oldToNew[oldParent] : -1;

            Vector3 localPos = oldParent >= 0
                ? bone.WorldPosition - pmxBones[oldParent].WorldPosition
                : bone.WorldPosition;

            string? role = HumanoidRole(bone.NameLocal) ?? HumanoidRole(bone.NameEnglish);
            if (role == "head" && headBoneIndex < 0)
            {
                headBoneIndex = newIdx;
            }

            string jointName = !string.IsNullOrWhiteSpace(bone.NameEnglish)
                ? bone.NameEnglish
                : !string.IsNullOrWhiteSpace(bone.NameLocal)
                    ? bone.NameLocal
                    : $"Bone_{newIdx}";

            joints[newIdx] = new SkeletonJoint
            {
                Name = jointName,
                ParentIndex = newParent,
                InverseBindMatrix = Matrix4x4.CreateTranslation(-bone.WorldPosition),
                RestLocalTransform = new Transform(localPos, Quaternion.Identity, Vector3.One),
                HumanoidBoneName = role
            };
        }

        return new AibouSkeleton
        {
            Name = "PmxSkeleton",
            Joints = joints,
            HeadBoneIndex = headBoneIndex
        };
    }

    private static string? HumanoidRole(string name)
    {
        string key = name.Normalize(NormalizationForm.FormKC).Replace(" ", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).ToUpperInvariant();
        string side = key is ['左', ..] || key.StartsWith("LEFT", StringComparison.Ordinal) ? "left"
            : key is ['右', ..] || key.StartsWith("RIGHT", StringComparison.Ordinal) ? "right" : "";
        if (side.Length == 0)
        {
            return key switch
            {
                "下半身" or "HIPS" or "PELVIS" => "hips",
                "上半身" or "SPINE" => "spine",
                "上半身2" or "CHEST" => "chest",
                "上半身3" or "UPPERCHEST" => "upperChest",
                "首" or "NECK" => "neck",
                "頭" or "HEAD" => "head",
                "あご" or "JAW" => "jaw",
                _ => null
            };
        }
        string part = key[(key[0] is '左' or '右' ? 1 : side.Length)..];
        string? role = part switch
        {
            "目" or "EYE" => "Eye",
            "肩" or "SHOULDER" => "Shoulder",
            "腕" or "ARM" or "UPPERARM" => "UpperArm",
            "ひじ" or "肘" or "ELBOW" or "LOWERARM" => "LowerArm",
            "手首" or "WRIST" or "HAND" => "Hand",
            "足" or "LEG" or "UPPERLEG" => "UpperLeg",
            "ひざ" or "膝" or "KNEE" or "LOWERLEG" => "LowerLeg",
            "足首" or "ANKLE" or "FOOT" => "Foot",
            "つま先" or "TOES" => "Toes",
            "親指0" => "ThumbMetacarpal",
            "親指1" => "ThumbProximal",
            "親指2" => "ThumbDistal",
            _ => null
        };
        if (role is null && part.Length > 1)
        {
            string? finger = part[..^1] switch
            {
                "人指" or "人差指" => "Index",
                "中指" => "Middle",
                "薬指" => "Ring",
                "小指" => "Little",
                _ => null
            };
            string? segment = part[^1] switch { '1' => "Proximal", '2' => "Intermediate", '3' => "Distal", _ => null };
            if (finger != null && segment != null)
            {
                role = finger + segment;
            }
        }
        return role == null ? null : side + role;
    }

    private static void RemapVertexBones(AibouVertex[] vertices, int[] oldToNew)
    {
        uint boneCount = (uint)oldToNew.Length;
        for (int i = 0; i < vertices.Length; i++)
        {
            ref AibouVertex v = ref vertices[i];
            v.BoneIndex0 = v.BoneIndex0 < boneCount ? (uint)oldToNew[v.BoneIndex0] : 0u;
            v.BoneIndex1 = v.BoneIndex1 < boneCount ? (uint)oldToNew[v.BoneIndex1] : 0u;
            v.BoneIndex2 = v.BoneIndex2 < boneCount ? (uint)oldToNew[v.BoneIndex2] : 0u;
            v.BoneIndex3 = v.BoneIndex3 < boneCount ? (uint)oldToNew[v.BoneIndex3] : 0u;
        }
    }

    private static List<PmxMorph> ReadMorphs(BinaryReader reader, PmxGlobals globals, int[] boneMap)
    {
        int morphCount = reader.ReadInt32();
        if (morphCount < 0)
        {
            throw new InvalidDataException($"Invalid PMX morph count {morphCount}.");
        }

        var morphs = new List<PmxMorph>();
        for (int m = 0; m < morphCount; m++)
        {
            string nameLocal = ReadPmxString(reader, globals.Encoding);
            string nameEnglish = ReadPmxString(reader, globals.Encoding);
            _ = reader.ReadByte(); // panel type
            byte morphType = reader.ReadByte();
            int offsetCount = reader.ReadInt32();
            if (offsetCount < 0)
            {
                throw new InvalidDataException($"Invalid PMX morph offset count {offsetCount}.");
            }

            var morph = new PmxMorph(!string.IsNullOrWhiteSpace(nameEnglish) ? nameEnglish
                : !string.IsNullOrWhiteSpace(nameLocal) ? nameLocal : $"Morph_{m}", Preset(nameLocal) ?? Preset(nameEnglish));
            morphs.Add(morph);
            switch (morphType)
            {
                case 0: // Group
                case 9: // Flip (PMX 2.1)
                    {
                        for (int o = 0; o < offsetCount; o++)
                        {
                            morph.Children.Add((ReadSignedIndex(reader, globals.MorphIndexSize), reader.ReadSingle()));
                        }
                        break;
                    }
                case 1: // Vertex
                    {
                        var offsets = new PmxVertexMorphOffset[offsetCount];
                        for (int o = 0; o < offsetCount; o++)
                        {
                            uint vertexIndex = ReadUnsignedIndex(reader, globals.VertexIndexSize);
                            Vector3 delta = ConvertPmxPosition(ReadVector3(reader));
                            offsets[o] = new PmxVertexMorphOffset(vertexIndex, delta);
                        }
                        morph.Offsets = offsets;
                        break;
                    }
                case 2: // Bone
                    {
                        for (int o = 0; o < offsetCount; o++)
                        {
                            int bone = ReadSignedIndex(reader, globals.BoneIndexSize);
                            Vector3 translation = ConvertPmxPosition(ReadVector3(reader));
                            Vector4 q = ReadVector4(reader);
                            if ((uint)bone < (uint)boneMap.Length)
                            {
                                morph.Bones.Add(new(boneMap[bone], translation, new Quaternion(-q.X, -q.Y, q.Z, q.W)));
                            }
                        }
                        break;
                    }
                case 3: // UV
                case 4: // Additional UV1
                case 5: // Additional UV2
                case 6: // Additional UV3
                case 7: // Additional UV4
                    {
                        for (int o = 0; o < offsetCount; o++)
                        {
                            _ = ReadUnsignedIndex(reader, globals.VertexIndexSize);
                            _ = ReadVector4(reader);
                        }
                        break;
                    }
                case 8: // Material
                    {
                        for (int o = 0; o < offsetCount; o++)
                        {
                            int material = ReadSignedIndex(reader, globals.MaterialIndexSize);
                            bool multiply = reader.ReadByte() == 0;
                            Vector4 diffuse = ReadVector4(reader);
                            Vector3 specular = ReadVector3(reader);
                            _ = reader.ReadSingle(); // specularPower
                            Vector3 ambient = ReadVector3(reader);
                            Vector4 edge = ReadVector4(reader);
                            _ = reader.ReadSingle(); // edgeSize
                            Vector4 tint = ReadVector4(reader);
                            _ = ReadVector4(reader); // environment tint
                            _ = ReadVector4(reader); // toon tint
                            morph.Materials.Add(new(material, multiply, diffuse, specular, ambient, edge, tint));
                        }
                        break;
                    }
                case 10: // Impulse (PMX 2.1)
                    {
                        for (int o = 0; o < offsetCount; o++)
                        {
                            _ = ReadSignedIndex(reader, globals.RigidBodyIndexSize);
                            _ = reader.ReadByte(); // local flag
                            _ = ReadVector3(reader); // velocity
                            _ = ReadVector3(reader); // torque
                        }
                        break;
                    }
                default:
                    throw new InvalidDataException($"Unsupported PMX morph type {morphType}.");
            }
        }

        return morphs;
    }

    private static string? Preset(string name) => name.Normalize(NormalizationForm.FormKC).ToUpperInvariant() switch
    {
        "あ" or "A" or "AA" => "aa",
        "い" or "I" or "IH" => "ih",
        "う" or "U" or "OU" => "ou",
        "え" or "E" or "EE" => "ee",
        "お" or "O" or "OH" => "oh",
        "まばたき" or "瞬き" or "BLINK" => "blink",
        "ウィンク" or "BLINKLEFT" => "blinkLeft",
        "ウィンク右" or "BLINKRIGHT" => "blinkRight",
        "笑い" or "笑顔" or "HAPPY" => "happy",
        "怒り" or "ANGRY" => "angry",
        "悲しみ" or "SAD" => "sad",
        "びっくり" or "SURPRISED" => "surprised",
        _ => null
    };

    private static AvatarExpression[] ResolveExpressions(List<PmxMorph> morphs, List<AibouMaterial> materials)
    {
        var result = new List<AvatarExpression>();
        var names = new HashSet<string>(morphs.Select(m => m.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var morph in morphs)
        {
            var vertices = new List<AvatarMorphBind>();
            var bones = new List<AvatarBoneBind>();
            var colors = new List<AvatarMaterialBind>();
            var active = new HashSet<PmxMorph>();
            void Expand(PmxMorph current, float weight)
            {
                if (active.Count >= 64 || !active.Add(current))
                {
                    throw new InvalidDataException("Cyclic or excessively deep PMX group morph.");
                }
                foreach (var child in current.Children)
                {
                    if ((uint)child.Index < (uint)morphs.Count)
                    {
                        Expand(morphs[child.Index], weight * child.Weight);
                    }
                }
                foreach (var bind in current.Binds)
                {
                    vertices.Add(bind with { Weight = weight });
                }
                foreach (var bind in current.Bones)
                {
                    bones.Add(new(bind.JointIndex, bind.Translation * weight, Quaternion.Slerp(Quaternion.Identity, bind.Rotation, weight)));
                }
                foreach (var offset in current.Materials)
                {
                    for (int i = 0; i < materials.Count; i++)
                    {
                        if (offset.Index != -1 && offset.Index != i)
                        {
                            continue;
                        }
                        void Add(string parameter, Vector4 value)
                        {
                            var original = materials[i].GetVector(parameter);
                            var target = offset.Multiply ? original * value : original + value;
                            colors.Add(new(i, parameter, Vector4.Lerp(original, target, weight)));
                        }
                        float alpha = offset.Multiply ? 1 : 0;
                        Add(MaterialParameterNames.BaseColor, offset.Multiply ? offset.Diffuse * offset.Tint : offset.Diffuse + offset.Tint);
                        Add(MaterialParameterNames.RimColor, new(offset.Specular, alpha));
                        Add(MaterialParameterNames.ShadeColor, new(offset.Ambient, alpha));
                        Add(MaterialParameterNames.OutlineColor, offset.Edge);
                    }
                }
                active.Remove(current);
            }

            Expand(morph, 1);
            if (vertices.Count + bones.Count + colors.Count != 0)
            {
                bool canonical = string.Equals(morph.Name, morph.Preset, StringComparison.OrdinalIgnoreCase);
                var expression = new AvatarExpression
                {
                    Name = canonical ? morph.Preset! : morph.Name,
                    IsPreset = canonical,
                    MorphBinds = vertices.ToArray(),
                    BoneBinds = bones.ToArray(),
                    MaterialBinds = colors.ToArray()
                };
                result.Add(expression);
                if (morph.Preset is { } preset && names.Add(preset))
                {
                    result.Add(new AvatarExpression
                    {
                        Name = preset,
                        IsPreset = true,
                        MorphBinds = expression.MorphBinds,
                        BoneBinds = expression.BoneBinds,
                        MaterialBinds = expression.MaterialBinds
                    });
                }
            }
        }
        return AvatarDefinition.ResolveNames(result);
    }

    private static void BuildMaterialsAndMeshes(
        AibouModelPackage pkg,
        AibouVertex[] globalVertices,
        uint[] globalIndices,
        PmxMaterialData[] pmxMaterials,
        Dictionary<int, int> pmxTexToPkgTex,
        List<PmxMorph> morphs)
    {
        int indexCursor = 0;
        int headBoneIndex = pkg.Skeleton?.HeadBoneIndex ?? -1;

        for (int m = 0; m < pmxMaterials.Length; m++)
        {
            PmxMaterialData mat = pmxMaterials[m];
            string matName = !string.IsNullOrWhiteSpace(mat.NameEnglish)
                ? mat.NameEnglish
                : !string.IsNullOrWhiteSpace(mat.NameLocal)
                    ? mat.NameLocal
                    : $"Material_{m}";

            bool doubleSided = (mat.DrawingFlags & 0x01) != 0;
            bool hasEdge = (mat.DrawingFlags & 0x10) != 0;
            float outlineWidth = hasEdge ? mat.EdgeSize * EdgeSizeToMetersScale : 0f;
            MaterialBlendMode blendMode = mat.Diffuse.W < 0.999f
                ? MaterialBlendMode.AlphaBlend
                : MaterialBlendMode.Opaque;

            var shadeColor = new Vector4(
                mat.Ambient.X * mat.Diffuse.X,
                mat.Ambient.Y * mat.Diffuse.Y,
                mat.Ambient.Z * mat.Diffuse.Z,
                1f);

            var aibouMat = new AibouMaterial
            {
                Name = matName,
                ShadingModel = MaterialShadingModel.MToon,
                BlendMode = blendMode,
                DoubleSided = doubleSided,
                Vectors = new(StringComparer.OrdinalIgnoreCase)
                {
                    [MaterialParameterNames.BaseColor] = mat.Diffuse,
                    [MaterialParameterNames.ShadeColor] = shadeColor,
                    [MaterialParameterNames.Emissive] = Vector4.Zero,
                    [MaterialParameterNames.RimColor] = new Vector4(mat.Specular, 0f),
                    [MaterialParameterNames.OutlineColor] = mat.EdgeColor
                },
                Scalars = new(StringComparer.OrdinalIgnoreCase)
                {
                    [MaterialParameterNames.Metallic] = 0f,
                    [MaterialParameterNames.Roughness] = Math.Clamp(1f - MathF.Min(mat.SpecularPower, 128f) / 128f, 0.1f, 0.95f),
                    [MaterialParameterNames.NormalScale] = 1f,
                    [MaterialParameterNames.OcclusionStrength] = 1f,
                    [MaterialParameterNames.EmissiveStrength] = 1f,
                    [MaterialParameterNames.ShadeShift] = -0.1f,
                    [MaterialParameterNames.Toony] = 0.85f,
                    [MaterialParameterNames.RimPower] = Math.Clamp(mat.SpecularPower, 1f, 32f),
                    [MaterialParameterNames.OutlineWidth] = outlineWidth
                }
            };

            var matTextures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (mat.TextureIndex >= 0 && pmxTexToPkgTex.TryGetValue(mat.TextureIndex, out int baseTexIdx))
            {
                matTextures[MaterialParameterNames.BaseColor] = baseTexIdx;
            }

            if (mat.ToonReference == 0 && mat.ToonTextureIndex >= 0 && pmxTexToPkgTex.TryGetValue(mat.ToonTextureIndex, out int rampTexIdx))
            {
                matTextures[MaterialParameterNames.Ramp] = rampTexIdx;
            }

            pkg.Materials.Add(aibouMat);
            pkg.MaterialTextureIndices.Add(matTextures);

            int surfaceCount = Math.Max(0, mat.SurfaceCount);
            int available = Math.Min(surfaceCount, globalIndices.Length - indexCursor);
            int triCount = available / 3;
            if (triCount > 0)
            {
                AibouMesh mesh = BuildMaterialMesh(
                    matName,
                    globalVertices,
                    globalIndices,
                    indexCursor,
                    triCount,
                    morphs,
                    pkg.Meshes.Count);
                mesh.HeadBoneIndex = headBoneIndex;
                pkg.Meshes.Add(mesh);
                pkg.MeshMaterialIndices.Add(m);
            }

            indexCursor += available;
        }

        if (pkg.Materials.Count == 0)
        {
            pkg.Materials.Add(new AibouMaterial
            {
                Name = "DefaultMToon",
                ShadingModel = MaterialShadingModel.MToon
            });
            pkg.MaterialTextureIndices.Add(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        }
    }

    private static AibouMesh BuildMaterialMesh(
        string meshName,
        AibouVertex[] globalVertices,
        uint[] globalIndices,
        int indexStart,
        int triCount,
        List<PmxMorph> morphs,
        int primitiveIndex)
    {
        var globalToLocal = new Dictionary<uint, uint>(triCount * 2);
        var localVertices = new List<AibouVertex>(triCount * 2);
        var localIndices = new uint[triCount * 3];

        for (int t = 0; t < triCount; t++)
        {
            int src = indexStart + t * 3;
            uint g0 = globalIndices[src];
            uint g1 = globalIndices[src + 1];
            uint g2 = globalIndices[src + 2];

            uint l0 = GetOrAddLocalVertex(g0, globalVertices, globalToLocal, localVertices);
            uint l1 = GetOrAddLocalVertex(g1, globalVertices, globalToLocal, localVertices);
            uint l2 = GetOrAddLocalVertex(g2, globalVertices, globalToLocal, localVertices);

            // Flip CW (PMX left-handed) to CCW (Aibou right-handed)
            int dst = t * 3;
            localIndices[dst] = l0;
            localIndices[dst + 1] = l2;
            localIndices[dst + 2] = l1;
        }

        AibouVertex[] verts = localVertices.ToArray();
        ComputeTangents(verts, localIndices);

        var meshMorphs = new List<AibouMorphTarget>();
        foreach (var morph in morphs)
        {
            Vector3[]? posDeltas = null;
            for (int o = 0; o < morph.Offsets.Length; o++)
            {
                PmxVertexMorphOffset offset = morph.Offsets[o];
                if (globalToLocal.TryGetValue(offset.VertexIndex, out uint localIdx))
                {
                    posDeltas ??= new Vector3[verts.Length];
                    posDeltas[localIdx] += offset.PositionDelta;
                }
            }

            if (posDeltas is not null)
            {
                int localMorphIndex = meshMorphs.Count;
                morph.Binds.Add(new(primitiveIndex, localMorphIndex, 1));
                meshMorphs.Add(new AibouMorphTarget
                {
                    Name = morph.Name,
                    PositionDeltas = posDeltas,
                    NormalDeltas = new Vector3[verts.Length]
                });
            }
        }

        return GeometryPreprocessor.BuildLodsAndMeshlets(meshName, verts, localIndices, meshMorphs.ToArray());
    }

    private static uint GetOrAddLocalVertex(
        uint globalIdx,
        AibouVertex[] globalVertices,
        Dictionary<uint, uint> globalToLocal,
        List<AibouVertex> localVertices)
    {
        if (globalToLocal.TryGetValue(globalIdx, out uint existing))
        {
            return existing;
        }

        uint localIdx = (uint)localVertices.Count;
        globalToLocal[globalIdx] = localIdx;
        localVertices.Add(globalIdx < (uint)globalVertices.Length
            ? globalVertices[globalIdx]
            : new AibouVertex());
        return localIdx;
    }

    private static void ComputeTangents(AibouVertex[] vertices, uint[] indices)
    {
        var tan1 = new Vector3[vertices.Length];
        var tan2 = new Vector3[vertices.Length];

        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            uint i0 = indices[i];
            uint i1 = indices[i + 1];
            uint i2 = indices[i + 2];

            Vector3 p0 = vertices[i0].Position;
            Vector3 p1 = vertices[i1].Position;
            Vector3 p2 = vertices[i2].Position;

            Vector2 uv0 = vertices[i0].TexCoord;
            Vector2 uv1 = vertices[i1].TexCoord;
            Vector2 uv2 = vertices[i2].TexCoord;

            Vector3 e1 = p1 - p0;
            Vector3 e2 = p2 - p0;
            float du1 = uv1.X - uv0.X;
            float dv1 = uv1.Y - uv0.Y;
            float du2 = uv2.X - uv0.X;
            float dv2 = uv2.Y - uv0.Y;

            float denom = du1 * dv2 - du2 * dv1;
            if (MathF.Abs(denom) < 1e-8f)
            {
                continue;
            }

            float r = 1f / denom;
            Vector3 sDir = (e1 * dv2 - e2 * dv1) * r;
            Vector3 tDir = (e2 * du1 - e1 * du2) * r;

            tan1[i0] += sDir;
            tan1[i1] += sDir;
            tan1[i2] += sDir;
            tan2[i0] += tDir;
            tan2[i1] += tDir;
            tan2[i2] += tDir;
        }

        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 n = vertices[i].Normal;
            Vector3 t = tan1[i] - n * Vector3.Dot(n, tan1[i]);
            if (t.LengthSquared() > 1e-8f)
            {
                t = Vector3.Normalize(t);
                float handedness = Vector3.Dot(Vector3.Cross(n, t), tan2[i]) < 0f ? -1f : 1f;
                vertices[i].Tangent = new Vector4(t, handedness);
            }
            else
            {
                Vector3 fallbackAxis = MathF.Abs(n.Y) < 0.99f ? Vector3.UnitY : Vector3.UnitX;
                Vector3 fallbackTangent = Vector3.Normalize(Vector3.Cross(fallbackAxis, n));
                vertices[i].Tangent = new Vector4(fallbackTangent, 1f);
            }
        }
    }

    private readonly record struct PmxGlobals(
        byte Encoding,
        byte AdditionalVec4Count,
        byte VertexIndexSize,
        byte TextureIndexSize,
        byte MaterialIndexSize,
        byte BoneIndexSize,
        byte MorphIndexSize,
        byte RigidBodyIndexSize);

    private readonly record struct PmxMaterialData(
        string NameLocal,
        string NameEnglish,
        Vector4 Diffuse,
        Vector3 Specular,
        float SpecularPower,
        Vector3 Ambient,
        byte DrawingFlags,
        Vector4 EdgeColor,
        float EdgeSize,
        int TextureIndex,
        byte ToonReference,
        int ToonTextureIndex,
        int SurfaceCount);

    private readonly record struct PmxBoneData(
        string NameLocal,
        string NameEnglish,
        Vector3 WorldPosition,
        int ParentIndex,
        int RotationSource,
        float Influence);

    private readonly record struct PmxVertexMorphOffset(
        uint VertexIndex,
        Vector3 PositionDelta);

    private readonly record struct PmxMaterialOffset(int Index, bool Multiply, Vector4 Diffuse, Vector3 Specular,
        Vector3 Ambient, Vector4 Edge, Vector4 Tint);

    private sealed class PmxMorph(string name, string? preset)
    {
        internal string Name { get; } = name;
        internal string? Preset { get; } = preset;
        internal PmxVertexMorphOffset[] Offsets { get; set; } = [];
        internal List<AvatarMorphBind> Binds { get; } = [];
        internal List<AvatarBoneBind> Bones { get; } = [];
        internal List<PmxMaterialOffset> Materials { get; } = [];
        internal List<(int Index, float Weight)> Children { get; } = [];
    }
}
