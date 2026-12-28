using System.Numerics;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Rays;

namespace Aibou.Rendering.Reference;

/// <summary>Immutable world-space transport inputs. Instance and primitive IDs identify each triangle.</summary>
public sealed class PathScene
{
    private readonly RayTriangle[] _triangles;
    private readonly PathMaterialEntry[] _entries;
    private readonly int[] _materialIndices;
    private readonly int[] _emitters;
    private readonly Dictionary<(uint Instance, uint Primitive), int> _indices;
    private ulong _fingerprint;

    /// <summary>Copies the geometry and resolves material IDs. The environment is uniform linear radiance.</summary>
    public PathScene(ReadOnlySpan<RayTriangle> triangles, ReadOnlySpan<PathMaterial> materials, Vector3 environment)
    {
        ValidateColor(environment, float.MaxValue);
        Environment = environment;
        var table = new Dictionary<uint, PathMaterial>(materials.Length);
        foreach (ref readonly PathMaterial material in materials)
        {
            ValidateColor(material.BaseColor, 1f);
            ValidateColor(material.Emission, float.MaxValue);
            if (material.Roughness is not (>= 0.04f and <= 1f) || material.Metallic is not (>= 0f and <= 1f))
            {
                throw new ArgumentException("Roughness must be in [0.04, 1] and metallic in [0, 1].", nameof(materials));
            }
            if (!float.IsFinite(material.Transmission) || material.Transmission is < 0f or > 1f ||
                !float.IsFinite(material.IndexOfRefraction) || material.IndexOfRefraction is < 1f or > 3f ||
                !IsFiniteNonNegative(material.Absorption) ||
                (material.Transmission > 0f && (material.Model != PathShadingModel.Physical || material.CharacterSurface is not null)))
            {
                throw new ArgumentException("Dielectric transmission requires a standard, non-character surface with a valid IOR and absorption.", nameof(materials));
            }

            table.Add(material.MaterialId, material);
        }

        _triangles = triangles.ToArray();
        _materialIndices = new int[triangles.Length];
        var entries = new List<PathMaterialEntry>(materials.Length);
        var entryIndices = new Dictionary<PathMaterialEntry, int>(materials.Length);
        RaySurface previousSurface = default;
        int previousEntry = -1;
        _indices = new(triangles.Length);
        List<int> emitters = [];
        for (int i = 0; i < triangles.Length; i++)
        {
            ref readonly RayTriangle triangle = ref _triangles[i];
            triangle.Validate();
            _indices.Add((triangle.InstanceId, triangle.PrimitiveIndex), i);
            HasBlendedSurfaces |= triangle.Surface.Blended;
            if (previousEntry >= 0 && triangle.Surface == previousSurface)
            {
                _materialIndices[i] = previousEntry;
                AddEmitter(in triangle, i);
                continue;
            }

            if (!table.TryGetValue(triangle.Surface.MaterialId, out PathMaterial material))
            {
                throw new ArgumentException($"Missing path material {triangle.Surface.MaterialId}.", nameof(materials));
            }

            bool brushed = false;
            if (material.CharacterSurface is { Kind: CharacterSurfaceKind.Layered or CharacterSurfaceKind.Anisotropic } surface)
            {
                brushed = true;
                // The compact GPU triangle has no tangent stream. Express the mean brush direction
                // relative to the shared stable BSDF basis once, before CPU/GPU transport diverges.
                var profile = surface.PhysicalProfile;
                profile.Rotation = MathF.IEEERemainder(profile.Rotation + BrushRotation(triangle), MathF.PI);
                material = material with { CharacterSurface = surface with { PhysicalProfile = profile } };
            }
            HasNormalMaps |= material.NormalTexture is not null;

            var entry = new PathMaterialEntry(
                material,
                triangle.Surface.Alpha,
                triangle.Surface.AlphaCutoff,
                triangle.Surface.Blended,
                triangle.Surface.Approximate || material.Approximate,
                CpuOnlyCoverage: triangle.Surface.Texture is not null && material.BaseTexture is null,
                triangle.Surface.LightLinkMask);
            if (!entryIndices.TryGetValue(entry, out int entryIndex))
            {
                entryIndex = entries.Count;
                entries.Add(entry);
                entryIndices.Add(entry, entryIndex);
            }
            _materialIndices[i] = entryIndex;
            // Brushed materials fold the triangle tangent into their entry, so equal surfaces can need different entries.
            previousSurface = triangle.Surface;
            previousEntry = brushed ? -1 : entryIndex;
            AddEmitter(in triangle, i);
        }

        _entries = entries.ToArray();
        _emitters = emitters.ToArray();

        void AddEmitter(in RayTriangle triangle, int index)
        {
            PathMaterial material = entries[_materialIndices[index]].Material;
            if (material.Emission != Vector3.Zero && material.Model != PathShadingModel.Unlit &&
                Vector3.Cross(triangle.B.Position - triangle.A.Position, triangle.C.Position - triangle.A.Position).LengthSquared() > 1e-20f)
            {
                emitters.Add(index);
            }
        }
    }
    /// <summary>Gets the immutable posed geometry in acceleration structure order.</summary>
    public ReadOnlySpan<RayTriangle> Triangles => _triangles;

