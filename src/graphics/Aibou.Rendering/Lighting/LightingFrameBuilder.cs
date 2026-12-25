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
    public readonly LocalLightGpuData[] LocalLightStaging = new LocalLightGpuData[RenderScene.MaxLocalLights];
    public readonly LocalShadowGpuData[] LocalShadowStaging = new LocalShadowGpuData[ClusterMath.MaxLocalShadowSlots];
    public readonly Matrix4x4[] LocalShadowViewProj = new Matrix4x4[ClusterMath.MaxLocalShadowSlots];

    /// <summary>
    /// Updates all per-frame lighting parameters and populates <paramref name="block"/> in place.
    /// </summary>
    public void Build(RenderScene scene, RendererOptions options, ref LightingConstantBlock block)
    {
        scene.ValidateFrameCapacities();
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
        block.SkyParams = new Vector4(
            5.0f,
            System.Math.Max(0.0f, scene.Sky.IblIntensity),
            options.EnableProbeGi ? 1.0f : 0.0f,
            skyIntensity);

        // 3. Probe GI volume layout + light-aligned RSM orthographic projection
        (GiDimX, GiDimY, GiDimZ) = IrradianceVolumeLayout.ComputeDimensions(in scene.GiVolume);
        (GiAtlasWidth, GiAtlasHeight) = IrradianceVolumeLayout.AtlasSize(GiDimX, GiDimY, GiDimZ);
        float spacing = System.Math.Max(0.1f, scene.GiVolume.Spacing);
        block.GiGridOrigin = new Vector4(scene.GiVolume.Min, spacing);
        block.GiGridDims = new Vector4(GiDimX, GiDimY, GiDimZ, 1.0f / spacing);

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

        if (options.EnableProbeGi)
        {
            flags |= 4u;
        }

        if (options.EnableSsao)
        {
            flags |= 8u;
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
        LocalLightCount = localLightTotal;

        // 5. Deterministic shadowed spot light selection (top N <= 16 intersecting camera frustum, 0 B alloc)
        uint localAtlasSize = ClusterMath.NormalizeLocalShadowAtlasSize(options.LocalShadowAtlasSize);
        uint localTileSize = localAtlasSize / 4u;
        int maxShadows = System.Math.Clamp(options.MaxShadowedSpotLights, 0, ClusterMath.MaxLocalShadowSlots);
        int activeShadows = 0;
        if (maxShadows > 0 && packedSpotCount > 0)
        {
            Span<int> selectedSpots = stackalloc int[ClusterMath.MaxLocalShadowSlots];
            Span<float> selectedScores = stackalloc float[ClusterMath.MaxLocalShadowSlots];
            Matrix4x4 cullingViewProj = cam.UnjitteredViewProjectionMatrix != default
                ? cam.UnjitteredViewProjectionMatrix
                : cam.ViewProjectionMatrix;
            Vector2 cullingMargin = new(
                MathF.Abs(cam.JitterOffset.X) * 2f,
                MathF.Abs(cam.JitterOffset.Y) * 2f);
            FrustumPlanes camFrustum = FrustumPlanes.FromViewProjection(in cullingViewProj, cullingMargin);

            for (int s = 0; s < packedSpotCount; s++)
            {
                ref readonly var sl = ref scene.SpotLights[s];
                if (!sl.CastShadows || sl.Range <= 0f || sl.Intensity <= 0f)
                {
                    continue;
                }

                if (!camFrustum.IntersectsSphere(sl.Position, sl.Range))
                {
                    continue;
                }

                float score = ClusterMath.ComputeSpotShadowScore(cam.Position, sl.Position, sl.Intensity, sl.Range);
                int insertAt = activeShadows;
                for (int k = 0; k < activeShadows; k++)
                {
                    if (score > selectedScores[k] || (score == selectedScores[k] && s < selectedSpots[k]))
                    {
                        insertAt = k;
                        break;
                    }
                }

                if (insertAt >= maxShadows)
                {
                    continue;
                }

                int newCount = activeShadows < maxShadows ? activeShadows + 1 : maxShadows;
                for (int k = newCount - 1; k > insertAt; k--)
                {
                    selectedSpots[k] = selectedSpots[k - 1];
                    selectedScores[k] = selectedScores[k - 1];
                }
                selectedSpots[insertAt] = s;
                selectedScores[insertAt] = score;
                activeShadows = newCount;
            }

            const float twoDegreesRad = 2.0f * MathF.PI / 180.0f;
            for (int slot = 0; slot < activeShadows; slot++)
            {
                int spotIdx = selectedSpots[slot];
                ref readonly var sl = ref scene.SpotLights[spotIdx];
                LocalLightStaging[spotBaseOffset + spotIdx].SpotAngles.Z = slot;

                Vector3 dir = sl.Direction.LengthSquared() > 1e-8f
                    ? Vector3.Normalize(sl.Direction)
                    : -Vector3.UnitY;
                Vector3 up = MathF.Abs(Vector3.Dot(dir, Vector3.UnitY)) > 0.99f
                    ? Vector3.UnitZ
                    : Vector3.UnitY;
                Matrix4x4 view = Matrix4x4.CreateLookAt(sl.Position, sl.Position + dir, up);
                float outerCos = System.Math.Clamp(sl.OuterCosAngle, -0.999f, 0.9999f);
                float fov = MathF.Min(MathF.PI * 0.95f, 2.0f * MathF.Acos(outerCos) + twoDegreesRad);
                float zNear = MathF.Max(0.05f, 0.01f * sl.Range);
                float zFar = MathF.Max(zNear + 0.1f, sl.Range);
                Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, 1.0f, zNear, zFar);
                Matrix4x4 vp = view * proj;
                LocalShadowViewProj[slot] = vp;

                int tileX = slot & 3;
                int tileY = slot >> 2;
                float texelWidthAtUnitDepth = (2.0f * MathF.Tan(fov * 0.5f)) / localTileSize;
                float worldBias = sl.ShadowBias > 0.0f ? sl.ShadowBias : 0.005f;
                LocalShadowStaging[slot] = new LocalShadowGpuData
                {
                    ViewProj = Matrix4x4.Transpose(vp),
                    AtlasRect = new Vector4(tileX * 0.25f, tileY * 0.25f, 0.25f, 0.25f),
                    DepthParams = new Vector4(zNear, zFar, texelWidthAtUnitDepth, worldBias)
                };
            }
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

        block.LocalShadowParams = new Vector4(localAtlasSize, 1.0f / localAtlasSize, 0.005f, activeShadows);
        block.LocalShadowTex = new UInt4(uint.MaxValue, 0u, 0u, 0u);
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
}
