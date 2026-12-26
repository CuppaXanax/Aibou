using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;

namespace Aibou.Rendering.Rays;

/// <summary>A reusable CPU snapshot of ray-traceable geometry extracted from a live render scene.</summary>
/// <remarks>
/// Instance IDs, mesh primitive indices, and material asset IDs are preserved in each triangle. Unsupported
/// instances are reported rather than silently replaced with undeformed geometry or fallback materials.
/// </remarks>
public sealed class RaySceneSnapshot
{
    private readonly record struct CachedAlphaTexture(
        uint Version,
        AibouTexture Source,
        RayAlphaTexture? AlphaTexture,
        bool IsSupported);

    private readonly Dictionary<AssetHandle<AibouTexture>, CachedAlphaTexture> _alphaTextures = new();
    private readonly Dictionary<uint, AssetHandle<AibouMaterial>> _materialHandles = new();
    private RayTriangle[] _triangles;
    private RaySceneUnsupportedInstance[] _unsupportedInstances;
    private AibouVertex[] _posedVertices = [];
    private int _triangleCount;
    private int _unsupportedCount;

    /// <summary>Initializes a reusable snapshot with optional starting capacities.</summary>
    /// <param name="triangleCapacity">Initial triangle storage capacity.</param>
    /// <param name="unsupportedCapacity">Initial unsupported-instance storage capacity.</param>
    public RaySceneSnapshot(int triangleCapacity = 0, int unsupportedCapacity = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(triangleCapacity);
        ArgumentOutOfRangeException.ThrowIfNegative(unsupportedCapacity);
        _triangles = new RayTriangle[triangleCapacity];
        _unsupportedInstances = new RaySceneUnsupportedInstance[unsupportedCapacity];
    }

    /// <summary>Gets the triangles from the latest successful extraction.</summary>
    public ReadOnlySpan<RayTriangle> Triangles => _triangles.AsSpan(0, _triangleCount);

    /// <summary>Gets the active instances omitted from the latest successful extraction.</summary>
    public ReadOnlySpan<RaySceneUnsupportedInstance> UnsupportedInstances =>
        _unsupportedInstances.AsSpan(0, _unsupportedCount);

    /// <summary>Gets the monotonically increasing extraction version.</summary>
    public ulong Version { get; private set; }

    internal AssetHandle<AibouMaterial> MaterialHandle(uint id) => _materialHandles[id];

