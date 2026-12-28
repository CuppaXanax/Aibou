using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Shaders;

namespace Aibou.Rendering.Dynamic;

/// <summary>One view's dynamic lighting, world-space probe cache and screen history. Output is scene-linear RGB.</summary>
public sealed class DynamicLightingRenderer : IDisposable, IDynamicLightingState
{
    private const int GlossyRaySamples = 4;
    private readonly int _lightSamples;
    private readonly RadianceProbeCache _probes;
    private readonly HybridReflections _reflections;
    private DynamicHistory? _history;
    private PathScene? _scene;
    private PointLight[] _points = [];
    private SpotLight[] _spots = [];
    private DynamicSurface[] _surfaces = [];
    private DirectionalLight? _sunLight;
    private Vector3[] _pixels = [];
    private Vector3[] _indirect = [];
    private Vector3[] _shaded = [];
    private RayHit[] _hits = [];
    private Vector4[] _packed = [];
    private GiSpatialTemporalDenoiser? _denoiser;
    private ulong _gpuResidentBytes;
    private DynamicWorld? _world;
    private Vector3 _snapshotOffset;
    private ulong _revision;
    private ulong _geometryRevision;
    private ulong _historyRevision;
    private ulong _boundTransformVersion;
    private RayTriangle[] _previousTriangles = [];
    private bool _hasPreviousPose;
    private int _geometryRefits;
    private int _gpuRefits;
    private uint _gpuHistoryFrames;
    private ulong _frame;
    private bool _gpuHistoryAvailable;
    private readonly int _historyFrames;
    private RenderScene? _boundScene;
    private IContentManager? _boundContent;
    private IDeformationProvider? _boundDeformationProvider;
    private RaySceneSnapshot? _boundSnapshot;
    private Vector3 _boundEnvironment;
    private ulong _boundSceneVersion = ulong.MaxValue;
    private ulong _boundDeformationFingerprint;
    private bool _hasBoundSunLight;
    private DirectionalLight _boundSunLight;
    private PointLight[] _boundPoints = [];
    private SpotLight[] _boundSpots = [];
    private AreaLight[] _boundAreaLights = [];
    private int _animatedTriangleCount;
    private int _unsupportedInstanceCount;
    private int _approximateInstanceCount;
    private int _coarseVirtualGeometryCount;
    private ulong _boundContentFingerprint;
    private readonly HashSet<string> _fallbacks = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reportedFallbacks = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>Allocates reusable ray, lighting and reconstruction storage for one view.</summary>
    public DynamicLightingRenderer(int width, int height, int lightSamples = 8, int probeRays = 16,
        int probeCapacity = 4096, float probeSpacing = 0.2f, int historyFrames = 8)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lightSamples);
        Width = width;
        Height = height;
        _lightSamples = lightSamples;
        _probes = new RadianceProbeCache(probeCapacity, probeSpacing, probeRays);
        _reflections = new HybridReflections(width, height);
        _historyFrames = historyFrames;
    }

    private void EnsureCpuOracleBuffers()
    {
        if (_pixels.Length != checked(Width * Height))
        {
            int count = checked(Width * Height);
            _pixels = new Vector3[count];
            _indirect = new Vector3[count];
            _shaded = new Vector3[count];
            _hits = new RayHit[count];
            _packed = new Vector4[checked(count * 2)];
            _history = new DynamicHistory(Width, Height, _historyFrames);
            _denoiser = new GiSpatialTemporalDenoiser(Width, Height);
        }
    }

    /// <summary>Lighting grid width in pixels.</summary>
    public int Width { get; }
    /// <summary>Lighting grid height in pixels.</summary>
    public int Height { get; }
    /// <summary>Resolved scene-linear RGB, top row first. Overwritten on the next render.</summary>
    public ReadOnlySpan<Vector3> Pixels => _pixels;
    /// <summary>Diffuse probe contribution before reflection, transmission and screen history.</summary>
    public ReadOnlySpan<Vector3> Indirect => _indirect;
    /// <summary>Probes created or refined last frame.</summary>
    public int ProbeUpdates { get; private set; }
    /// <summary>Visible surface probe reuses last frame, including refinements.</summary>
    public int ProbeHits { get; private set; }
    /// <summary>Valid CPU-path reprojections last frame; query <see cref="HistoryAcceptanceCountAvailable"/> on GPU.</summary>
    public int HistoryAccepted => _history?.Accepted ?? 0;
    /// <summary>Whether <see cref="HistoryAccepted"/> is measured for the active CPU history path.</summary>
    public bool HistoryAcceptanceCountAvailable => _history is not null;
    /// <summary>Whether the GPU path has a completed frame available for temporal reprojection.</summary>
    public bool GpuHistoryAvailable => _gpuHistoryAvailable;
    /// <summary>
    /// Gets bytes in dynamic-lighting buffers and history textures created by the GPU path.
    /// Driver-managed acceleration-structure allocations and backend allocator overhead are excluded.
    /// </summary>
    public ulong GpuResidentBytes => _gpuResidentBytes;
    /// <summary>Surface pixels without a valid CPU-path reprojection last frame.</summary>
    public int HistoryRejected => _history?.Rejected ?? 0;
    /// <summary>Reflections resolved from the current screen last frame.</summary>
    public int ScreenHits => _reflections.ScreenHits;
    /// <summary>Non-planar reflections resolved by scene traversal last frame.</summary>
    public int TracedHits => _reflections.TracedHits;
    /// <summary>Planar rays that intersected scene geometry last frame.</summary>
    public int PlanarHits => _reflections.PlanarHits;
    /// <summary>Reflections that fell back to the environment last frame.</summary>
    public int ReflectionMisses => _reflections.Misses;
    internal ReadOnlySpan<Vector4> Packed => _packed;
    internal PathScene? CurrentScene => _scene;
    internal ulong SceneRevision => _revision;
    internal ulong GeometryRevision => _geometryRevision;
    internal ulong HistoryRevision => _historyRevision;
    internal void ReportGpuRefit() => _gpuRefits++;
    internal void ReportHistoryFrames(uint count) => _gpuHistoryFrames = count;
    internal ReadOnlySpan<PointLight> PointLights => _points;
    internal ReadOnlySpan<SpotLight> SpotLights => _spots;
    internal DirectionalLight? SunLight => _sunLight;
    internal int AnimatedTriangleCount => _animatedTriangleCount;
    internal int UnsupportedInstanceCount => _unsupportedInstanceCount;
    internal Vector3 SnapshotOffset => _snapshotOffset;
    internal void ReportGpuHistoryAvailable(bool available) => _gpuHistoryAvailable = available;
    internal void ReportGpuResidentBytes(ulong bytes) => _gpuResidentBytes = bytes;
    /// <summary>Publishes a new geometry/light revision. Call on edits, not on camera motion.</summary>
    public void SetScene(PathScene scene, PointLight[]? points = null, SpotLight[]? spots = null,
        DynamicSurface[]? surfaces = null)
    {
        SetScene(scene, points, spots, surfaces, sunLight: null);
    }

    /// <summary>Publishes a new geometry/light revision including an optional directional sun light.</summary>
    public void SetScene(PathScene scene, PointLight[]? points, SpotLight[]? spots,
        DynamicSurface[]? surfaces, DirectionalLight? sunLight)
    {
        _boundScene = null;
        _boundContent = null;
        _boundDeformationProvider = null;
        _fallbacks.Clear();
        _approximateInstanceCount = _coarseVirtualGeometryCount = 0;
        SetSceneCore(scene, points, spots, surfaces, sunLight);
    }

    /// <summary>Binds dynamic transport to stock geometry and lights in a live render scene.</summary>
    /// <remarks>Only scene changes trigger CPU snapshot extraction; transport and acceleration remain GPU-resident.</remarks>
    public void BindScene(RenderScene scene, IContentManager content, Vector3 environment = default)
    {
        BindScene(scene, content, environment, deformationProvider: null);
    }

    /// <summary>Binds dynamic transport to stock and animated geometry, sun, and local lights in a live render scene.</summary>
    public void BindScene(
        RenderScene scene,
        IContentManager content,
        Vector3 environment,
        IDeformationProvider? deformationProvider)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(content);
        _boundScene = scene;
        _boundContent = content;
        _boundDeformationProvider = deformationProvider;
        _boundEnvironment = environment;
        _boundSceneVersion = ulong.MaxValue;
        _boundDeformationFingerprint = 0;
        _hasBoundSunLight = false;
        RefreshBoundScene(deformationProvider);
    }

    internal void RefreshBoundScene(
        IDeformationProvider? fallbackDeformationProvider = null,
        MaterialRegistry? materials = null)
    {
        if (_boundScene is not { } scene || _boundContent is not { } content)
        {
            return;
        }

        IDeformationProvider? deformationProvider = _boundDeformationProvider ?? fallbackDeformationProvider;
        ulong deformationFingerprint = ComputeDeformationFingerprint(scene, deformationProvider);
        ReadOnlySpan<PointLight> points = scene.PointLights.AsSpan(0, scene.PointLightCount);
        ReadOnlySpan<SpotLight> spots = scene.SpotLights.AsSpan(0, scene.SpotLightCount);
        ReadOnlySpan<AreaLight> areaLights = scene.AreaLights.AsSpan(0, scene.AreaLightCount);
        DirectionalLight sunLight = scene.SunLight;
        bool rebuild = _boundSceneVersion == ulong.MaxValue ||
            scene.SceneVersion - _boundSceneVersion != scene.TransformVersion - _boundTransformVersion ||
            !AreaLightsEqual(_boundAreaLights, areaLights) ||
            (CurrentScene is { } current && ComputeContentFingerprint(content, current) != _boundContentFingerprint);
        bool geometryChanged = rebuild || _boundSceneVersion != scene.SceneVersion ||
            deformationFingerprint != _boundDeformationFingerprint;
        bool sunChanged = !_hasBoundSunLight || !SunLightEquals(_boundSunLight, sunLight);
        bool lightsChanged = sunChanged ||
            !PointLightsEqual(_boundPoints, points) ||
            !SpotLightsEqual(_boundSpots, spots);
        if (!geometryChanged && !lightsChanged)
        {
            return;
        }

        DynamicLightSampler.ValidateLights(points, spots);
        DynamicLightSampler.ValidateSunLight(sunLight);
        PathScene? pathScene = CurrentScene;
        bool movingLightsOnly = lightsChanged && !sunChanged &&
            PointLightsEqual(_boundPoints, points, ignorePosition: true) &&
            SpotLightsEqual(_boundSpots, spots, ignorePosition: true);
        if (geometryChanged && !rebuild && (!lightsChanged || movingLightsOnly) && _snapshotOffset == Vector3.Zero &&
            pathScene is not null && _boundSnapshot is not null && _boundSnapshot.TryRefit(scene, deformationProvider))
        {
            if (_world is not null && !_hasPreviousPose)
            {
                if (_previousTriangles.Length != pathScene.Triangles.Length)
                {
                    _previousTriangles = new RayTriangle[pathScene.Triangles.Length];
                }
                pathScene.Triangles.CopyTo(_previousTriangles);
                _hasPreviousPose = true;
            }
            pathScene.RefitBoundGeometry(_boundSnapshot.Triangles);
            _world?.Rays.Refit(pathScene.Triangles);
            if (movingLightsOnly)
            {
                points.CopyTo(_boundPoints);
                spots.CopyTo(_boundSpots);
                points.CopyTo(_points);
                spots.CopyTo(_spots);
                _world?.Lights.MoveLights(points, spots);
            }
            _boundSceneVersion = scene.SceneVersion;
            _boundTransformVersion = scene.TransformVersion;
            _boundDeformationFingerprint = deformationFingerprint;
            _geometryRevision++;
            _geometryRefits++;
            _revision++;
            return;
        }
        if (geometryChanged)
        {
            _boundSnapshot ??= new RaySceneSnapshot();
            _boundSnapshot.Extract(scene, content, deformationProvider, materials, approximate: true);
            _unsupportedInstanceCount = _boundSnapshot.UnsupportedInstances.Length;
            _animatedTriangleCount = CountAnimatedTriangles(scene, content, deformationProvider);
            _approximateInstanceCount = _boundSnapshot.ApproximateInstances;
            _coarseVirtualGeometryCount = _boundSnapshot.CoarseVirtualGeometry;
            _fallbacks.Clear();
            pathScene = PathSceneFactory.FromSnapshot(_boundSnapshot, content, areaLights, _boundEnvironment, _fallbacks);
            ReportFallbacks();
            _boundAreaLights = CopyToReusable(areaLights, _boundAreaLights);
            _boundSceneVersion = scene.SceneVersion;
            _boundTransformVersion = scene.TransformVersion;
            _boundDeformationFingerprint = deformationFingerprint;
            _boundContentFingerprint = ComputeContentFingerprint(content, pathScene);
        }
        else if (pathScene is null)
        {
            throw new InvalidOperationException("A bound RenderScene must be extracted before dynamic lighting can render.");
        }

        _boundPoints = CopyToReusable(points, _boundPoints);
        _boundSpots = CopyToReusable(spots, _boundSpots);
        _boundSunLight = sunLight;
        _hasBoundSunLight = true;
        SetSceneCore(pathScene!, _boundPoints, _boundSpots, surfaces: null, sunLight);
    }

    private void ReportFallbacks()
    {
        foreach (string fallback in _fallbacks)
        {
            if (_reportedFallbacks.Add(fallback))
            {
                System.Diagnostics.Trace.TraceWarning("Dynamic lighting fallback: {0}", fallback);
            }
        }
    }

    private ulong ComputeContentFingerprint(IContentManager content, PathScene scene)
    {
        var hash = new PathFingerprint();
        if (_boundScene is not null)
        {
            foreach (ref readonly var instance in _boundScene.GetInstancesSpan())
            {
                if (instance.Active && instance.Mesh.IsValid)
                {
                    hash.Add(content.GetMeshVersion(instance.Mesh));
                }
            }
        }
        foreach (ref readonly PathMaterialEntry entry in scene.MaterialEntries)
        {
            PathMaterial material = entry.Material;
            if (_boundSnapshot?.TryGetMaterialHandle(material.MaterialId, out AssetHandle<AibouMaterial> handle) == true)
            {
                hash.Add(content.GetMaterialVersion(handle));
            }
            Add(material.BaseTexture);
            Add(material.NormalTexture);
            Add(material.MetalRoughTexture);
            Add(material.EmissiveTexture);
        }
        return hash.Value;

        void Add(PathTexture? texture)
        {
            if (texture is not null)
            {
                hash.Add(content.GetTextureVersion(texture.Handle));
            }
        }
    }

    private static bool SunLightEquals(in DirectionalLight left, in DirectionalLight right) =>
        left.Direction == right.Direction &&
        left.Color == right.Color &&
        left.Intensity == right.Intensity &&
        left.PhotometryMode == right.PhotometryMode &&
        left.ColorTemperatureKelvin == right.ColorTemperatureKelvin &&
        left.CastsShadows == right.CastsShadows;

    private static ulong ComputeDeformationFingerprint(
        RenderScene scene,
        IDeformationProvider? provider)
    {
        ulong hash = 14695981039346656037ul;
        if (provider is null)
        {
            return hash;
        }
        foreach (ref readonly var instance in scene.GetInstancesSpan())
        {
            if (instance.Active && instance.Deformation.IsValid)
            {
                Add(instance.Id, instance.Deformation);
            }
        }
        foreach (ref readonly var instance in scene.GetVirtualGeometryInstancesSpan())
        {
            if (instance.Active && instance.Deformation.IsValid)
            {
                Add(RaySceneSnapshot.VirtualInstanceId(instance.Id), instance.Deformation);
            }
        }
        return hash;

        void Add(uint id, DeformationHandle handle)
        {
            if (!provider.TryGetDeformation(handle, out DeformationFrameData data))
            {
                return;
            }
            hash = (hash ^ id) * 1099511628211ul;
            hash = (hash ^ data.PoseVersion) * 1099511628211ul;
            hash = (hash ^ (uint)data.CurrentBoneMatrices.Length) * 1099511628211ul;
            hash = (hash ^ (uint)data.CurrentMorphWeights.Length) * 1099511628211ul;
            ReadOnlySpan<float> boneFloats = MemoryMarshal.Cast<Matrix4x4, float>(data.CurrentBoneMatrices);
            for (int f = 0; f < boneFloats.Length; f++)
            {
                hash = (hash ^ BitConverter.SingleToUInt32Bits(boneFloats[f])) * 1099511628211ul;
            }
            ReadOnlySpan<float> morphs = data.CurrentMorphWeights;
            for (int m = 0; m < morphs.Length; m++)
            {
                hash = (hash ^ BitConverter.SingleToUInt32Bits(morphs[m])) * 1099511628211ul;
            }
        }
    }

    private static int CountAnimatedTriangles(
        RenderScene scene,
        IContentManager content,
        IDeformationProvider? provider)
    {
        if (provider is null)
        {
            return 0;
        }

        int total = 0;
        Span<RenderInstance> instances = scene.GetInstancesSpan();
        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly RenderInstance instance = ref instances[i];
            if (!instance.Active || !instance.Deformation.IsValid || !instance.Mesh.IsValid)
            {
                continue;
            }

            if (provider.TryGetDeformation(instance.Deformation, out _) &&
                content.TryGetMesh(instance.Mesh, out var mesh) && mesh is not null)
            {
                total += mesh.Indices.Length / 3;
            }
        }

        return total;
    }

    private static T[] CopyToReusable<T>(ReadOnlySpan<T> source, T[] destination)
    {
        if (destination.Length != source.Length)
        {
            destination = new T[source.Length];
        }

        source.CopyTo(destination);
        return destination;
    }

    private static bool PointLightsEqual(ReadOnlySpan<PointLight> left, ReadOnlySpan<PointLight> right, bool ignorePosition = false)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (int i = 0; i < left.Length; i++)
        {
            ref readonly PointLight a = ref left[i];
            ref readonly PointLight b = ref right[i];
            if ((!ignorePosition && a.Position != b.Position) || a.Range != b.Range || a.Color != b.Color ||
                a.Intensity != b.Intensity || a.PhotometryMode != b.PhotometryMode ||
                a.ColorTemperatureKelvin != b.ColorTemperatureKelvin ||
                a.SourceRadiusMeters != b.SourceRadiusMeters ||
                a.UseRangeAttenuation != b.UseRangeAttenuation || a.CastShadows != b.CastShadows ||
                a.ShadowBias != b.ShadowBias || a.LightLinkMask != b.LightLinkMask ||
                !ReferenceEquals(a.IesProfile, b.IesProfile))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SpotLightsEqual(ReadOnlySpan<SpotLight> left, ReadOnlySpan<SpotLight> right, bool ignorePosition = false)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (int i = 0; i < left.Length; i++)
        {
            ref readonly SpotLight a = ref left[i];
            ref readonly SpotLight b = ref right[i];
            if ((!ignorePosition && a.Position != b.Position) || a.Range != b.Range || a.Direction != b.Direction ||
                a.InnerCosAngle != b.InnerCosAngle || a.Color != b.Color || a.Intensity != b.Intensity ||
                a.PhotometryMode != b.PhotometryMode || a.ColorTemperatureKelvin != b.ColorTemperatureKelvin ||
                a.SourceRadiusMeters != b.SourceRadiusMeters || a.UseRangeAttenuation != b.UseRangeAttenuation ||
                a.OuterCosAngle != b.OuterCosAngle || a.CastShadows != b.CastShadows ||
                a.ShadowBias != b.ShadowBias || a.LightLinkMask != b.LightLinkMask ||
                !ReferenceEquals(a.Cookie, b.Cookie) || !ReferenceEquals(a.IesProfile, b.IesProfile))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreaLightsEqual(ReadOnlySpan<AreaLight> left, ReadOnlySpan<AreaLight> right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (int i = 0; i < left.Length; i++)
        {
            ref readonly AreaLight a = ref left[i];
            ref readonly AreaLight b = ref right[i];
            if (a.Position != b.Position || a.Orientation != b.Orientation || a.Shape != b.Shape ||
                a.WidthMeters != b.WidthMeters || a.HeightMeters != b.HeightMeters ||
                a.RadiusMeters != b.RadiusMeters || a.LengthMeters != b.LengthMeters ||
                a.RadianceNits != b.RadianceNits || a.Range != b.Range || a.Color != b.Color ||
                a.ColorTemperatureKelvin != b.ColorTemperatureKelvin || a.TwoSided != b.TwoSided ||
                a.MinimumDistanceMeters != b.MinimumDistanceMeters || a.SampleCount != b.SampleCount ||
                a.LightLinkMask != b.LightLinkMask)
            {
                return false;
            }
        }

        return true;
    }

    private void SetSceneCore(
        PathScene scene,
        PointLight[]? points,
        SpotLight[]? spots,
        DynamicSurface[]? surfaces,
        DirectionalLight? sunLight)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(scene);
        DynamicWorld.ValidateSurfaces(surfaces ?? []);
        DynamicLightSampler.ValidateLights(points ?? [], spots ?? []);
        if (sunLight is { } sun)
        {
            DynamicLightSampler.ValidateSunLight(sun);
        }
        bool geometryChanged = _scene is null || _scene.Fingerprint != scene.Fingerprint;
        _world?.Dispose();
        _world = null;
        _scene = scene;
        _points = CopyToReusable(points ?? [], _points);
        _spots = CopyToReusable(spots ?? [], _spots);
        _surfaces = CopyToReusable(surfaces ?? [], _surfaces);
        _sunLight = sunLight;
        _revision++;
        _historyRevision++;
        _hasPreviousPose = false;
        _gpuHistoryFrames = 0;
        _gpuHistoryAvailable = false;
        if (geometryChanged)
        {
            _snapshotOffset = Vector3.Zero;
            _geometryRevision++;
        }
    }

    private DynamicWorld EnsureCpuWorld()
    {
        if (_world is not null)
        {
            return _world;
        }

        PathScene scene = _scene ??
            throw new InvalidOperationException("SetScene is required before rendering dynamic lighting.");
        _world = new DynamicWorld(scene, _points, _spots, _surfaces, _sunLight);
        return _world;
    }

    // Keep the immutable ray scene and its probes in the coordinates used at extraction.
    /// <inheritdoc />
    public void ShiftOrigin(Vector3 localShiftDelta) => _snapshotOffset -= localShiftDelta;

    /// <summary>Traces a pinhole view. A cut discards screen history without flushing world probes.</summary>
    public void Render(CameraState camera, bool cut = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        DynamicWorld world = EnsureCpuWorld();
        EnsureCpuOracleBuffers();
        camera.ShiftOrigin(_snapshotOffset);
        camera.ViewportWidth = (uint)Width;
        camera.ViewportHeight = (uint)Height;
        var rays = new PathCamera(camera).Prepare(Width, Height);
        Vector3 forward = Vector3.Normalize(camera.Target - camera.Position);
        int priorHits = _probes.Hits;
        int priorUpdates = _probes.Updates;
        _probes.BeginFrame(_historyRevision, ++_frame, camera.Position);
        DynamicHistory history = _history!;
        history.BeginFrame(camera, _historyRevision, cut);
        GiSpatialTemporalDenoiser denoiser = _denoiser!;
        denoiser.ClearGuideBuffers();
        _reflections.BeginFrame(camera);
        uint frameSeed = unchecked((uint)_frame * 0x9E3779B9u);
        for (int i = 0; i < _hits.Length; i++)
        {
            var ray = rays.Generate(i % Width, i / Width, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f);
            if (!world.Rays.TraceOpaque(ray, out RayHit hit))
            {
                _hits[i] = default;
                _shaded[i] = _pixels[i] = world.Scene.Environment;
                _indirect[i] = default;
                _packed[2 * i] = _packed[2 * i + 1] = default;
                continue;
            }
            _hits[i] = hit;
            PathMaterial material = world.Material(hit);
            DynamicSurface surface = world.Surface(hit.MaterialId);
            _indirect[i] = material.Metallic == 1f ? Vector3.Zero : _probes.Gather(world, hit);
            _shaded[i] = material.Emission + _indirect[i] + world.Lights.Direct(world.Rays, hit,
                -ray.Direction, frameSeed ^ (uint)i, _lightSamples, ReflectionWeight(surface, material));
        }

        // Screen reflections must see a complete, immutable first pass, never the previous scanline's reflections.
        for (int i = 0; i < _hits.Length; i++)
        {
            ref readonly RayHit hit = ref _hits[i];
            if (hit.Distance <= 0f)
            {
                continue;
            }
            Vector3 view = camera.ProjectionType == CameraProjectionType.Orthographic
                ? -forward : Vector3.Normalize(camera.Position - hit.Position);
            DynamicSurface surface = world.Surface(hit.MaterialId);
            PathMaterial material = world.Material(hit);
            Vector3 color = _shaded[i];
            uint seed = frameSeed ^ (uint)i ^ 0xA511E9B3u;
            bool transparent = surface.Opacity < 1f;
            float gloss = ReflectionWeight(surface, material);
            float reactivity = 0f;
            if (transparent)
            {
                color = DynamicTransmission.Resolve(world, hit, view, color, seed, 8);
                reactivity = 1f;
            }
            else if (gloss > 0f)
            {
                Vector3 albedo = material.BaseColor * new Vector3(hit.Color.X, hit.Color.Y, hit.Color.Z);
                Vector3 orientedNormal = Vector3.Dot(hit.Normal, view) >= 0f ? hit.Normal : -hit.Normal;
                Float3 normal = new(orientedNormal.X, orientedNormal.Y, orientedNormal.Z);
                Float3 viewDirection = new(view.X, view.Y, view.Z);
                Float3 baseColor = new(albedo.X, albedo.Y, albedo.Z);
                Vector3 reflected = Vector3.Zero;
                for (int sample = 0; sample < GlossyRaySamples; sample++)
                {
                    // Keep rough-lobe samples stable across static frames so history averages lighting noise.
                    uint reflectionSeed = PathRandom.Mix(
                        unchecked((uint)i * 0x9e3779b9u) ^
                        unchecked((uint)_revision * 0x85ebca6bu) ^
                        0x68bc21ebu ^
                        unchecked((uint)sample * 0xc2b2ae35u));
                    Float3 sampledDirection = PathBsdf.Sample(
                        normal,
                        viewDirection,
                        baseColor,
                        material.Metallic,
                        material.Roughness,
                        PathRandom.Value(reflectionSeed, 0u),
                        PathRandom.Value(reflectionSeed, 1u),
                        PathRandom.Value(reflectionSeed, 2u));
                    Vector3 direction = new(sampledDirection.x, sampledDirection.y, sampledDirection.z);
                    float cosine = Vector3.Dot(orientedNormal, direction);
                    Float4 bsdf = PathBsdf.Evaluate(
                        normal, viewDirection, sampledDirection,
                        baseColor, material.Metallic, material.Roughness);
                    if (bsdf.w <= 1e-8f || cosine <= 0f)
                    {
                        continue;
                    }

                    Vector3 bsdfWeight = new Vector3(bsdf.x, bsdf.y, bsdf.z) * (cosine / bsdf.w);
                    Vector3 incident = _reflections.Sample(
                        world, hit, view, direction, _hits, _shaded, reflectionSeed, surface.Planar);
                    reflected += incident * bsdfWeight;
                }

                color += reflected / GlossyRaySamples;
                reactivity = Math.Clamp(material.Roughness * 0.2f + 0.05f, 0f, 0.25f);
            }

            Vector3 previousPosition = hit.Position;
            if (_hasPreviousPose)
            {
                ref readonly var prior = ref _previousTriangles[world.Scene.IndexOf(hit.InstanceId, hit.PrimitiveIndex)];
                Vector2 uv = hit.Barycentrics;
                previousPosition = prior.A.Position * (1f - uv.X - uv.Y) + prior.B.Position * uv.X + prior.C.Position * uv.Y;
                reactivity = Math.Max(reactivity, 0.25f);
            }
            _pixels[i] = history.Resolve(i, hit, color, reactivity, previousPosition);
            float viewDepth = Vector3.Dot(hit.Position - camera.Position, forward);
            denoiser.RecordGuide(i, hit.Normal, viewDepth, hit.InstanceId, material.Roughness);
            _packed[2 * i] = new Vector4(_pixels[i], viewDepth);
            _packed[2 * i + 1] = new Vector4(hit.Normal, transparent ? 2f : 1f);
        }
        denoiser.DenoiseInPlace(_pixels);
        for (int i = 0; i < _hits.Length; i++)
        {
            if (_hits[i].Distance > 0f)
            {
                _packed[2 * i] = new Vector4(_pixels[i], _packed[2 * i].W);
            }
        }
        history.EndFrame();
        _hasPreviousPose = false;
        ProbeHits = _probes.Hits - priorHits;
        ProbeUpdates = _probes.Updates - priorUpdates;
    }

    /// <summary>Gets a snapshot of real-time dynamic GI transport, streaming cache, reflection, history, and deformation diagnostics.</summary>
    public DynamicLightingDiagnostics Diagnostics => new(
        ActiveProbes: _probes.ActiveProbes,
        ProbeHits: ProbeHits,
        ProbeUpdates: ProbeUpdates,
        ProbeEvictions: _probes.Evictions,
        MultiBounceHits: _probes.MultiBounceHits,
        Cascade0Hits: _probes.Cascade0Hits,
        Cascade1Hits: _probes.Cascade1Hits,
        Cascade2Hits: _probes.Cascade2Hits,
        HistoryAccepted: HistoryAccepted,
        HistoryRejected: HistoryRejected,
        ScreenHits: ScreenHits,
        PlanarHits: PlanarHits,
        TracedHits: TracedHits,
        ReflectionMisses: ReflectionMisses,
        AnimatedTriangleCount: _animatedTriangleCount,
        UnsupportedInstanceCount: _unsupportedInstanceCount,
        GpuResidentBytes: _gpuResidentBytes,
        SceneRevision: _revision,
        GeometryRevision: _geometryRevision)
    {
        ApproximateInstanceCount = _approximateInstanceCount,
        CoarseVirtualGeometryCount = _coarseVirtualGeometryCount,
        GeometryRefits = _geometryRefits,
        GpuRefits = _gpuRefits,
        GpuHistoryFrames = _gpuHistoryFrames
    };

    /// <summary>Gets what the bound scene uses that transport omitted or replaced, one message per feature.</summary>
    public IReadOnlyCollection<string> Fallbacks => _fallbacks;

    /// <summary>Renders a diagnostic GI visualization into <paramref name="destination"/> for the last or current frame.</summary>
    public void RenderDebugView(CameraState camera, LightingDebugView view, Span<Vector3> destination)
    {
        int expected = checked(Width * Height);
        if (destination.Length < expected)
        {
            throw new ArgumentException($"Destination span must hold at least {expected} pixels.", nameof(destination));
        }

        Render(camera);
        for (int i = 0; i < expected; i++)
        {
            destination[i] = view switch
            {
                LightingDebugView.IndirectOnly or
                LightingDebugView.GiRadianceCache or
                LightingDebugView.GiBounceContribution => _indirect[i],
                LightingDebugView.GiReflections => Vector3.Max(_pixels[i] - _shaded[i], Vector3.Zero),
                LightingDebugView.GiHistoryWeight => HistoryAccepted > 0
                    ? new Vector3(0f, 1f, 0f)
                    : new Vector3(1f, 0f, 0f),
                LightingDebugView.GiScreenTraceFallback => ScreenHits > 0
                    ? new Vector3(0f, 1f, 0f)
                    : (TracedHits > 0 ? new Vector3(0f, 0.25f, 1f) : Vector3.Zero),
                _ => _pixels[i]
            };
        }
    }

    private static float ReflectionWeight(DynamicSurface surface, PathMaterial material)
    {
        if (surface.Opacity < 1f)
        {
            return 0f;
        }
        if (surface.Planar)
        {
            return 1f;
        }
        return material.Metallic > 0f || material.Roughness < 0.4f ? 1f - material.Roughness : 0f;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _world?.Dispose();
        _world = null;
        _scene = null;
        _points = [];
        _spots = [];
        _surfaces = [];
        _boundScene = null;
        _boundContent = null;
        _boundDeformationProvider = null;
        _boundSnapshot = null;
        _boundPoints = [];
        _boundSpots = [];
        _boundAreaLights = [];
        _boundEnvironment = Vector3.Zero;
        _boundSceneVersion = ulong.MaxValue;
        _boundDeformationFingerprint = 0;
        _hasBoundSunLight = false;
        _sunLight = null;
        _disposed = true;
    }
}
