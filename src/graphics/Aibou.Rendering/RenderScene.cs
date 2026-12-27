using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Core.Math;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Core;
using Aibou.Core.Accessibility;
using Aibou.Rendering.Baking;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.VirtualGeometry;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;

namespace Aibou.Rendering;

/// <summary>
/// Stores active renderable mesh instances, multi-view camera configurations, and scene lighting in fixed-capacity storage with O(1) generational handles.
/// </summary>
public sealed class RenderScene : IWorldOriginShiftListener
{
    /// <summary>The constant default max instances value.</summary>
    public const int DefaultMaxInstances = 8192;
    private const int SlotBits = sizeof(ushort) * 8;
    private const int SlotMask = ushort.MaxValue;
    /// <summary>The constant max instances value.</summary>
    public const int MaxInstances = DefaultMaxInstances;
    /// <summary>The constant max views value.</summary>
    public const int MaxViews = 8;
    /// <summary>Combined point, spot, and expanded area-sample capacity. Frames exceeding this total are rejected.</summary>
    public const int MaxLocalLights = 1024;

    private readonly RenderInstance[] _instances;
    private readonly ushort[] _generations;
    private readonly int[] _freeSlots;
    private int _freeTop;
    private int _highWater;
    private int _activeCount;
    private readonly VirtualGeometrySceneInstance[] _virtualGeometryInstances;
    private readonly ushort[] _virtualGeometryGenerations;
    private readonly int[] _freeVirtualGeometrySlots;
    private readonly Dictionary<(VirtualGeometryMesh Mesh, int PageBudget), VirtualGeometryPagePool> _virtualGeometryPoolCache = new();
    private int _virtualGeometryFreeTop;
    private int _virtualGeometryHighWater;
    private int _virtualGeometryActiveCount;
    private uint _motionHistoryResetVersion;
    private ulong _sceneVersion;
    private DynamicLightingRenderer?[]? _dynamicLighting;