    /// <summary>Replaces this snapshot with ray-traceable geometry from <paramref name="scene"/>.</summary>
    /// <param name="scene">The live render scene to extract.</param>
    /// <param name="content">The content manager used to resolve mesh, material, and texture assets.</param>
    /// <param name="deformationProvider">Optional provider for current-frame mesh deformation.</param>
    /// <param name="materialRegistry">Optional registry used to identify shader features unsupported by CPU rays.</param>
    public void Extract(
        RenderScene scene,
        IContentManager content,
        IDeformationProvider? deformationProvider = null,
        MaterialRegistry? materialRegistry = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(content);

        _triangleCount = 0;
        _unsupportedCount = 0;
        _materialHandles.Clear();
        try
        {
            Span<RenderInstance> instances = scene.GetInstancesSpan();
            for (int i = 0; i < instances.Length; i++)
            {
                ref readonly RenderInstance instance = ref instances[i];
                if (!instance.Active)
                {
                    continue;
                }

                if (!instance.Mesh.IsValid)
                {
                    AddUnsupported(instance.Id, instance.Material.Id, RaySceneUnsupportedReason.InvalidMeshHandle);
                    continue;
                }
                if (!content.TryGetMesh(instance.Mesh, out AibouMesh? mesh) || mesh is null)
                {
                    AddUnsupported(instance.Id, instance.Material.Id, RaySceneUnsupportedReason.MissingMesh);
                    continue;
                }
                if (!instance.Material.IsValid)
                {
                    AddUnsupported(instance.Id, instance.Material.Id, RaySceneUnsupportedReason.InvalidMaterialHandle);
                    continue;
                }
                if (!content.TryGetMaterial(instance.Material, out AibouMaterial? material) || material is null)
                {
                    AddUnsupported(instance.Id, instance.Material.Id, RaySceneUnsupportedReason.MissingMaterial);
                    continue;
                }

                RaySceneUnsupportedReason? unsupportedReason =
                    GetUnsupportedMaterialReason(instance.Material, material, content, materialRegistry);
                if (unsupportedReason.HasValue)
                {
                    AddUnsupported(instance.Id, instance.Material.Id, unsupportedReason.Value);
                    continue;
                }

                if (material.BlendMode != MaterialBlendMode.Opaque)
                {
                    AddUnsupported(instance.Id, instance.Material.Id, RaySceneUnsupportedReason.TransparentBlendMode);
                    continue;
                }
                if (material.CullMode == MaterialCullMode.Front)
                {
                    AddUnsupported(instance.Id, instance.Material.Id, RaySceneUnsupportedReason.UnsupportedCullMode);
                    continue;
                }

                RayAlphaTexture? alphaTexture = null;
                AssetHandle<AibouTexture> textureHandle = material.GetTexture(MaterialParameterNames.BaseColor);
                if (textureHandle.IsValid)
                {
                    if (!content.TryGetTexture(textureHandle, out AibouTexture? texture) || texture is null)
                    {
                        AddUnsupported(instance.Id, instance.Material.Id, RaySceneUnsupportedReason.MissingBaseColorTexture);
                        continue;
                    }

                    if (!TryGetAlphaTexture(textureHandle, texture, content, out alphaTexture))
                    {
                        AddUnsupported(instance.Id, instance.Material.Id, RaySceneUnsupportedReason.UnsupportedBaseColorTexture);
                        continue;
                    }
                }

                DeformationFrameData deformation = default;
                bool hasDeformation = false;
                if (instance.Deformation.IsValid)
                {
                    if (deformationProvider is null ||
                        !deformationProvider.TryGetDeformation(instance.Deformation, out deformation))
                    {
                        AddUnsupported(instance.Id, instance.Material.Id, RaySceneUnsupportedReason.MissingDeformation);
                        continue;
                    }

                    hasDeformation = true;
                }

                Vector4 baseColor = material.GetVector(MaterialParameterNames.BaseColor, Vector4.One);
                if (!IsUnitInterval(baseColor.W) || !IsUnitInterval(material.AlphaCutoff))
                {
                    throw new InvalidDataException("Stock ray surface alpha and alpha cutoff must be finite values in [0, 1].");
                }

                _materialHandles[instance.Material.Id] = instance.Material;
                var surface = new RaySurface(
                    instance.Material.Id,
                    baseColor.W,
                    material.AlphaCutoff,
                    material.DoubleSided || material.CullMode is null or MaterialCullMode.None,
                    alphaTexture);
                if (hasDeformation)
                {
                    EnsurePosedVertexCapacity(mesh.Vertices.Length);
                    RayGeometryPose.WritePosedVertices(mesh, in deformation, _posedVertices);
                    int count = mesh.Indices.Length / 3;
                    EnsureTriangleCapacity(checked(_triangleCount + count));
                    _triangleCount += RayGeometry.WriteTriangles(
                        mesh,
                        in instance.WorldMatrix,
                        instance.Id,
                        in surface,
                        _triangles.AsSpan(_triangleCount, count),
                        _posedVertices.AsSpan(0, mesh.Vertices.Length));
                }
                else
                {
                    int count = mesh.Indices.Length / 3;
                    EnsureTriangleCapacity(checked(_triangleCount + count));
                    _triangleCount += RayGeometry.WriteTriangles(
                        mesh,
                        in instance.WorldMatrix,
                        instance.Id,
                        in surface,
                        _triangles.AsSpan(_triangleCount, count));
                }
            }

            Version = checked(Version + 1);
        }
        catch
        {
            _triangleCount = 0;
            _unsupportedCount = 0;
            throw;
        }
    }

