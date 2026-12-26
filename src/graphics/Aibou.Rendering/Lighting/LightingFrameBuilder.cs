using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Builds the per-frame <see cref="LightingConstantBlock"/>, physical or Preetham diffuse SH9, cascaded shadow matrices, and RSM projection matrix without steady-state heap allocations.
/// </summary>
internal sealed class LightingFrameBuilder
{
    private const float SunAngularCosine = 0.99996f;
    private const float DirtyAngleCosThreshold = 0.99999048f; // cos(0.25 deg)

    private bool _skyInitialized;
    private Vector3 _lastSunToward;
    private float _lastTurbidity;
    private float _lastSkyIntensity;
    private float _lastSunIntensity;
    private Vector3 _lastGroundAlbedo;
    private LightPhotometryMode _lastSunPhotometryMode;
    private bool _environmentInitialized;
    private HdrEnvironment? _lastEnvironment;
    private float _lastEnvironmentScale;
    private float _lastEnvironmentRotationRadians;
    private readonly float[] _preservedSpotShadowSlots = new float[RenderScene.MaxLocalLights];
    private readonly float[] _preservedAreaShadowSlots = new float[RenderScene.MaxLocalLights];
    private int _preservedLocalLightCount;
    private int _preservedLocalShadowCount;
    private int _preservedLocalShadowSlotBudget;
    private uint _preservedLocalShadowAtlasSize;
    private int _preservedLocalShadowGridSize;
    private bool _hasPreservedLocalShadowSelection;

    private PreethamSkyModel _cachedSky;
    private ShCoefficientArray _cachedSh9;
    private Vector3 _cachedGroundRadiance;
    private float _cachedRadianceScale;

    public CascadeShadowSet Cascades;
    public Matrix4x4 RsmViewProj;
    public float RsmTexelArea;
    public bool IblDirty;
    public int GiDimX;
    public int GiDimY;
    public int GiDimZ;
    public uint GiAtlasWidth;
    public uint GiAtlasHeight;
    public int LocalLightCount;
    public int ActiveLocalShadowCount;
    public int LocalShadowGridSize = 4;
    public readonly LocalLightGpuData[] LocalLightStaging = new LocalLightGpuData[RenderScene.MaxLocalLights];
    public readonly int[] AreaSampleOffsets = new int[RenderScene.MaxLocalLights];
    public readonly LocalShadowGpuData[] LocalShadowStaging = new LocalShadowGpuData[ClusterMath.MaxSupportedLocalShadowSlots];
    public readonly Matrix4x4[] LocalShadowViewProj = new Matrix4x4[ClusterMath.MaxSupportedLocalShadowSlots];

