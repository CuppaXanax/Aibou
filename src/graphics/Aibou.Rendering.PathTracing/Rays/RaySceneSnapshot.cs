using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.VirtualGeometry;
using Aibou.RHI.Shaders.Graph;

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
    private readonly record struct InstanceRange(int Slot, bool Virtual, AibouMesh Mesh, int Start, int Count,
        Matrix4x4 World, bool Posed);
    private readonly List<InstanceRange> _ranges = [];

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

    internal bool TryGetMaterialHandle(uint id, out AssetHandle<AibouMaterial> handle) =>
        _materialHandles.TryGetValue(id, out handle);

    /// <summary>Gets the included instances whose shading or deformation is approximated.</summary>
    internal int ApproximateInstances { get; private set; }

    /// <summary>Gets the included virtual instances traced at reduced detail to respect the triangle budget.</summary>
    internal int CoarseVirtualGeometry { get; private set; }

    /// <summary>Replaces this snapshot with ray-traceable geometry from <paramref name="scene"/>.</summary>
    /// <param name="scene">The live render scene to extract.</param>
    /// <param name="content">The content manager used to resolve mesh, material, and texture assets.</param>
    /// <param name="deformationProvider">Optional provider for current-frame mesh deformation.</param>
    /// <param name="materialRegistry">Optional registry used to identify shader features unsupported by CPU rays.</param>
    public void Extract(
        RenderScene scene,
        IContentManager content,
        IDeformationProvider? deformationProvider = null,
        MaterialRegistry? materialRegistry = null) =>
        Extract(scene, content, deformationProvider, materialRegistry, approximate: false);

    /// <summary>Replaces this snapshot, optionally including instances that rays can only approximate.</summary>
    /// <remarks>
    /// An approximating extraction keeps custom, displaced and rest-pose instances as flagged stock surfaces so they
    /// still occlude and bounce light, and keeps alpha-blended surfaces as partial coverage.
    /// </remarks>
    internal void Extract(
        RenderScene scene,
        IContentManager content,
        IDeformationProvider? deformationProvider,
        MaterialRegistry? materialRegistry,
        bool approximate)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(content);

        _triangleCount = 0;
        _unsupportedCount = 0;
        ApproximateInstances = 0;
        CoarseVirtualGeometry = 0;
        _materialHandles.Clear();
        _ranges.Clear();
        try
        {
            Span<RenderInstance> instances = scene.GetInstancesSpan();
            for (int i = 0; i < instances.Length; i++)
            {
                ref readonly RenderInstance instance = ref instances[i];
                if (!instance.Active || instance.DrawDomain != default)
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

                AddInstance(i, false, instance.Id, mesh, instance.Material, in instance.WorldMatrix, instance.Deformation,
                    content, deformationProvider, materialRegistry, approximate, instance.LightLinkMask);
            }

            Span<VirtualGeometrySceneInstance> virtualInstances = scene.GetVirtualGeometryInstancesSpan();
            for (int i = 0; i < virtualInstances.Length; i++)
            {
                ref readonly VirtualGeometrySceneInstance instance = ref virtualInstances[i];
                if (!instance.Active)
                {
                    continue;
                }

                VirtualGeometryRayProxy proxy = VirtualGeometryRayProxy.For(instance.Mesh);
                if (AddInstance(i, true, VirtualInstanceId(instance.Id), proxy.Mesh, instance.Material, in instance.WorldMatrix,
                        instance.Deformation, content, deformationProvider, materialRegistry, approximate, instance.LightLinkMask) &&
                    !proxy.IsLeafCut)
                {
                    CoarseVirtualGeometry++;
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

    /// <summary>Maps a virtual-geometry instance to a ray instance ID, counting down from the top of the range.</summary>
    internal static uint VirtualInstanceId(uint id) => uint.MaxValue - id;

    private bool AddInstance(
        int slot,
        bool isVirtual,
        uint id,
        AibouMesh mesh,
        AssetHandle<AibouMaterial> materialHandle,
        in Matrix4x4 world,
        DeformationHandle deformationHandle,
        IContentManager content,
        IDeformationProvider? deformationProvider,
        MaterialRegistry? materialRegistry,
        bool approximate,
        ushort lightLinkMask)
    {
        if (!materialHandle.IsValid)
        {
            AddUnsupported(id, materialHandle.Id, RaySceneUnsupportedReason.InvalidMaterialHandle);
            return false;
        }
        if (!content.TryGetMaterial(materialHandle, out AibouMaterial? material) || material is null)
        {
            AddUnsupported(id, materialHandle.Id, RaySceneUnsupportedReason.MissingMaterial);
            return false;
        }

        bool approximateSurface = false;
        RaySceneUnsupportedReason? unsupportedReason =
            GetUnsupportedMaterialReason(materialHandle, material, content, materialRegistry);
        if (unsupportedReason.HasValue)
        {
            if (!approximate)
            {
                AddUnsupported(id, materialHandle.Id, unsupportedReason.Value);
                return false;
            }
            approximateSurface = true;
        }

        if (material.BlendMode != MaterialBlendMode.Opaque &&
            !(approximate && material.BlendMode == MaterialBlendMode.AlphaBlend))
        {
            AddUnsupported(id, materialHandle.Id, RaySceneUnsupportedReason.TransparentBlendMode);
            return false;
        }
        if (material.CullMode == MaterialCullMode.Front)
        {
            AddUnsupported(id, materialHandle.Id, RaySceneUnsupportedReason.UnsupportedCullMode);
            return false;
        }

        RayAlphaTexture? alphaTexture = null;
        AssetHandle<AibouTexture> textureHandle = material.GetTexture(MaterialParameterNames.BaseColor);
        if (textureHandle.IsValid)
        {
            // Raster binds white in place of a missing texture, so an approximating extraction does too.
            if (!content.TryGetTexture(textureHandle, out AibouTexture? texture) || texture is null)
            {
                if (!approximate)
                {
                    AddUnsupported(id, materialHandle.Id, RaySceneUnsupportedReason.MissingBaseColorTexture);
                    return false;
                }
                approximateSurface = true;
            }
            else if (!TryGetAlphaTexture(textureHandle, texture, content, out alphaTexture) && !approximate)
            {
                AddUnsupported(id, materialHandle.Id, RaySceneUnsupportedReason.UnsupportedBaseColorTexture);
                return false;
            }
        }

        DeformationFrameData deformation = default;
        bool hasDeformation = false;
        if (deformationHandle.IsValid)
        {
            hasDeformation = deformationProvider is not null &&
                deformationProvider.TryGetDeformation(deformationHandle, out deformation);
            if (!hasDeformation && !approximate)
            {
                AddUnsupported(id, materialHandle.Id, RaySceneUnsupportedReason.MissingDeformation);
                return false;
            }
            approximateSurface |= !hasDeformation;
        }

        Vector4 baseColor = material.GetVector(MaterialParameterNames.BaseColor, Vector4.One);
        if (!IsUnitInterval(baseColor.W) || !IsUnitInterval(material.AlphaCutoff))
        {
            throw new InvalidDataException("Stock ray surface alpha and alpha cutoff must be finite values in [0, 1].");
        }

        _materialHandles[materialHandle.Id] = materialHandle;
        var surface = new RaySurface(
            materialHandle.Id,
            baseColor.W,
            material.AlphaCutoff,
            material.DoubleSided || material.CullMode is null or MaterialCullMode.None,
            alphaTexture)
        {
            Blended = material.BlendMode == MaterialBlendMode.AlphaBlend,
            Approximate = approximateSurface,
            LightLinkMask = lightLinkMask
        };
        ReadOnlySpan<AibouVertex> posed = default;
        if (hasDeformation)
        {
            EnsurePosedVertexCapacity(mesh.Vertices.Length);
            RayGeometryPose.WritePosedVertices(mesh, in deformation, _posedVertices);
            posed = _posedVertices.AsSpan(0, mesh.Vertices.Length);
        }

        int count = RayGeometry.TriangleCount(mesh);
        if (approximate && count > 0)
        {
            _ranges.Add(new InstanceRange(slot, isVirtual, mesh, _triangleCount, count, world, hasDeformation));
        }
        EnsureTriangleCapacity(checked(_triangleCount + count));
        _triangleCount += RayGeometry.WriteTriangles(
            mesh, in world, id, in surface, _triangles.AsSpan(_triangleCount, count), posed);
        ApproximateInstances += approximateSurface ? 1 : 0;
        return true;
    }

    // Only used while the bound scene's structural version and assets are unchanged.
    internal bool TryRefit(RenderScene scene, IDeformationProvider? provider)
    {
        var regular = scene.GetInstancesSpan();
        var virtuals = scene.GetVirtualGeometryInstancesSpan();
        for (int i = 0; i < _ranges.Count; i++)
        {
            InstanceRange range = _ranges[i];
            Matrix4x4 world = range.Virtual ? virtuals[range.Slot].WorldMatrix : regular[range.Slot].WorldMatrix;
            DeformationHandle handle = range.Virtual ? virtuals[range.Slot].Deformation : regular[range.Slot].Deformation;
            if (!handle.IsValid && world == range.World)
            {
                continue;
            }
            ReadOnlySpan<AibouVertex> vertices = default;
            if (handle.IsValid)
            {
                if (!range.Posed || provider is null || !provider.TryGetDeformation(handle, out var pose))
                {
                    return false;
                }
                RayGeometryPose.WritePosedVertices(range.Mesh, in pose, _posedVertices);
                vertices = _posedVertices.AsSpan(0, range.Mesh.Vertices.Length);
            }
            RayTriangle first = _triangles[range.Start];
            RayGeometry.WriteTriangles(range.Mesh, world, first.InstanceId, first.Surface,
                _triangles.AsSpan(range.Start, range.Count), vertices);
            _ranges[i] = range with { World = world };
        }
        Version++;
        return true;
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
            shader.GraphAsset is not null ||
            shader.HasEvaluator ||
            shader.HasCoverage ||
            shader.HasLightEvaluator || shader.HasSurfaceLighting)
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

    private static class StockGraphs
    {
        internal static readonly Dictionary<string, ulong> Hashes = new(StringComparer.OrdinalIgnoreCase)
        {
            [ShaderLibrary.StandardTemplateName] = BuiltInShaderGraphs.StandardPbr().ContentHash,
            [ShaderLibrary.MToonTemplateName] = BuiltInShaderGraphs.MToon().ContentHash,
            [ShaderLibrary.UnlitTemplateName] = BuiltInShaderGraphs.Unlit().ContentHash
        };
    }

    // Stock graphs also have generated surface paths. A name alone cannot distinguish a hot-reloaded replacement.
    internal static bool IsStockShader(ShaderAsset shader) =>
        StockGraphs.Hashes.TryGetValue(shader.Name, out ulong hash) &&
        (shader.Graph is { } graph ? graph.ContentHash == hash : shader.SurfacePath is null);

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