    private static RaySceneUnsupportedReason? GetUnsupportedMaterialReason(
        AssetHandle<AibouMaterial> handle,
        AibouMaterial material,
        IContentManager content,
        MaterialRegistry? materialRegistry)
    {
        if (materialRegistry is null)
        {
            return IsStockMaterial(material)
                ? null
                : RaySceneUnsupportedReason.CustomShader;
        }

        MaterialInstance instance;
        try
        {
            instance = materialRegistry.Resolve(handle, material, content.GetMaterialVersion(handle));
        }
        catch (InvalidDataException)
        {
            return RaySceneUnsupportedReason.CustomShader;
        }

        ShaderAsset shader = instance.Template.Shader;
        if (shader.MaxDisplacement > 0f)
        {
            return RaySceneUnsupportedReason.VertexDisplacement;
        }

        if (!IsStockShader(shader) ||
            shader.SurfacePath is not null ||
            shader.GraphAsset is not null ||
            shader.HasEvaluator ||
            shader.HasCoverage ||
            shader.HasLightEvaluator)
        {
            return RaySceneUnsupportedReason.CustomShader;
        }

        return null;
    }

    private static bool IsStockMaterial(AibouMaterial material)
    {
        if (material.ShadingModel == MaterialShadingModel.Custom ||
            material.ShaderSurfaceContractId.HasValue ||
            material.ShaderSurfaceId.HasValue)
        {
            return false;
        }

        string? template = material.ShaderTemplate;
        return string.IsNullOrWhiteSpace(template) ||
            string.Equals(template, "Aibou/Standard", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(template, "Aibou/MToon", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(template, "Aibou/Unlit", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsStockShader(ShaderAsset shader) =>
        string.Equals(shader.Name, "Aibou/Standard", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(shader.Name, "Aibou/MToon", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(shader.Name, "Aibou/Unlit", StringComparison.OrdinalIgnoreCase);

    private bool TryGetAlphaTexture(
        AssetHandle<AibouTexture> handle,
        AibouTexture texture,
        IContentManager content,
        out RayAlphaTexture? alphaTexture)
    {
        uint version = content.GetTextureVersion(handle);
        if (_alphaTextures.TryGetValue(handle, out CachedAlphaTexture cached) &&
            cached.Version == version &&
            ReferenceEquals(cached.Source, texture))
        {
            alphaTexture = cached.AlphaTexture;
            return cached.IsSupported;
        }

        bool supported = RayAlphaTexture.TryCreateFromTexture(texture, out alphaTexture);
        _alphaTextures[handle] = new CachedAlphaTexture(version, texture, alphaTexture, supported);
        return supported;
    }

    private void AddUnsupported(uint instanceId, uint materialId, RaySceneUnsupportedReason reason)
    {
        if (_unsupportedCount == _unsupportedInstances.Length)
        {
            int capacity = _unsupportedInstances.Length == 0 ? 8 : checked(_unsupportedInstances.Length * 2);
            Array.Resize(ref _unsupportedInstances, capacity);
        }

        _unsupportedInstances[_unsupportedCount++] = new RaySceneUnsupportedInstance(instanceId, materialId, reason);
    }

    private void EnsureTriangleCapacity(int required)
    {
        if (required > _triangles.Length)
        {
            int capacity = Math.Max(required, _triangles.Length == 0 ? 16 : checked(_triangles.Length * 2));
            Array.Resize(ref _triangles, capacity);
        }
    }

    private void EnsurePosedVertexCapacity(int required)
    {
        if (required > _posedVertices.Length)
        {
            Array.Resize(ref _posedVertices, required);
        }
    }

    private static bool IsUnitInterval(float value) =>
        float.IsFinite(value) && value is >= 0f and <= 1f;
}