    // Bound scenes own their private copy. Never mutate a caller-supplied SetScene snapshot.
    internal void RefitBoundGeometry(ReadOnlySpan<RayTriangle> geometry)
    {
        for (int i = 0; i < geometry.Length; i++)
        {
            ref readonly RayTriangle t = ref geometry[i];
            _triangles[i] = t with
            {
                A = t.A with { Color = Vector4.One },
                B = t.B with { Color = Vector4.One },
                C = t.C with { Color = Vector4.One }
            };
        }
        _fingerprint = 0;
    }

    /// <summary>Gets the radiance returned by rays that leave the scene.</summary>
    public Vector3 Environment { get; }

    internal ulong Fingerprint
    {
        get
        {
            if (_fingerprint == 0)
            {
                _fingerprint = ComputeFingerprint();
            }
            return _fingerprint;
        }
    }
    internal bool HasBlendedSurfaces { get; }
    internal bool HasNormalMaps { get; }

    /// <summary>Gets the materials and coverage referenced by <see cref="MaterialIndex"/>.</summary>
    internal ReadOnlySpan<PathMaterialEntry> MaterialEntries => _entries;
    internal ReadOnlySpan<int> Emitters => _emitters;
    internal int IndexOf(uint instanceId, uint primitiveIndex) => _indices[(instanceId, primitiveIndex)];
    internal int MaterialIndex(int triangleIndex) => _materialIndices[triangleIndex];

    internal uint LightLinkMask(int triangleIndex) => _entries[_materialIndices[triangleIndex]].LightLinkMask;

    /// <summary>Gets a triangle's authored material before its textures are sampled.</summary>
    internal PathMaterial Material(int triangleIndex) => _entries[_materialIndices[triangleIndex]].Material;

    /// <summary>Gets the material response at a point on a triangle.</summary>
    internal PathMaterial Resolve(int triangleIndex, Vector2 uv, Vector4 vertexColor) =>
        _entries[_materialIndices[triangleIndex]].Resolve(uv, new Vector3(vertexColor.X, vertexColor.Y, vertexColor.Z));

    /// <summary>Gets the mean radiance an emitter sends from a point, including its texture and coverage.</summary>
    internal Vector3 EmittedRadiance(int triangleIndex, float weightA, float weightB, float weightC)
    {
        ref readonly RayTriangle triangle = ref _triangles[triangleIndex];
        ref readonly PathMaterialEntry entry = ref _entries[_materialIndices[triangleIndex]];
        PathMaterial material = entry.Material;
        if (!entry.NeedsCoverage && material.EmissiveTexture is null)
        {
            return material.Emission;
        }

        Vector2 uv = triangle.A.TexCoord * weightA + triangle.B.TexCoord * weightB + triangle.C.TexCoord * weightC;
        Vector3 emission = material.EmissiveTexture is { } texture
            ? material.Emission * PathSurface.DecodeAuthoredColor(texture.Sample(uv))
            : material.Emission;
        if (!entry.NeedsCoverage)
        {
            return emission;
        }

        float alpha = entry.Alpha * (triangle.Surface.Texture?.Sample(uv, 0f) ?? material.BaseTexture?.Sample(uv).W ?? 1f);
        if (entry.AlphaCutoff > 0f && alpha < entry.AlphaCutoff)
        {
            return Vector3.Zero;
        }
        return entry.Blended ? emission * alpha : emission;
    }