    /// <summary>Attaches caller-owned lighting to one view (zero for the main view). Detach with null before disposal.</summary>
    public void SetDynamicLighting(int viewIndex, DynamicLightingRenderer? lighting)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)viewIndex, (uint)MaxViews, nameof(viewIndex));
        _dynamicLighting ??= new DynamicLightingRenderer?[MaxViews];
        int index = Array.IndexOf(_dynamicLighting, lighting);
        if (lighting is not null && index >= 0 && index != viewIndex)
        {
            throw new ArgumentException("Dynamic lighting history cannot be shared between views.", nameof(lighting));
        }
        _dynamicLighting[viewIndex] = lighting;
    }

    internal DynamicLightingRenderer? GetDynamicLighting(int viewIndex) => _dynamicLighting?[viewIndex];

    /// <summary>The camera.</summary>
    public CameraState Camera = CameraState.CreateDefault();
    /// <summary>The sun light.</summary>
    public DirectionalLight SunLight = DirectionalLight.CreateDefault();

    /// <summary>Reuses the local shadow atlas while its lights and eligible casters remain unchanged.</summary>
    public bool CacheLocalShadows;

    /// <summary>Maximum shadow filter radius in texels. Zero retains the legacy filter.</summary>
    public float ShadowSoftnessTexels;

    /// <summary>Enables short-range contact refinement in shadow filtering.</summary>
    public bool EnableContactShadows;

    /// <summary>
    /// Physical Preetham sky atmosphere and IBL parameters for this scene.
    /// </summary>
    public SkyAtmosphere Sky = SkyAtmosphere.CreateDefault();

    /// <summary>Optional physical sky, fog and clouds for the desktop atmosphere pass.</summary>
    public AtmosphereSettings Atmosphere { get; } = new();

    /// <summary>Local HDR reflection environments in scene-relative world coordinates.</summary>
    public List<ReflectionProbe> ReflectionProbes { get; } = [];

    /// <summary>Global anchor of local rendering coordinates, in metres.</summary>
    public WorldOrigin Origin { get; private set; }

    void IWorldOriginShiftListener.OnOriginShifted(Vector3 localShiftDelta, in WorldOrigin newOrigin)
    {
        ShiftOrigin(localShiftDelta);
        Origin = newOrigin;
    }

    /// <summary>Linear latitude-longitude lighting environment, or null for the procedural sky.</summary>
    public HdrEnvironment? Environment;

    /// <summary>Rotation of the environment about world +Y, in radians.</summary>
    public float EnvironmentRotationRadians;

    /// <summary>Linear multiplier converting environment texels to scene radiance.</summary>
    public float EnvironmentScale = 1f;

    /// <summary>Optional per-scene physical imaging policy. Null preserves legacy post-processing.</summary>
    public PhysicalImagingSettings? Imaging;

    /// <summary>
    /// World-space irradiance probe volume bounds and spacing for probe global illumination.
    /// </summary>
    public IrradianceVolumeDesc GiVolume = IrradianceVolumeDesc.CreateDefault();

    /// <summary>
    /// Optional baked SH-L1 irradiance probe volume for low-cost targets. When assigned,
    /// <see cref="Passes.ProbeGiUpdatePass"/> uploads the baked SH-L1 atlas directly.
    /// </summary>
    public BakedProbeVolume? BakedProbeVolume;

    /// <summary>
    /// Optional baked 2D UV2 irradiance lightmap for ordinary forward-shaded scenes. When assigned,
    /// valid lightmapped texels replace sky SH9 and probe GI diffuse indirect lighting to prevent
    /// double counting, while unmapped dynamic surfaces retain sky indirect fallback.
    /// </summary>
    public BakedLightmap? BakedLightmap;

    /// <summary>
    /// Linear exposure multiplier applied to scene radiance before tone mapping. The default is 1.15.
    /// </summary>
    public float Exposure = 1.15f;

    /// <summary>The HDR bright-pass threshold of the optional bloom pyramid.</summary>
    public float BloomThreshold = 1.0f;

    /// <summary>The intensity of optional HDR bloom; zero preserves the original composition.</summary>
    public float BloomIntensity = 0.25f;

    /// <summary>Width of the bloom threshold's soft transition, relative to the threshold.</summary>
    public float BloomSoftKnee = 0.5f;

    /// <summary>Vignette darkening strength; zero disables the effect.</summary>
    public float VignetteStrength { get; set; } = 0.35f;

    /// <summary>Optional reusable profile evaluated with global and spatial volumes.</summary>
    public PostProcessProfile? PostProcessProfile { get; set; }

    /// <summary>Active global and spatial post-process volumes.</summary>
    public List<PostProcessVolume> PostProcessVolumes { get; } = new(8);

    /// <summary>Animated camera overrides; slot zero is the main camera and following slots map to screen-view indices.</summary>
    public PostProcessCameraOverride?[] PostProcessCameraOverrides { get; } = new PostProcessCameraOverride?[MaxViews + 1];

    /// <summary>Procedural film-grain amount in the range [0, 1].</summary>
    public float FilmGrainIntensity;

    /// <summary>Screen-edge chromatic aberration in pixels.</summary>
    public float ChromaticAberration;

    /// <summary>Radial lens distortion in normalized screen coordinates.</summary>
    public float LensDistortion;

    /// <summary>Screen-space lens flare intensity.</summary>
    public float LensFlareIntensity;

    /// <summary>Lens-dirt response intensity.</summary>
    public float LensDirtIntensity;

    /// <summary>Optional lens-dirt texture; invalid selects the procedural flare response.</summary>
    public RHITextureHandle LensDirtTexture = RHITextureHandle.Invalid;

    /// <summary>Optional 256-by-16 RGBA color grading strip containing a 16-cubed LUT.</summary>
    public RHITextureHandle ColorGradingLut = RHITextureHandle.Invalid;

    /// <summary>Blend between ungraded and graded output.</summary>
    public float ColorGradingLutIntensity = 1.0f;

    /// <summary>Retro post color quantization levels; 31 selects PS1-style RGB555, zero disables dithering.</summary>
    public float RetroDitherLevels;

    /// <summary>Strength of the optional PS2-style previous-frame soft glow, from zero to one.</summary>
    public float RetroFeedbackStrength;

    /// <summary>Minimum luminance used to extract PS2 feedback glow.</summary>
    public float RetroFeedbackThreshold = 1.0f;

    /// <summary>Stores the bounded feedback glow in HDR history when enabled; otherwise history stores the unmodified pre-glow frame.</summary>
    public bool RetroFeedbackRecursive { get; set; }

    /// <summary>Retro output mode: zero for PS1, one for 3dfx, two for PS2 interlacing.</summary>
    public uint RetroPostMode;

    /// <summary>Enables a horizontal 4-tap de-dither filter in 3dfx mode.</summary>
    public bool RetroDedither;

    /// <summary>Virtual screen dimensions for PS1-style vertex grid snapping; zero disables it.</summary>
    public Vector2 VertexSnapResolution;

    /// <summary>Linear color of optional per-vertex PS1 depth-cued fog.</summary>
    public Vector3 FogColor;

    /// <summary>View distance at which per-vertex depth cueing begins.</summary>
    public float FogStart;

    /// <summary>View distance at which per-vertex depth cueing ends; zero disables fog.</summary>
    public float FogEnd;

    /// <summary>Enables the Voodoo 1/2 horizontal 22-bit DAC filter after RGB565 dithering.</summary>
    public bool Retro3dfx22BitFilter;

    /// <summary>
    /// Enables and scales screen-space ink for this scene when greater than zero.
    /// </summary>
    public float ScreenSpaceOutlineStrength;

    /// <summary>Linear RGB ink used for screen-space outlines.</summary>
    public Vector3 ScreenSpaceOutlineColor = new(0.05f, 0.04f, 0.06f);

    /// <summary>
    /// Tone mapping operator applied by the post-process pass. The default is <see cref="TonemapMode.Aces"/>.
    /// </summary>
    public TonemapMode Tonemap = TonemapMode.Aces;

    /// <summary>Parametric filmic tone-mapping controls.</summary>
    public TonemapSettings TonemapSettings = TonemapSettings.Default;

    /// <summary>Active programmable post-process material entries.</summary>
    public List<PostProcessMaterialEntry> PostProcessMaterials { get; } = new(8);

    /// <summary>Applies a post-process profile to this scene.</summary>
    public void ApplyPostProcessProfile(PostProcessProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.ApplyTo(this);
    }

    /// <summary>
    /// Display transfer encoding applied by the post-process pass. The default is <see cref="OutputEncoding.Srgb"/>.
    /// </summary>
    public OutputEncoding OutputEncoding = OutputEncoding.Srgb;

    /// <summary>
    /// Color-vision deficiency correction or simulation filter applied by the post-process pass. The default is
    /// <see cref="ColorBlindMode.None"/>.
    /// </summary>
    public ColorBlindMode ColorBlindMode;

    /// <summary>
    /// Blending strength of the active <see cref="ColorBlindMode"/> filter, from zero to one. The default is 1.0.
    /// </summary>
    public float ColorBlindStrength = 1.0f;

    /// <summary>The views.</summary>
    public readonly RenderView[] Views = new RenderView[MaxViews];
    /// <summary>The view count.</summary>
    public int ViewCount;
    /// <summary>The point lights.</summary>
    public readonly PointLight[] PointLights = new PointLight[MaxLocalLights];
    /// <summary>The point light count.</summary>
    public int PointLightCount;
    /// <summary>The spot lights.</summary>
    public readonly SpotLight[] SpotLights = new SpotLight[MaxLocalLights];
    /// <summary>The spot light count.</summary>
    public int SpotLightCount;
    /// <summary>The physical rectangular, disk, and tube area lights.</summary>
    public readonly AreaLight[] AreaLights = new AreaLight[MaxLocalLights];
    /// <summary>The area light count.</summary>
    public int AreaLightCount;
    /// <summary>The preserve main depth stencil.</summary>
    public bool PreserveMainDepthStencil;

    /// <summary>Gets the capacity.</summary>
    public int Capacity => _instances.Length;
    /// <summary>Gets the active instance count.</summary>
    public int ActiveInstanceCount => _activeCount;
    /// <summary>Gets the active virtual-geometry instance count.</summary>
    public int ActiveVirtualGeometryInstanceCount => _virtualGeometryActiveCount;
    /// <summary>Gets the virtual-geometry instance capacity.</summary>
    public int VirtualGeometryInstanceCapacity => _virtualGeometryInstances.Length;
    internal uint MotionHistoryResetVersion => _motionHistoryResetVersion;
    internal ulong SceneVersion => _sceneVersion;
    internal ulong TransformVersion { get; private set; }

    internal void ValidateFrameCapacities()
    {
        if (ViewCount < 0 || ViewCount > MaxViews)
        {
            throw new InvalidOperationException($"RenderScene.ViewCount must be between 0 and {MaxViews}, but was {ViewCount}.");
        }

        if (PointLightCount < 0 || PointLightCount > MaxLocalLights)
        {
            throw new InvalidOperationException($"RenderScene.PointLightCount must be between 0 and {MaxLocalLights}, but was {PointLightCount}.");
        }

        if (SpotLightCount < 0 || SpotLightCount > MaxLocalLights)
        {
            throw new InvalidOperationException($"RenderScene.SpotLightCount must be between 0 and {MaxLocalLights}, but was {SpotLightCount}.");
        }

        if (AreaLightCount < 0 || AreaLightCount > MaxLocalLights)
        {
            throw new InvalidOperationException($"RenderScene.AreaLightCount must be between 0 and {MaxLocalLights}, but was {AreaLightCount}.");
        }

        long expandedLocalLightCount = (long)PointLightCount + SpotLightCount;
        for (int i = 0; i < AreaLightCount; i++)
        {
            int sampleCount = AreaLights[i].SampleCount;
            if (sampleCount is < 1 or > AreaLight.MaxQuadratureSamples)
            {
                throw new InvalidOperationException(
                    $"RenderScene.AreaLights[{i}].SampleCount must be between 1 and {AreaLight.MaxQuadratureSamples}, but was {sampleCount}.");
            }

            expandedLocalLightCount += sampleCount;
        }

        if (expandedLocalLightCount > MaxLocalLights)
        {
            throw new InvalidOperationException(
                $"Combined point, spot, and area-sample count ({expandedLocalLightCount}) exceeds MaxLocalLights ({MaxLocalLights}).");
        }
    }

    internal static void ValidateCapacity(int capacity, string parameterName)
    {
        if (capacity is <= 0 or > SlotMask)
        {
            throw new ArgumentOutOfRangeException(parameterName, capacity, $"Scene capacity must be between 1 and {SlotMask} instances.");
        }
    }

    /// <summary>Initializes a scene with capacity for 1 to 65,535 instances.</summary>
    public RenderScene(int maxInstances = DefaultMaxInstances)
    {
        ValidateCapacity(maxInstances, nameof(maxInstances));
        _instances = new RenderInstance[maxInstances];
        _generations = new ushort[maxInstances];
        _freeSlots = new int[maxInstances];
        _virtualGeometryInstances = new VirtualGeometrySceneInstance[maxInstances];
        _virtualGeometryGenerations = new ushort[maxInstances];
        _freeVirtualGeometrySlots = new int[maxInstances];
        Array.Fill(_generations, (ushort)1);
        Array.Fill(_virtualGeometryGenerations, (ushort)1);
    }

    /// <summary>Adds instance.</summary>
    public uint AddInstance(
        AssetHandle<AibouMesh> mesh,
        AssetHandle<AibouMaterial> material,
        in Matrix4x4 worldMatrix,
        DeformationHandle deformation = default,
        float lodBias = 1.0f,
        uint viewMask = uint.MaxValue)
    {
        int slot;
        if (_freeTop > 0)
        {
            slot = _freeSlots[--_freeTop];
        }
        else if (_highWater < _instances.Length)
        {
            slot = _highWater++;
        }
        else
        {
            throw new InvalidOperationException($"RenderScene instance capacity ({Capacity}) exhausted.");
        }

        ushort gen = _generations[slot];
        uint id = ((uint)gen << SlotBits) | (uint)slot;
        _instances[slot] = new RenderInstance
        {
            Id = id,
            Active = true,
            Mesh = mesh,
            Material = material,
            WorldMatrix = worldMatrix,
            PreviousWorldMatrix = worldMatrix,
            HasMotionHistory = false,
            Deformation = deformation,
            LodBias = lodBias,
            LastSelectedLod = 0,
            ViewMask = viewMask
        };
        _activeCount++;
        _sceneVersion++;
        return id;
    }

    /// <summary>Adds a virtual mesh instance with a new bounded page pool.</summary>
    public uint AddVirtualGeometryInstance(
        VirtualGeometryMesh mesh,
        AssetHandle<AibouMaterial> material,
        in Matrix4x4 worldMatrix,
        int maxResidentPages = 8,
        float errorThresholdPixels = 1.5f,
        uint viewMask = uint.MaxValue,
        DeformationHandle deformation = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (mesh.Clusters.Length == 0)
        {
            throw new ArgumentException("Virtual scene meshes must contain at least one cooked cluster.", nameof(mesh));
        }
        if (!float.IsFinite(errorThresholdPixels) || errorThresholdPixels < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(errorThresholdPixels));
        }
        if (!_virtualGeometryPoolCache.TryGetValue((mesh, maxResidentPages), out VirtualGeometryPagePool? pagePool))
        {
            var pageTable = VirtualGeometryPageTable.Build(mesh);
            pagePool = new VirtualGeometryPagePool(mesh, pageTable, maxResidentPages);
            _virtualGeometryPoolCache.Add((mesh, maxResidentPages), pagePool);
        }
        return AddVirtualGeometryInstance(mesh, pagePool, material, worldMatrix, errorThresholdPixels, viewMask, deformation);
    }

    /// <summary>Adds an instance that shares an existing cooked mesh and bounded page pool.</summary>
    public uint AddVirtualGeometryInstance(
        VirtualGeometryMesh mesh,
        VirtualGeometryPagePool pagePool,
        AssetHandle<AibouMaterial> material,
        in Matrix4x4 worldMatrix,
        float errorThresholdPixels = 1.5f,
        uint viewMask = uint.MaxValue,
        DeformationHandle deformation = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(pagePool);
        if (mesh.Clusters.Length == 0)
        {
            throw new ArgumentException("Virtual scene meshes must contain at least one cooked cluster.", nameof(mesh));
        }
        ValidateVirtualGeometryPool(mesh, pagePool);
        if (!float.IsFinite(errorThresholdPixels) || errorThresholdPixels < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(errorThresholdPixels));
        }
        int slot;
        if (_virtualGeometryFreeTop > 0)
        {
            slot = _freeVirtualGeometrySlots[--_virtualGeometryFreeTop];
        }
        else if (_virtualGeometryHighWater < _virtualGeometryInstances.Length)
        {
            slot = _virtualGeometryHighWater++;
        }
        else
        {
            throw new InvalidOperationException(
                $"Scene virtual-geometry instance capacity ({VirtualGeometryInstanceCapacity}) exhausted.");
        }

        ushort generation = _virtualGeometryGenerations[slot];
        uint id = ((uint)generation << SlotBits) | (uint)slot;
        _virtualGeometryInstances[slot] = new VirtualGeometrySceneInstance
        {
            Id = id,
            Active = true,
            Mesh = mesh,
            PagePool = pagePool,
            Material = material,
            Deformation = deformation,
            WorldMatrix = worldMatrix,
            PreviousWorldMatrix = worldMatrix,
            HasMotionHistory = false,
            ViewMask = viewMask,
            ErrorThresholdPixels = errorThresholdPixels
        };
        _virtualGeometryActiveCount++;
        _sceneVersion++;
        return id;
    }

    private static void ValidateVirtualGeometryPool(VirtualGeometryMesh mesh, VirtualGeometryPagePool pagePool)
    {
        uint nextCluster = 0;
        foreach (var page in pagePool.PageTable.Pages)
        {
            if (page.FirstCluster != nextCluster || page.ClusterCount == 0 ||
                (ulong)page.FirstCluster + page.ClusterCount > (ulong)mesh.Clusters.Length)
            {
                throw new ArgumentException("The page pool layout does not match the cooked virtual mesh.", nameof(pagePool));
            }
            nextCluster += page.ClusterCount;
        }
        if (nextCluster != (uint)mesh.Clusters.Length)
        {
            throw new ArgumentException("The page pool layout does not cover every cooked cluster.", nameof(pagePool));
        }
    }

    /// <summary>Removes a virtual-geometry scene instance.</summary>
    public bool RemoveVirtualGeometryInstance(uint instanceId)
    {
        if (!TryResolveVirtualGeometrySlot(instanceId, out int slot))
        {
            return false;
        }

        _virtualGeometryInstances[slot] = default;
        ushort nextGeneration = (ushort)(_virtualGeometryGenerations[slot] + 1);
        _virtualGeometryGenerations[slot] = nextGeneration == 0 ? (ushort)1 : nextGeneration;
        _freeVirtualGeometrySlots[_virtualGeometryFreeTop++] = slot;
        _virtualGeometryActiveCount--;
        _sceneVersion++;
        return true;
    }

    /// <summary>Updates a virtual-geometry instance transform while preserving its previous rendered pose.</summary>
    public bool UpdateVirtualGeometryTransform(uint instanceId, in Matrix4x4 newWorldMatrix)
    {
        if (!TryResolveVirtualGeometrySlot(instanceId, out int slot))
        {
            return false;
        }
        _virtualGeometryInstances[slot].WorldMatrix = newWorldMatrix;
        _sceneVersion++;
        TransformVersion++;
        return true;
    }

    /// <summary>Moves a virtual-geometry instance without generating motion from its previous pose.</summary>
    public bool TeleportVirtualGeometryInstance(uint instanceId, in Matrix4x4 newWorldMatrix)
    {
        if (!TryResolveVirtualGeometrySlot(instanceId, out int slot))
        {
            return false;
        }
        ref VirtualGeometrySceneInstance instance = ref _virtualGeometryInstances[slot];
        instance.WorldMatrix = newWorldMatrix;
        instance.PreviousWorldMatrix = newWorldMatrix;
        instance.HasMotionHistory = false;
        _sceneVersion++;
        return true;
    }

    /// <summary>Sets a virtual-geometry instance's view mask.</summary>
    public bool SetVirtualGeometryViewMask(uint instanceId, uint viewMask)
    {
        if (!TryResolveVirtualGeometrySlot(instanceId, out int slot))
        {
            return false;
        }
        _virtualGeometryInstances[slot].ViewMask = viewMask;
        return true;
    }

    /// <summary>Sets or clears a virtual-geometry instance's deformation handle.</summary>
    public bool SetVirtualGeometryDeformation(uint instanceId, DeformationHandle deformation)
    {
        if (!TryResolveVirtualGeometrySlot(instanceId, out int slot))
        {
            return false;
        }
        _virtualGeometryInstances[slot].Deformation = deformation;
        _sceneVersion++;
        return true;
    }

    /// <summary>Gets active and inactive virtual-geometry slots through the high-water mark.</summary>
    internal Span<VirtualGeometrySceneInstance> GetVirtualGeometryInstancesSpan() =>
        _virtualGeometryInstances.AsSpan(0, _virtualGeometryHighWater);

    /// <summary>Removes instance.</summary>
    public bool RemoveInstance(uint instanceId)
    {
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        _instances[slot] = default;
        ushort nextGen = (ushort)(_generations[slot] + 1);
        if (nextGen == 0)
        {
            nextGen = 1;
        }

        _generations[slot] = nextGen;
        _freeSlots[_freeTop++] = slot;
        _activeCount--;
        _sceneVersion++;
        return true;
    }

    /// <summary>Updates the current transform while preserving the previous rendered transform for motion vectors.</summary>
    public bool UpdateTransform(uint instanceId, in Matrix4x4 newWorldMatrix)
    {
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        _instances[slot].WorldMatrix = newWorldMatrix;
        _sceneVersion++;
        TransformVersion++;
        return true;
    }

    /// <summary>Moves an instance without generating motion from its previous rendered pose.</summary>
    public bool TeleportInstance(uint instanceId, in Matrix4x4 newWorldMatrix)
    {
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        ref RenderInstance instance = ref _instances[slot];
        instance.WorldMatrix = newWorldMatrix;
        instance.PreviousWorldMatrix = newWorldMatrix;
        instance.HasMotionHistory = false;
        _sceneVersion++;
        return true;
    }

    /// <summary>Invalidates temporal motion history for all instances, for example after a camera cut or scene restore.</summary>
    public void ResetMotionHistory()
    {
        _motionHistoryResetVersion++;
        for (int i = 0; i < _highWater; i++)
        {
            ref RenderInstance instance = ref _instances[i];
            if (!instance.Active)
            {
                continue;
            }

            instance.PreviousWorldMatrix = instance.WorldMatrix;
            instance.HasMotionHistory = false;
        }

        for (int i = 0; i < _virtualGeometryHighWater; i++)
        {
            ref VirtualGeometrySceneInstance instance = ref _virtualGeometryInstances[i];
            if (!instance.Active)
            {
                continue;
            }

            instance.PreviousWorldMatrix = instance.WorldMatrix;
            instance.HasMotionHistory = false;
        }
    }

    internal void CommitRenderedMotionHistory()
    {
        for (int i = 0; i < _highWater; i++)
        {
            ref RenderInstance instance = ref _instances[i];
            if (!instance.Active)
            {
                continue;
            }

            instance.PreviousWorldMatrix = instance.WorldMatrix;
            instance.HasMotionHistory = true;
        }

        for (int i = 0; i < _virtualGeometryHighWater; i++)
        {
            ref VirtualGeometrySceneInstance instance = ref _virtualGeometryInstances[i];
            if (!instance.Active)
            {
                continue;
            }
            instance.PreviousWorldMatrix = instance.WorldMatrix;
            instance.HasMotionHistory = true;
        }
    }

    /// <summary>Sets the view mask.</summary>
    public bool SetViewMask(uint instanceId, uint viewMask)
    {
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        _instances[slot].ViewMask = viewMask;
        _sceneVersion++;
        return true;
    }

    /// <summary>Sets the local-light link mask for one instance; zero receives all local lights.</summary>
    /// <param name="instanceId">The render instance identifier.</param>
    /// <param name="mask">The local-light link mask.</param>
    /// <returns><see langword="true"/> if the instance exists; otherwise <see langword="false"/>.</returns>
    public bool SetLightLinkMask(uint instanceId, ushort mask)
    {
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        _instances[slot].LightLinkMask = mask;
        _sceneVersion++;
        return true;
    }

    /// <summary>Sets whether an instance explicitly receives <see cref="BakedLightmap"/> irradiance via UV2.</summary>
    /// <param name="instanceId">The instance handle.</param>
    /// <param name="receive"><see langword="true"/> to bind this receiver to the scene baked lightmap; <see langword="false"/> to keep probe/sky GI.</param>
    /// <returns><see langword="true"/> if the instance exists; otherwise <see langword="false"/>.</returns>
    public bool SetReceiveBakedLightmap(uint instanceId, bool receive)
    {
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        _instances[slot].ReceiveBakedLightmap = receive;
        _sceneVersion++;
        return true;
    }

    /// <summary>Sets or clears per-instance character lighting controls (rim, backlight, indirect scale, shadow tint).</summary>
    /// <param name="instanceId">The render instance identifier.</param>
    /// <param name="controls">The controls to apply, or <see langword="null"/> to revert to the material's controls.</param>
    /// <returns><see langword="true"/> if the instance exists; otherwise <see langword="false"/>.</returns>
    public bool SetCharacterLightControls(uint instanceId, CharacterLightControls? controls)
    {
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        if (controls is CharacterLightControls value)
        {
            _instances[slot].HasCharacterLightControlsOverride = true;
            _instances[slot].CharacterLightControls = value.Sanitized();
        }
        else
        {
            _instances[slot].HasCharacterLightControlsOverride = false;
            _instances[slot].CharacterLightControls = CharacterLightControls.Neutral;
        }

        _sceneVersion++;
        return true;
    }

    /// <summary>
    /// Replaces the material of one instance without touching any other instance that shares the previous handle.
    /// </summary>
    /// <param name="instanceId">The instance identifier.</param>
    /// <param name="material">The new material handle.</param>
    /// <returns><see langword="true"/> if the instance exists; otherwise <see langword="false"/>.</returns>
    public bool SetMaterial(uint instanceId, AssetHandle<AibouMaterial> material)
    {
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        _instances[slot].Material = material;
        _sceneVersion++;
        return true;
    }

    /// <summary>Overrides one named custom material vector for a render instance.</summary>
    /// <param name="instanceId">The render instance identifier.</param>
    /// <param name="parameterName">A custom parameter name: <c>custom0</c> through <c>custom3</c>.</param>
    /// <param name="value">The override value for the parameter's Float4 row.</param>
    /// <returns><see langword="true"/> if the instance exists; otherwise <see langword="false"/>.</returns>
    public bool SetMaterialCustomVector(uint instanceId, string parameterName, Vector4 value)
    {
        int row = GetMaterialCustomRow(parameterName);
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        ref RenderInstance instance = ref _instances[slot];
        instance.MaterialCustomOverrides[row] = value;
        byte bit = (byte)(1 << row);
        instance.MaterialCustomOverrideMask |= bit;
        instance.MaterialCustomScalarOverrideMask &= (byte)~bit;
        _sceneVersion++;
        return true;
    }

    /// <summary>Overrides the X component of one named custom material row for a render instance.</summary>
    /// <param name="instanceId">The render instance identifier.</param>
    /// <param name="parameterName">A custom parameter name: <c>custom0</c> through <c>custom3</c>.</param>
    /// <param name="value">The scalar override for the row's X component.</param>
    /// <returns><see langword="true"/> if the instance exists; otherwise <see langword="false"/>.</returns>
    public bool SetMaterialCustomScalar(uint instanceId, string parameterName, float value)
    {
        int row = GetMaterialCustomRow(parameterName);
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        ref RenderInstance instance = ref _instances[slot];
        Vector4 rowValue = instance.MaterialCustomOverrides[row];
        rowValue.X = value;
        instance.MaterialCustomOverrides[row] = rowValue;
        byte bit = (byte)(1 << row);
        instance.MaterialCustomOverrideMask |= bit;
        instance.MaterialCustomScalarOverrideMask |= bit;
        _sceneVersion++;
        return true;
    }

    /// <summary>Clears one named custom material override, restoring the material's resolved value for that row.</summary>
    /// <param name="instanceId">The render instance identifier.</param>
    /// <param name="parameterName">A custom parameter name: <c>custom0</c> through <c>custom3</c>.</param>
    /// <returns><see langword="true"/> if the instance exists; otherwise <see langword="false"/>.</returns>
    public bool ClearMaterialCustomOverride(uint instanceId, string parameterName)
    {
        int row = GetMaterialCustomRow(parameterName);
        if (!TryResolveSlot(instanceId, out int slot))
        {
            return false;
        }

        ref RenderInstance instance = ref _instances[slot];
        byte bit = (byte)(1 << row);
        instance.MaterialCustomOverrides[row] = Vector4.Zero;
        instance.MaterialCustomOverrideMask &= (byte)~bit;
        instance.MaterialCustomScalarOverrideMask &= (byte)~bit;
        _sceneVersion++;
        return true;
    }

    private static int GetMaterialCustomRow(string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parameterName);
        if (string.Equals(parameterName, MaterialParameterNames.Custom0, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }
        if (string.Equals(parameterName, MaterialParameterNames.Custom1, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }
        if (string.Equals(parameterName, MaterialParameterNames.Custom2, StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }
        if (string.Equals(parameterName, MaterialParameterNames.Custom3, StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }
        throw new ArgumentException(
            $"Custom material parameter '{parameterName}' is not one of '{MaterialParameterNames.Custom0}' through '{MaterialParameterNames.Custom3}'.",
            nameof(parameterName));
    }

    /// <summary>Attempts to get instance.</summary>
    public bool TryGetInstance(uint instanceId, out RenderInstance instance)
    {
        if (!TryResolveSlot(instanceId, out int slot))
        {
            instance = default;
            return false;
        }

        instance = _instances[slot];
        return true;
    }

    /// <summary>Gets the instances span.</summary>
    public Span<RenderInstance> GetInstancesSpan() => _instances.AsSpan(0, _highWater);

    /// <summary>
    /// Shifts the scene camera, active multi-view cameras, active render instance transforms, local light positions, and probe GI bounds by <paramref name="localShiftDelta"/> with zero allocations and continuous temporal motion vectors.
    /// </summary>
    public void ShiftOrigin(Vector3 localShiftDelta)
    {
        if (localShiftDelta == Vector3.Zero)
        {
            return;
        }

        Camera.ShiftOrigin(localShiftDelta);
        if (_dynamicLighting is not null)
        {
            foreach (var lighting in _dynamicLighting)
            {
                lighting?.ShiftOrigin(localShiftDelta);
            }
        }
        Origin = Origin.Shift(-localShiftDelta);
        _sceneVersion++;
        Atmosphere.SeaLevel += localShiftDelta.Y;
        for (int i = 0; i < Atmosphere.Volumes.Count; i++)
        {
            var volume = Atmosphere.Volumes[i];
            Atmosphere.Volumes[i] = volume with { Center = volume.Center + localShiftDelta };
        }

        int viewCount = System.Math.Min(ViewCount, Views.Length);
        for (int i = 0; i < viewCount; i++)
        {
            ref RenderView view = ref Views[i];
            view.Position += localShiftDelta;
            if (view.View != default)
            {
                view.View = CameraState.PreMultiplyInverseTranslation(in view.View, localShiftDelta);
            }
            if (view.ViewProj != default)
            {
                view.ViewProj = CameraState.PreMultiplyInverseTranslation(in view.ViewProj, localShiftDelta);
            }
            if (view.PrevViewProj != default)
            {
                view.PrevViewProj = CameraState.PreMultiplyInverseTranslation(in view.PrevViewProj, localShiftDelta);
            }
        }

        for (int i = 0; i < _highWater; i++)
        {
            ref RenderInstance inst = ref _instances[i];
            if (!inst.Active)
            {
                continue;
            }

            if (inst.DrawDomain == MaterialDomain.Canvas)
            {
                continue;
            }
            inst.WorldMatrix.Translation += localShiftDelta;
            inst.PreviousWorldMatrix.Translation += localShiftDelta;
        }
        for (int i = 0; i < _virtualGeometryHighWater; i++)
        {
            ref VirtualGeometrySceneInstance instance = ref _virtualGeometryInstances[i];
            if (!instance.Active)
            {
                continue;
            }
            instance.WorldMatrix.Translation += localShiftDelta;
            instance.PreviousWorldMatrix.Translation += localShiftDelta;
        }

        int pointCount = System.Math.Min(PointLightCount, PointLights.Length);
        for (int i = 0; i < pointCount; i++)
        {
            PointLights[i].Position += localShiftDelta;
        }

        int spotCount = System.Math.Min(SpotLightCount, SpotLights.Length);
        for (int i = 0; i < spotCount; i++)
        {
            SpotLights[i].Position += localShiftDelta;
        }

        int areaLightCount = System.Math.Min(AreaLightCount, AreaLights.Length);
        for (int i = 0; i < areaLightCount; i++)
        {
            AreaLights[i].Position += localShiftDelta;
        }

        for (int i = 0; i < ReflectionProbes.Count; i++)
        {
            var probe = ReflectionProbes[i];
            ReflectionProbes[i] = probe with { Center = probe.Center + localShiftDelta };
        }
        GiVolume.Min += localShiftDelta;
        GiVolume.Max += localShiftDelta;
    }

    internal uint AddDomainInstance(AssetHandle<AibouMesh> mesh, AssetHandle<AibouMaterial> material,
        Matrix4x4 transform, MaterialDomain domain)
    {
        uint id = AddInstance(mesh, material, transform);
        _instances[(int)(id & SlotMask)].DrawDomain = domain;
        return id;
    }

    private bool TryResolveSlot(uint instanceId, out int slot)
    {
        slot = (int)(instanceId & SlotMask);
        if ((uint)slot >= (uint)_highWater)
        {
            return false;
        }

        ref var inst = ref _instances[slot];
        return inst.Active && inst.Id == instanceId;
    }

    private bool TryResolveVirtualGeometrySlot(uint instanceId, out int slot)
    {
        slot = (int)(instanceId & SlotMask);
        if ((uint)slot >= (uint)_virtualGeometryHighWater)
        {
            return false;
        }
        ref VirtualGeometrySceneInstance instance = ref _virtualGeometryInstances[slot];
        return instance.Active && instance.Id == instanceId;
    }

    /// <summary>Selects the level of detail appropriate for the object and view.</summary>
    public static int SelectLod(AibouMesh mesh, in Matrix4x4 worldMatrix, in CameraState camera, float lodBias)
    {
        if (mesh.Lods.Length <= 1)
        {
            return 0;
        }

        var sphere = mesh.Bounds.ToBoundingSphere().Transform(worldMatrix);
        float dist = System.Math.Max(0.25f, Vector3.Distance(camera.Position, sphere.Center));
        float projectedPixels = sphere.Radius * CameraMath.GetProjectedPixelsPerWorldUnit(in camera, dist);
        float effectiveError = (180.0f / System.Math.Max(1.0f, projectedPixels)) * lodBias;

        int chosen = 0;
        for (int i = 0; i < mesh.Lods.Length; i++)
        {
            if (effectiveError >= mesh.Lods[i].MaxScreenSpaceError)
            {
                chosen = i;
            }
        }
        return chosen;
    }
}