    /// <summary>
    /// Updates all per-frame lighting parameters and populates <paramref name="block"/> in place.
    /// </summary>
    public void Build(
        RenderScene scene,
        RendererOptions options,
        ref LightingConstantBlock block,
        bool preserveLocalShadowSelection = false)
    {
        scene.ValidateFrameCapacities();
        if (!float.IsFinite(scene.ShadowSoftnessTexels) || scene.ShadowSoftnessTexels < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(scene), "Shadow softness must be finite and nonnegative.");
        }
        if (!float.IsFinite(scene.EnvironmentScale) || scene.EnvironmentScale < 0.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(scene), "Environment scale must be finite and nonnegative.");
        }

        if (!float.IsFinite(scene.EnvironmentRotationRadians))
        {
            throw new ArgumentOutOfRangeException(nameof(scene), "Environment rotation must be finite.");
        }

        ref readonly var cam = ref scene.Camera;
        LightPhotometryMode sunPhotometryMode = scene.SunLight.PhotometryMode;
        if (sunPhotometryMode is not LightPhotometryMode.Legacy and not LightPhotometryMode.Physical)
        {
            throw new ArgumentOutOfRangeException(nameof(scene), "Directional light photometry mode is unsupported.");
        }

        bool physicalSun = sunPhotometryMode == LightPhotometryMode.Physical;
        float sunIntensity = physicalSun ? scene.SunLight.Intensity : System.Math.Max(0.0f, scene.SunLight.Intensity);
        if (physicalSun)
        {
            _ = Photometry.ValidatePhysicalDirectional(
                scene.SunLight.Direction,
                scene.SunLight.Intensity,
                scene.SunLight.Color,
                scene.SunLight.ColorTemperatureKelvin);
        }

        Vector3 lightDir = scene.SunLight.Direction.LengthSquared() > 1e-8f
            ? Vector3.Normalize(scene.SunLight.Direction)
            : Vector3.Normalize(new Vector3(-0.55f, -0.8f, -0.45f));
        Vector3 sunToward = -lightDir;

        // 1. Cascaded shadow maps
        uint cascadeRes = System.Math.Max(64u, options.ShadowMapSize);
        CascadeShadowFitter.Fit(
            in cam,
            lightDir,
            options.ShadowDistance,
            options.CascadeSplitLambda,
            options.ShadowCasterExtension,
            cascadeRes,
            out Cascades);

        block.CascadeViewProj[0] = Matrix4x4.Transpose(Cascades.ViewProj0);
        block.CascadeViewProj[1] = Matrix4x4.Transpose(Cascades.ViewProj1);
        block.CascadeViewProj[2] = Matrix4x4.Transpose(Cascades.ViewProj2);
        block.CascadeViewProj[3] = Matrix4x4.Transpose(Cascades.ViewProj3);
        block.CascadeSplits = Cascades.Splits;
        block.CascadeTexelWorldSize = Cascades.TexelWorldSizes;

        float atlasSize = cascadeRes * 2.0f;
        block.ShadowParams = new Vector4(atlasSize, 1.0f / atlasSize, 0.0005f, 1.5f);

        Vector3 camForward = cam.Target - cam.Position;
        camForward = camForward.LengthSquared() > 1e-8f ? Vector3.Normalize(camForward) : -Vector3.UnitZ;
        block.CameraForward = new Vector4(camForward, 0.1f);

        // 2. Preetham sky + SH9 irradiance (dirty-checked)
        float turbidity = System.Math.Clamp(scene.Sky.Turbidity, 1.7f, 10.0f);
        float skyIntensity = System.Math.Max(0.0f, scene.Sky.SkyIntensity);
        Vector3 groundAlbedo = scene.Sky.GroundAlbedo;

        bool skyModelDirty = !_skyInitialized
            || Vector3.Dot(sunToward, _lastSunToward) < DirtyAngleCosThreshold
            || MathF.Abs(turbidity - _lastTurbidity) > 1e-4f
            || MathF.Abs(skyIntensity - _lastSkyIntensity) > 1e-4f
            || sunPhotometryMode != _lastSunPhotometryMode
            || (!physicalSun && MathF.Abs(sunIntensity - _lastSunIntensity) > 1e-4f)
            || Vector3.DistanceSquared(groundAlbedo, _lastGroundAlbedo) > 1e-6f;

        bool environmentDirty = !_environmentInitialized
            || !ReferenceEquals(scene.Environment, _lastEnvironment)
            || scene.EnvironmentScale != _lastEnvironmentScale
            || scene.EnvironmentRotationRadians != _lastEnvironmentRotationRadians;

        if (skyModelDirty)
        {
            _cachedSky = PreethamSkyModel.Compute(sunToward, turbidity);
            float yZenith = System.Math.Max(_cachedSky.ZenithYxy.X, 0.001f);
            float legacySunScale = physicalSun ? 1.0f : sunIntensity / 2.4f;
            _cachedRadianceScale = skyIntensity * legacySunScale / yZenith;
        }

        bool shDirty = scene.Environment is null
            ? skyModelDirty || environmentDirty
            : environmentDirty;
        if (shDirty)
        {
            Span<Vector4> shSpan = MemoryMarshal.CreateSpan(ref _cachedSh9[0], 9);
            if (scene.Environment is { } environment)
            {
                HdrEnvironmentLighting.ProjectDiffuseSh9(
                    environment,
                    scene.EnvironmentScale,
                    scene.EnvironmentRotationRadians,
                    shSpan);
            }
            else
            {
                SkyShProjector.Project(in _cachedSky, groundAlbedo, _cachedRadianceScale, shSpan, out _cachedGroundRadiance);
            }
        }

        if (skyModelDirty || shDirty)
        {
            _lastSunToward = sunToward;
            _lastTurbidity = turbidity;
            _lastSkyIntensity = skyIntensity;
            _lastSunIntensity = sunIntensity;
            _lastGroundAlbedo = groundAlbedo;
            _lastSunPhotometryMode = sunPhotometryMode;
            _skyInitialized = true;
        }

        if (environmentDirty || (scene.Environment is null && skyModelDirty))
        {
            IblDirty = true;
        }

        _lastEnvironment = scene.Environment;
        _lastEnvironmentScale = scene.EnvironmentScale;
        _lastEnvironmentRotationRadians = scene.EnvironmentRotationRadians;
        _environmentInitialized = true;

        block.SkySh9 = _cachedSh9;
        block.PerezA = new Vector4(_cachedSky.PerezA, 0.0f);
        block.PerezB = new Vector4(_cachedSky.PerezB, 0.0f);
        block.PerezC = new Vector4(_cachedSky.PerezC, 0.0f);
        block.PerezD = new Vector4(_cachedSky.PerezD, 0.0f);
        block.PerezE = new Vector4(_cachedSky.PerezE, 0.0f);
        block.ZenithYxy = new Vector4(_cachedSky.ZenithYxy, _cachedRadianceScale * _cachedSky.TwilightFade);
        block.SunToward = new Vector4(_cachedSky.SunToward, SunAngularCosine);
        block.GroundRadiance = new Vector4(_cachedGroundRadiance, 0.0f);
        bool hasBakedLightmap = scene.BakedLightmap is not null;
        bool enableProbeGi = options.EnableProbeGi && !hasBakedLightmap;

        block.SkyParams = new Vector4(
            5.0f,
            System.Math.Max(0.0f, scene.Sky.IblIntensity),
            (enableProbeGi || hasBakedLightmap) ? 1.0f : 0.0f,
            skyIntensity);

        // 3. Probe GI volume layout + light-aligned RSM orthographic projection
        (GiDimX, GiDimY, GiDimZ) = IrradianceVolumeLayout.ComputeDimensions(in scene.GiVolume);
        (GiAtlasWidth, GiAtlasHeight) = IrradianceVolumeLayout.AtlasSize(GiDimX, GiDimY, GiDimZ);
        float spacing = System.Math.Max(0.1f, scene.GiVolume.Spacing);
        block.GiGridOrigin = new Vector4(scene.GiVolume.Min, spacing);
        block.GiGridDims = hasBakedLightmap
            ? new Vector4(
                scene.BakedLightmap!.Width,
                scene.BakedLightmap.Height,
                1.0f / scene.BakedLightmap.Width,
                1.0f / scene.BakedLightmap.Height)
            : new Vector4(GiDimX, GiDimY, GiDimZ, 1.0f / spacing);

        BuildRsmMatrix(in scene.GiVolume, in Cascades.LightView, options.RsmSize, options.ShadowCasterExtension);

        // Feature flags (TexIndices.X/Y/Z and RsmTexIndices are populated by RendererSubsystem before upload)
        uint flags = 0;
        if (scene.SunLight.CastsShadows)
        {
            flags |= 1u;
        }

        if (options.EnableSky)
        {
            flags |= 2u;
        }

        if (enableProbeGi)
        {
            flags |= 4u;
        }

        if (options.EnableSsao)
        {
            flags |= 8u;
        }

        if (hasBakedLightmap)
        {
            flags |= 16u;
        }

        block.TexIndices = new UInt4(uint.MaxValue, uint.MaxValue, uint.MaxValue, flags);
        block.RsmTexIndices = new UInt4(uint.MaxValue, uint.MaxValue, uint.MaxValue, options.RsmSize);

        // 4. Local point and spot lights (up to 1,024; points packed first, then spots)
        int localLightTotal = 0;
        for (int p = 0; p < scene.PointLightCount; p++)
        {
            ref readonly var pl = ref scene.PointLights[p];
            Vector3 color = pl.Color;
            Vector4 directionAndType = Vector4.Zero;
            if (pl.PhotometryMode == LightPhotometryMode.Physical)
            {
                color = Photometry.ValidatePhysicalLocal(
                    pl.Position,
                    Vector3.Zero,
                    pl.Range,
                    pl.Intensity,
                    pl.Color,
                    pl.ColorTemperatureKelvin,
                    pl.SourceRadiusMeters,
                    isSpot: false,
                    innerCosAngle: 0.0f,
                    outerCosAngle: 0.0f);
                directionAndType = new Vector4(
                    pl.SourceRadiusMeters,
                    0.0f,
                    0.0f,
                    pl.UseRangeAttenuation ? 4.0f : 2.0f);
            }
            else if (pl.PhotometryMode != LightPhotometryMode.Legacy)
            {
                throw new ArgumentOutOfRangeException(nameof(scene), "Point light photometry mode is unsupported.");
            }

            LocalLightStaging[localLightTotal++] = new LocalLightGpuData
            {
                PositionAndRange = new Vector4(pl.Position, pl.Range),
                ColorAndIntensity = new Vector4(color, pl.Intensity),
                DirectionAndType = directionAndType,
                Controls = new Vector4(pl.LightLinkMask, 0f, 0f, 0f),
                SpotAngles = new Vector4(0f, 0f, -1f, 0f)
            };
        }

        int spotBaseOffset = localLightTotal;
        int packedSpotCount = scene.SpotLightCount;
        for (int s = 0; s < packedSpotCount; s++)
        {
            ref readonly var sl = ref scene.SpotLights[s];
            Vector3 color = sl.Color;
            bool physical = sl.PhotometryMode == LightPhotometryMode.Physical;
            if (physical)
            {
                color = Photometry.ValidatePhysicalLocal(
                    sl.Position,
                    sl.Direction,
                    sl.Range,
                    sl.Intensity,
                    sl.Color,
                    sl.ColorTemperatureKelvin,
                    sl.SourceRadiusMeters,
                    isSpot: true,
                    innerCosAngle: sl.InnerCosAngle,
                    outerCosAngle: sl.OuterCosAngle);
            }
            else if (sl.PhotometryMode != LightPhotometryMode.Legacy)
            {
                throw new ArgumentOutOfRangeException(nameof(scene), "Spot light photometry mode is unsupported.");
            }

            LocalLightStaging[localLightTotal++] = new LocalLightGpuData
            {
                PositionAndRange = new Vector4(sl.Position, sl.Range),
                ColorAndIntensity = new Vector4(color, sl.Intensity),
                Controls = new Vector4(sl.LightLinkMask, 0f, 0f, 0f),
                DirectionAndType = new Vector4(
                    sl.Direction,
                    physical ? (sl.UseRangeAttenuation ? 5.0f : 3.0f) : 1.0f),
                SpotAngles = new Vector4(
                    sl.InnerCosAngle,
                    sl.OuterCosAngle,
                    -1f,
                    physical ? sl.SourceRadiusMeters : sl.ShadowBias)
            };
        }
        for (int a = 0; a < scene.AreaLightCount; a++)
        {
            ref readonly var areaLight = ref scene.AreaLights[a];
            AreaSampleOffsets[a] = localLightTotal;
            Vector3 color = areaLight.ValidateAndGetColor();
            for (int sampleIndex = 0; sampleIndex < areaLight.SampleCount; sampleIndex++)
            {
                AreaLightSample sample = areaLight.SampleValidatedSurface(sampleIndex);
                LocalLightStaging[localLightTotal++] = new LocalLightGpuData
                {
                    PositionAndRange = new Vector4(sample.Position, areaLight.Range),
                    ColorAndIntensity = new Vector4(color, areaLight.RadianceNits * sample.SampleArea),
                    DirectionAndType = new Vector4(sample.Normal, areaLight.TwoSided ? 7f : 6f),
                    SpotAngles = new Vector4(
                        areaLight.Shape == AreaLightShape.Rectangle ? sample.Tangent : new Vector3(-1f),
                        areaLight.MinimumDistanceMeters),
                    Controls = new Vector4(
                        areaLight.LightLinkMask,
                        sample.PatchWidthMeters,
                        sample.PatchHeightMeters,
                        areaLight.Shape == AreaLightShape.Rectangle ? 1f : 0f)
                };
            }
        }
        LocalLightCount = localLightTotal;

        // 5. Deterministic shared, budgeted shadow residency for spot, point, and area lights.
        uint localAtlasSize = ClusterMath.NormalizeLocalShadowAtlasSize(options.LocalShadowAtlasSize);
        int slotBudget = System.Math.Clamp(options.LocalShadowSlotBudget, 1, ClusterMath.MaxSupportedLocalShadowSlots);
        LocalShadowGridSize = ClusterMath.GetLocalShadowGridSize(slotBudget);
        uint localTileSize = System.Math.Max(1u, localAtlasSize / (uint)LocalShadowGridSize);
        int maxSpotShadows = System.Math.Clamp(options.MaxShadowedSpotLights, 0, ClusterMath.MaxSupportedLocalShadowSlots);
        int maxPointShadows = System.Math.Clamp(options.MaxShadowedPointLights, 0, ClusterMath.MaxShadowedPointLights);
        int maxAreaShadows = System.Math.Clamp(options.MaxShadowedAreaLights, 0, scene.AreaLightCount);
        int activeShadows = 0;
        int activeSpotShadows = 0;
        int activePointShadows = 0;
        int activeAreaShadows = 0;
        Span<byte> consideredSpots = stackalloc byte[RenderScene.MaxLocalLights];
        Span<byte> consideredPoints = stackalloc byte[RenderScene.MaxLocalLights];
        Span<byte> consideredAreas = stackalloc byte[RenderScene.MaxLocalLights];
        consideredSpots.Clear();
        consideredPoints.Clear();
        consideredAreas.Clear();
        Matrix4x4 cullingViewProj = cam.UnjitteredViewProjectionMatrix != default
            ? cam.UnjitteredViewProjectionMatrix
            : cam.ViewProjectionMatrix;
        Vector2 cullingMargin = new(
            MathF.Abs(cam.JitterOffset.X) * 2f,
            MathF.Abs(cam.JitterOffset.Y) * 2f);
        FrustumPlanes camFrustum = FrustumPlanes.FromViewProjection(in cullingViewProj, cullingMargin);

        const float twoDegreesRad = 2.0f * MathF.PI / 180.0f;
        const float pointFov = MathF.PI * 0.5f;
        const float areaFov = MathF.PI * 170.0f / 180.0f;
        float pointTexelWidthAtUnitDepth = (2.0f / localTileSize);
        while (!preserveLocalShadowSelection && activeShadows < slotBudget)
        {
            bool found = false;
            int bestKind = int.MaxValue;
            int bestIndex = -1;
            int bestSlotCost = 0;
            float bestScore = float.NegativeInfinity;

            if (activePointShadows < maxPointShadows &&
                activeShadows + ClusterMath.PointShadowFaceCount <= slotBudget)
            {
                for (int p = 0; p < scene.PointLightCount; p++)
                {
                    if (consideredPoints[p] != 0)
                    {
                        continue;
                    }

                    ref readonly var pl = ref scene.PointLights[p];
                    if (!pl.CastShadows || pl.Range <= 0f || pl.Intensity <= 0f ||
                        !camFrustum.IntersectsSphere(pl.Position, pl.Range))
                    {
                        continue;
                    }

                    float score = ClusterMath.ComputePointShadowScore(cam.Position, pl.Position, pl.Intensity, pl.Range);
                    if (IsHigherShadowPriority(score, 1, p, bestScore, bestKind, bestIndex))
                    {
                        found = true;
                        bestKind = 1;
                        bestIndex = p;
                        bestSlotCost = ClusterMath.PointShadowFaceCount;
                        bestScore = score;
                    }
                }
            }

            if (activeSpotShadows < maxSpotShadows && activeShadows < slotBudget)
            {
                for (int s = 0; s < packedSpotCount; s++)
                {
                    if (consideredSpots[s] != 0)
                    {
                        continue;
                    }

                    ref readonly var sl = ref scene.SpotLights[s];
                    if (!sl.CastShadows || sl.Range <= 0f || sl.Intensity <= 0f ||
                        !camFrustum.IntersectsSphere(sl.Position, sl.Range))
                    {
                        continue;
                    }

                    float score = ClusterMath.ComputeSpotShadowScore(cam.Position, sl.Position, sl.Intensity, sl.Range);
                    if (IsHigherShadowPriority(score, 0, s, bestScore, bestKind, bestIndex))
                    {
                        found = true;
                        bestKind = 0;
                        bestIndex = s;
                        bestSlotCost = 1;
                        bestScore = score;
                    }
                }
            }

            if (activeAreaShadows < maxAreaShadows)
            {
                for (int a = 0; a < scene.AreaLightCount; a++)
                {
                    if (consideredAreas[a] != 0)
                    {
                        continue;
                    }

                    ref readonly var area = ref scene.AreaLights[a];
                    int slotsPerSample = area.TwoSided ? 2 : 1;
                    int slotCost = area.SampleCount * slotsPerSample;
                    if (!area.CastShadows || area.Range <= 0f || area.RadianceNits <= 0f ||
                        slotCost > slotBudget - activeShadows ||
                        !camFrustum.IntersectsSphere(area.Position, area.Range))
                    {
                        continue;
                    }

                    float score = ClusterMath.ComputeSpotShadowScore(
                        cam.Position, area.Position, area.RadianceNits * area.AreaMetersSquared, area.Range);
                    if (IsHigherShadowPriority(score, 2, a, bestScore, bestKind, bestIndex))
                    {
                        found = true;
                        bestKind = 2;
                        bestIndex = a;
                        bestSlotCost = slotCost;
                        bestScore = score;
                    }
                }
            }

            if (!found)
            {
                break;
            }

            if (bestKind == 1)
            {
                consideredPoints[bestIndex] = 1;
                ref readonly var pl = ref scene.PointLights[bestIndex];
                int baseSlot = activeShadows;
                LocalLightStaging[bestIndex].SpotAngles.Z = baseSlot;
                float pointNear = MathF.Max(0.05f, 0.01f * pl.Range);
                float pointFar = MathF.Max(pointNear + 0.1f, pl.Range);
                float pointWorldBias = pl.ShadowBias > 0.0f ? pl.ShadowBias : 0.005f;
                Matrix4x4 pointProjection = Matrix4x4.CreatePerspectiveFieldOfView(pointFov, 1.0f, pointNear, pointFar);
                for (int face = 0; face < ClusterMath.PointShadowFaceCount; face++)
                {
                    int slot = baseSlot + face;
                    Vector3 direction = ClusterMath.GetPointShadowFaceDirection(face);
                    Vector3 faceUp = ClusterMath.GetPointShadowFaceUp(face);
                    Matrix4x4 pointView = Matrix4x4.CreateLookAt(pl.Position, pl.Position + direction, faceUp);
                    Matrix4x4 pointViewProj = pointView * pointProjection;
                    LocalShadowViewProj[slot] = pointViewProj;
                    LocalShadowStaging[slot] = new LocalShadowGpuData
                    {
                        ViewProj = Matrix4x4.Transpose(pointViewProj),
                        AtlasRect = GetLocalShadowAtlasRect(slot, LocalShadowGridSize, localAtlasSize),
                        DepthParams = new Vector4(pointNear, pointFar, pointTexelWidthAtUnitDepth, pointWorldBias)
                    };
                }

                activePointShadows++;
                activeShadows += bestSlotCost;
                continue;
            }

            if (bestKind == 0)
            {
                consideredSpots[bestIndex] = 1;
                ref readonly var selectedSpot = ref scene.SpotLights[bestIndex];
                int spotSlot = activeShadows;
                Vector3 dir = selectedSpot.Direction.LengthSquared() > 1e-8f
                    ? Vector3.Normalize(selectedSpot.Direction)
                    : -Vector3.UnitY;
                Vector3 up = MathF.Abs(Vector3.Dot(dir, Vector3.UnitY)) > 0.99f
                    ? Vector3.UnitZ
                    : Vector3.UnitY;
                Matrix4x4 view = Matrix4x4.CreateLookAt(selectedSpot.Position, selectedSpot.Position + dir, up);
                float outerCos = System.Math.Clamp(selectedSpot.OuterCosAngle, -0.999f, 0.9999f);
                float fov = MathF.Min(MathF.PI * 0.95f, 2.0f * MathF.Acos(outerCos) + twoDegreesRad);
                float zNear = MathF.Max(0.05f, 0.01f * selectedSpot.Range);
                float zFar = MathF.Max(zNear + 0.1f, selectedSpot.Range);
                Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, 1.0f, zNear, zFar);
                Matrix4x4 vp = view * proj;
                LocalShadowViewProj[spotSlot] = vp;
                LocalLightStaging[spotBaseOffset + bestIndex].SpotAngles.Z = spotSlot;
                float texelWidthAtUnitDepth = (2.0f * MathF.Tan(fov * 0.5f)) / localTileSize;
                float spotWorldBias = selectedSpot.ShadowBias > 0.0f ? selectedSpot.ShadowBias : 0.005f;
                LocalShadowStaging[spotSlot] = new LocalShadowGpuData
                {
                    ViewProj = Matrix4x4.Transpose(vp),
                    AtlasRect = GetLocalShadowAtlasRect(spotSlot, LocalShadowGridSize, localAtlasSize),
                    DepthParams = new Vector4(zNear, zFar, texelWidthAtUnitDepth, spotWorldBias)
                };
                activeSpotShadows++;
                activeShadows++;
                continue;
            }

            consideredAreas[bestIndex] = 1;
            ref readonly var selectedArea = ref scene.AreaLights[bestIndex];
            int areaSampleStart = AreaSampleOffsets[bestIndex];
            int slotsPerSampleForArea = selectedArea.TwoSided ? 2 : 1;
            float areaNear = MathF.Max(0.05f, 0.01f * selectedArea.Range);
            float areaFar = MathF.Max(areaNear + 0.1f, selectedArea.Range);
            float areaTexelWidthAtUnitDepth = (2.0f * MathF.Tan(areaFov * 0.5f)) / localTileSize;
            Matrix4x4 areaProjection = Matrix4x4.CreatePerspectiveFieldOfView(areaFov, 1.0f, areaNear, areaFar);
            for (int sampleIndex = 0; sampleIndex < selectedArea.SampleCount; sampleIndex++)
            {
                AreaLightSample sample = selectedArea.SampleValidatedSurface(sampleIndex);
                int baseSlot = activeShadows + sampleIndex * slotsPerSampleForArea;
                LocalLightStaging[areaSampleStart + sampleIndex].Controls.W = 2f + baseSlot * 2f +
                    (selectedArea.Shape == AreaLightShape.Rectangle ? 1f : 0f);
                for (int side = 0; side < slotsPerSampleForArea; side++)
                {
                    int slot = baseSlot + side;
                    Vector3 direction = side == 0 ? sample.Normal : -sample.Normal;
                    Vector3 up = MathF.Abs(Vector3.Dot(direction, Vector3.UnitY)) > 0.99f
                        ? Vector3.UnitZ
                        : Vector3.UnitY;
                    Matrix4x4 view = Matrix4x4.CreateLookAt(sample.Position, sample.Position + direction, up);
                    Matrix4x4 vp = view * areaProjection;
                    LocalShadowViewProj[slot] = vp;
                    LocalShadowStaging[slot] = new LocalShadowGpuData
                    {
                        ViewProj = Matrix4x4.Transpose(vp),
                        AtlasRect = GetLocalShadowAtlasRect(slot, LocalShadowGridSize, localAtlasSize),
                        DepthParams = new Vector4(areaNear, areaFar, areaTexelWidthAtUnitDepth, 0.005f)
                    };
                }
            }

            activeAreaShadows++;
            activeShadows += bestSlotCost;
        }

        if (preserveLocalShadowSelection)
        {
            if (!_hasPreservedLocalShadowSelection ||
                _preservedLocalLightCount != LocalLightCount ||
                _preservedLocalShadowSlotBudget != slotBudget ||
                _preservedLocalShadowAtlasSize != localAtlasSize ||
                _preservedLocalShadowGridSize != LocalShadowGridSize)
            {
                throw new InvalidOperationException(
                    "A per-view lighting rebuild cannot change the shared BeforeViews local-shadow selection.");
            }

            for (int i = 0; i < LocalLightCount; i++)
            {
                LocalLightStaging[i].SpotAngles.Z = _preservedSpotShadowSlots[i];
                LocalLightStaging[i].Controls.W = _preservedAreaShadowSlots[i];
            }

            activeShadows = _preservedLocalShadowCount;
        }
        else
        {
            _preservedLocalLightCount = LocalLightCount;
            _preservedLocalShadowCount = activeShadows;
            _preservedLocalShadowSlotBudget = slotBudget;
            _preservedLocalShadowAtlasSize = localAtlasSize;
            _preservedLocalShadowGridSize = LocalShadowGridSize;
            for (int i = 0; i < LocalLightCount; i++)
            {
                _preservedSpotShadowSlots[i] = LocalLightStaging[i].SpotAngles.Z;
                _preservedAreaShadowSlots[i] = LocalLightStaging[i].Controls.W;
            }
            _hasPreservedLocalShadowSelection = true;
        }
        ActiveLocalShadowCount = activeShadows;

        // 6. Clustered lighting & local shadow atlas constants (bindless indices populated by SceneDrawDispatcher)
        ClusterMath.ComputeZParams(
            cam.NearPlane,
            cam.FarPlane,
            options.ClusterMaxDistance,
            out float clusterNear,
            out float clusterFar,
            out float sliceScale,
            out float sliceBias);
        block.ClusterZParams = new Vector4(sliceScale, sliceBias, clusterNear, clusterFar);
        block.ClusterDims = new UInt4(ClusterMath.GridX, ClusterMath.GridY, ClusterMath.GridZ, (uint)LocalLightCount);
        block.ClusterBuffers = new UInt4(uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue);

        block.LocalShadowParams = new Vector4(localAtlasSize, 1.0f / localAtlasSize, scene.ShadowSoftnessTexels, activeShadows);
        block.LocalShadowTex = new UInt4(uint.MaxValue, uint.MaxValue, 0u, scene.EnableContactShadows ? 1u : 0u);
    }

    private void BuildRsmMatrix(in IrradianceVolumeDesc vol, in Matrix4x4 lightView, uint rsmSize, float casterExt)
    {
        uint res = System.Math.Max(32u, rsmSize);
        Vector3 min = vol.Min;
        Vector3 max = vol.Max;
        Vector3 centerWorld = 0.5f * (min + max);
        Vector3 halfExt = 0.5f * (max - min);
        float radius = MathF.Ceiling(halfExt.Length() * 16.0f) / 16.0f;
        if (radius < 1.0f)
        {
            radius = 1.0f;
        }

        Vector3 c = Vector3.Transform(centerWorld, lightView);
        float texelSize = (2.0f * radius) / res;
        float invTexel = res / (2.0f * radius);
        c.X = MathF.Floor(c.X * invTexel) * texelSize;
        c.Y = MathF.Floor(c.Y * invTexel) * texelSize;

        float zNear = -(c.Z + radius + casterExt);
        float zFar = -(c.Z - radius);
        Matrix4x4 proj = Matrix4x4.CreateOrthographicOffCenter(c.X - radius, c.X + radius, c.Y - radius, c.Y + radius, zNear, zFar);
        RsmViewProj = lightView * proj;
        RsmTexelArea = texelSize * texelSize;
    }

    private static bool IsHigherShadowPriority(
        float score,
        int kind,
        int index,
        float otherScore,
        int otherKind,
        int otherIndex)
    {
        if (score != otherScore)
        {
            return score > otherScore;
        }

        return kind < otherKind || (kind == otherKind && (otherIndex < 0 || index < otherIndex));
    }

    private static Vector4 GetLocalShadowAtlasRect(int slot, int gridSize, uint atlasSize)
    {
        uint tileSize = System.Math.Max(1u, atlasSize / (uint)gridSize);
        int tileX = slot % gridSize;
        int tileY = slot / gridSize;
        float invAtlasSize = 1.0f / atlasSize;
        return new Vector4(tileX * tileSize * invAtlasSize, tileY * tileSize * invAtlasSize,
            tileSize * invAtlasSize, tileSize * invAtlasSize);
    }
}
