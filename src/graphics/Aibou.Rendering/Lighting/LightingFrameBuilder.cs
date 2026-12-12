using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Rendering.Lighting;

/// <summary>
/// Builds the per-frame <see cref="LightingConstantBlock"/>, cascaded shadow matrices, Preetham sky SH9 coefficients, and RSM projection matrix without steady-state heap allocations.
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

    /// <summary>
    /// Updates all per-frame lighting parameters and populates <paramref name="block"/> in place.
    /// </summary>
    public void Build(RenderScene scene, RendererOptions options, ref LightingConstantBlock block)
    {
        ref readonly var cam = ref scene.Camera;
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
        float sunIntensity = System.Math.Max(0.0f, scene.SunLight.Intensity);
        Vector3 groundAlbedo = scene.Sky.GroundAlbedo;

        bool skyDirty = !_skyInitialized
            || Vector3.Dot(sunToward, _lastSunToward) < DirtyAngleCosThreshold
            || MathF.Abs(turbidity - _lastTurbidity) > 1e-4f
            || MathF.Abs(skyIntensity - _lastSkyIntensity) > 1e-4f
            || MathF.Abs(sunIntensity - _lastSunIntensity) > 1e-4f
            || Vector3.DistanceSquared(groundAlbedo, _lastGroundAlbedo) > 1e-6f;

        if (skyDirty)
        {
            _cachedSky = PreethamSkyModel.Compute(sunToward, turbidity);
            float yZenith = System.Math.Max(_cachedSky.ZenithYxy.X, 0.001f);
            _cachedRadianceScale = skyIntensity * (sunIntensity / 2.4f) / yZenith;

            Span<Vector4> shSpan = MemoryMarshal.CreateSpan(ref _cachedSh9[0], 9);
            SkyShProjector.Project(in _cachedSky, groundAlbedo, _cachedRadianceScale, shSpan, out _cachedGroundRadiance);

            _lastSunToward = sunToward;
            _lastTurbidity = turbidity;
            _lastSkyIntensity = skyIntensity;
            _lastSunIntensity = sunIntensity;
            _lastGroundAlbedo = groundAlbedo;
            _skyInitialized = true;
            IblDirty = true;
        }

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
        if (scene.SunLight.CastsShadows) flags |= 1u;
        if (options.EnableSky) flags |= 2u;
        if (options.EnableProbeGi) flags |= 4u;
        if (options.EnableSsao) flags |= 8u;
        block.TexIndices = new UInt4(uint.MaxValue, uint.MaxValue, uint.MaxValue, flags);
        block.RsmTexIndices = new UInt4(uint.MaxValue, uint.MaxValue, uint.MaxValue, options.RsmSize);

        // 4. Local point and spot lights (uploaded once per frame in LightingConstants)
        int localLightTotal = 0;
        int ptCount = System.Math.Min(scene.PointLightCount, RenderScene.MaxLocalLights);
        for (int p = 0; p < ptCount && localLightTotal < RenderScene.MaxLocalLights; p++)
        {
            ref readonly var pl = ref scene.PointLights[p];
            block.LocalLights[localLightTotal++] = new LocalLightGpuData
            {
                PositionAndRange = new Vector4(pl.Position, pl.Range),
                ColorAndIntensity = new Vector4(pl.Color, pl.Intensity),
                DirectionAndType = Vector4.Zero,
                SpotAngles = Vector4.Zero
            };
        }

        int spCount = System.Math.Min(scene.SpotLightCount, RenderScene.MaxLocalLights);
        for (int s = 0; s < spCount && localLightTotal < RenderScene.MaxLocalLights; s++)
        {
            ref readonly var sl = ref scene.SpotLights[s];
            block.LocalLights[localLightTotal++] = new LocalLightGpuData
            {
                PositionAndRange = new Vector4(sl.Position, sl.Range),
                ColorAndIntensity = new Vector4(sl.Color, sl.Intensity),
                DirectionAndType = new Vector4(sl.Direction, 1f),
                SpotAngles = new Vector4(sl.InnerCosAngle, sl.OuterCosAngle, 0f, 0f)
            };
        }
        LocalLightCount = localLightTotal;
    }

    private void BuildRsmMatrix(in IrradianceVolumeDesc vol, in Matrix4x4 lightView, uint rsmSize, float casterExt)
    {
        uint res = System.Math.Max(32u, rsmSize);
        Vector3 min = vol.Min;
        Vector3 max = vol.Max;
        Vector3 centerWorld = 0.5f * (min + max);
        Vector3 halfExt = 0.5f * (max - min);
        float radius = MathF.Ceiling(halfExt.Length() * 16.0f) / 16.0f;
        if (radius < 1.0f) radius = 1.0f;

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