    private ulong ComputeFingerprint()
    {
        var hash = new PathFingerprint();
        hash.Add(Environment);
        hash.Add((uint)_entries.Length);
        foreach (ref readonly PathMaterialEntry entry in _entries.AsSpan())
        {
            PathMaterial material = entry.Material;
            hash.Add(entry.Alpha);
            hash.Add(entry.AlphaCutoff);
            hash.Add(entry.Blended ? 1u : 0u);
            hash.Add((uint)entry.LightLinkMask);
            hash.Add(material.MaterialId);
            hash.Add(material.BaseColor);
            hash.Add(material.Metallic);
            hash.Add(material.Roughness);
            hash.Add(material.Emission);
            hash.Add(material.Transmission);
            hash.Add(material.IndexOfRefraction);
            hash.Add(material.Absorption);
            hash.Add((uint)material.Model);
            hash.Add(material.NormalScale);
            hash.Add(material.ShadeColor);
            hash.Add(material.ShadeShift);
            hash.Add(material.Toony);
            hash.Add(material.RimColor);
            hash.Add(material.RimPower);
            hash.Add(material.BaseTexture?.Fingerprint ?? 0ul);
            hash.Add(material.NormalTexture?.Fingerprint ?? 0ul);
            hash.Add(material.MetalRoughTexture?.Fingerprint ?? 0ul);
            hash.Add(material.EmissiveTexture?.Fingerprint ?? 0ul);
            if (material.CharacterSurface is { } descriptor)
            {
                var packed = PathTrianglePacking.PackCharacterData(descriptor);
                hash.Add(packed.x);
                hash.Add(packed.y);
                hash.Add(packed.z);
                hash.Add(packed.w);
                hash.Add(descriptor.IndirectScale);
            }
        }

        hash.Add((uint)_triangles.Length);
        var textures = new Dictionary<RayAlphaTexture, ulong>();
        for (int i = 0; i < _triangles.Length; i++)
        {
            ref readonly RayTriangle triangle = ref _triangles[i];
            hash.Add(triangle.InstanceId);
            hash.Add(triangle.PrimitiveIndex);
            hash.Add(triangle.A);
            hash.Add(triangle.B);
            hash.Add(triangle.C);
            hash.Add(triangle.Surface.TwoSided ? 1u : 0u);
            hash.Add((uint)_materialIndices[i]);
            ulong textureHash = 0;
            if (triangle.Surface.Texture is { } texture && !textures.TryGetValue(texture, out textureHash))
            {
                var pixels = new PathFingerprint();
                pixels.Add((uint)texture.Width);
                pixels.Add((uint)texture.Height);
                foreach (float alpha in texture.BasePixels)
                {
                    pixels.Add(alpha);
                }

                textureHash = pixels.Value;
                textures.Add(texture, textureHash);
            }
            hash.Add(textureHash);
        }
        return hash.Value;
    }

    private static float BrushRotation(in RayTriangle triangle)
    {
        Vector3 normal = triangle.A.Normal + triangle.B.Normal + triangle.C.Normal;
        if (normal.LengthSquared() < 1e-8f)
        {
            return 0f;
        }
        Vector4 sum = triangle.A.Tangent + triangle.B.Tangent + triangle.C.Tangent;
        return PathSurface.TangentAngle(new Vector3(sum.X, sum.Y, sum.Z), Vector3.Normalize(normal));
    }

    private static void ValidateColor(Vector3 color, float limit)
    {
        if (!(color.X >= 0f && color.X <= limit && color.Y >= 0f && color.Y <= limit && color.Z >= 0f && color.Z <= limit))
        {
            throw new ArgumentOutOfRangeException(nameof(color), "Expected finite nonnegative linear RGB in the supported range.");
        }
    }

    private static bool IsFiniteNonNegative(Vector3 value) =>
        value.X >= 0f && value.Y >= 0f && value.Z >= 0f && float.IsFinite(value.X + value.Y + value.Z);
}
