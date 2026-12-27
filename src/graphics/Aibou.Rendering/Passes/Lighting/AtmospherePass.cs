using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Modules;
using Aibou.RHI;
using Aibou.Shaders;

namespace Aibou.Rendering.Passes;

internal sealed class AtmospherePass : IRenderPass, IManagedPipelinePass
{
    private const int Slots = RendererResourceSet.FrameSlotCount;
    private const int Views = ScreenViewCollection.MaxViews + 1;
    private const int Header = 38;
    private readonly Vector4[] _data = new Vector4[Header + 4 * AtmosphereSettings.MaxVolumes];
    private readonly RHIBufferHandle[] _uploads = new RHIBufferHandle[Views * Slots];
    private readonly ViewState[] _views = new ViewState[Views];
    private RenderGraphResourceId _depth, _hdr, _shadow, _current, _previous;
    private IRHIDevice? _device;
    private RHIPipelineHandle _pipeline;

    private struct ViewState
    {
        internal CameraState Camera;
        internal ulong Frame;
        internal uint Width, Height;
        internal int Revision;
        internal uint ResetVersion;
        internal Vector3 Sun;
        internal Vector3 Direct;
        internal Vector3 Offset;
        internal Aibou.Core.Math.WorldOrigin Origin;
    }

    public string Name => nameof(AtmospherePass);
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => 24;

    internal void ResetHistory() => Array.Clear(_views);

    public void Setup(RenderGraphBuilder builder)
    {
        _depth = builder.FindTexture("NormalDepth");
        _hdr = builder.FindTexture("HdrColor");
        _shadow = builder.FindTexture("ShadowMap");
        (_current, _previous) = builder.DeclareHistoryTexture("AtmosphereHistory",
            new RHITextureDesc(builder.RenderWidth, builder.RenderHeight, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.ShaderResource | RHITextureUsage.UnorderedAccess, DebugName: "AtmosphereHistory"));
        builder.UseTexture(_depth, RHIResourceState.ShaderResource);
        builder.UseTexture(_shadow, RHIResourceState.ShaderResource);
        builder.UseTexture(_previous, RHIResourceState.ShaderResource);
        builder.UseTexture(_current, RHIResourceState.UnorderedAccess);
        builder.UseTexture(_hdr, RHIResourceState.UnorderedAccess);
    }

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var cs = AtmosphereShader.Module.CompileShader(device, compiler,
            AtmosphereShader.Entries.AtmosphereCS, "AibouAtmosphereCS");
        var pipeline = device.CreateComputePipeline(new RHIComputePipelineDesc
        {
            ComputeShaderBytecode = cs.Bytecode,
            EntryPoint = "AtmosphereCS",
            DebugName = "AtmosphereCSO"
        });
        Dispose();
        _device = device;
        _pipeline = pipeline;
    }

    public void Execute(RenderGraphContext ctx)
    {
        var settings = ctx.Scene.Atmosphere;
        int view = ctx.ViewIndex + 1;
        ref ViewState previous = ref _views[view];
        if (!settings.Enabled)
        {
            previous = default;
            return;
        }
        settings.Validate();
        var camera = ctx.Scene.Camera;
        var sun = Vector3.Normalize(-ctx.Scene.SunLight.Direction);
        if (!Matrix4x4.Invert(camera.ViewProjectionMatrix, out var inverse) || !float.IsFinite(sun.LengthSquared()))
        {
            throw new InvalidOperationException("Atmosphere rendering requires a valid camera and sun direction.");
        }
        var anchor = ctx.Scene.Origin;
        var offset = settings.Wind * (float)ctx.TotalTimeSeconds - new Vector3((float)anchor.X, (float)anchor.Y, (float)anchor.Z);
        float altitude = camera.Position.Y - settings.SeaLevel;
        var direct = DirectIlluminance(settings, ctx.Scene.SunLight, sun, altitude);
        int revision = PackSettings(settings, sun, direct, altitude);
        _data[13].Y += (float)anchor.Y;
        bool reuse = previous.Frame + 1 == ctx.FrameIndex && previous.Width == ctx.RenderWidth &&
            previous.Height == ctx.RenderHeight && previous.Revision == revision &&
            previous.ResetVersion == ctx.Scene.MotionHistoryResetVersion &&
            previous.Origin == anchor &&
            previous.Camera.ProjectionType == camera.ProjectionType &&
            Vector3.Dot(previous.Sun, sun) > 0.9999f;
        CameraState prior = reuse ? previous.Camera : camera;
        WriteMatrix(0, inverse);
        WriteMatrix(4, prior.ViewProjectionMatrix);
        _data[8] = new(camera.Position, camera.ProjectionType == CameraProjectionType.Orthographic ? camera.NearPlane : 0);
        _data[9] = new(Vector3.Normalize(camera.Target - camera.Position), settings.MaxDistance);
        _data[10] = new(sun, settings.SolarLux);
        float lightChange = Vector3.Distance(previous.Direct, direct) / Math.Max(1f, direct.Length());
        _data[14].Z = Math.Clamp(lightChange + Vector3.Distance(offset, previous.Offset) / settings.CloudScale * 8f +
            Vector3.Distance(previous.Sun, sun) * 40f, 0f, 1f);
        _data[16] = new(offset, settings.HistoryWeight == 0f ? -1f : (ctx.FrameIndex % 16) / 16f);
        _data[17] = new(prior.Position, 0);
        _data[18] = new(Vector3.Normalize(prior.Target - prior.Position), 0);
        ref var cascades = ref ctx.Renderer.LightingBuilder.Cascades;
        _data[19] = cascades.Splits;
        WriteMatrix(20, cascades.ViewProj0);
        WriteMatrix(24, cascades.ViewProj1);
        WriteMatrix(28, cascades.ViewProj2);
        WriteMatrix(32, cascades.ViewProj3);

        var device = ctx.Device;
        ref var upload = ref _uploads[view * Slots + (int)(ctx.FrameIndex % Slots)];
        if (!upload.IsValid)
        {
            upload = device.CreateBuffer(new RHIBufferDesc((ulong)_data.Length * 16, RHIBufferUsage.ShaderResource,
                RHIHeapType.Upload, 16, "AtmosphereData"));
        }
        device.UploadBufferData<Vector4>(upload, _data.AsSpan(0, checked(Header + settings.Volumes.Count * 4)));
        var constants = new AtmosphereShader.ConstantsData
        {
            Width = ctx.RenderWidth,
            Height = ctx.RenderHeight,
            DataIndex = device.GetBindlessIndex(upload).Index,
            DepthIndex = device.GetBindlessIndex(ctx.GetTexture(_depth)).Index,
            ShadowIndex = device.GetBindlessIndex(ctx.GetTexture(_shadow)).Index,
            PreviousIndex = device.GetBindlessIndex(ctx.GetTexture(_previous)).Index,
            CurrentIndex = device.GetBindlessUavIndex(ctx.GetTexture(_current)).Index,
            HdrIndex = device.GetBindlessUavIndex(ctx.GetTexture(_hdr)).Index,
            Steps = (uint)settings.Steps,
            VolumeCount = (uint)settings.Volumes.Count,
            ShadowTile = ctx.Scene.SunLight.CastsShadows ? Math.Max(64u, ctx.Renderer.Options.ShadowMapSize) : 0u,
            HistoryWeight = reuse ? settings.HistoryWeight : 0f
        };
        ctx.CommandList.SetPipeline(_pipeline);
        ctx.CommandList.SetRootConstants(0, MemoryMarshal.Cast<AtmosphereShader.ConstantsData, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)));
        ctx.CommandList.Dispatch((ctx.RenderWidth + 7) / 8, (ctx.RenderHeight + 7) / 8, 1);
        previous = new ViewState
        {
            Camera = camera, Frame = ctx.FrameIndex, Width = ctx.RenderWidth, Height = ctx.RenderHeight,
            Revision = revision, Sun = sun, Direct = direct, Offset = offset, ResetVersion = ctx.Scene.MotionHistoryResetVersion,
            Origin = anchor
        };
    }

    internal static Vector3 DirectIlluminance(AtmosphereSettings settings, DirectionalLight light, Vector3 sun, float altitude)
    {
        if (sun.Y <= 0f)
        {
            return Vector3.Zero;
        }
        if (light.PhotometryMode == LightPhotometryMode.Physical)
        {
            return Photometry.ValidatePhysicalDirectional(light.Direction, light.Intensity, light.Color,
                light.ColorTemperatureKelvin) * light.Intensity;
        }
        var tr = AtmosphereSky.SunTransmittance(sun.Y, altitude, settings.Aerosol);
        return new Vector3(tr.x, tr.y, tr.z) * settings.SolarLux;
    }

    private int PackSettings(AtmosphereSettings s, Vector3 sun, Vector3 direct, float altitude)
    {
        _data[11] = new(s.SeaLevel, s.Aerosol, s.NightNits, s.Anisotropy);
        _data[12] = new(s.FogAlbedo, s.FogExtinction);
        _data[13] = new(s.FogScaleHeight, s.SeaLevel + s.CloudBase, s.CloudThickness, s.CloudCoverage);
        _data[14] = new(s.CloudScale, s.CloudExtinction, 0f, s.CloudSteps);
        _data[15] = new(direct, s.CloudLightSteps);
        _data[36] = new(s.WaterRadiance, s.WaterExtinction);
        // Representative upper-hemisphere radiance at 30 degrees elevation, away from the solar disc.
        var sky = AtmosphereSky.Radiance(new Float3(0f, 0.5f, 0.8660254f),
            new Float3(MathF.Sqrt(Math.Max(0f, 1f - sun.Y * sun.Y)), sun.Y, 0f), s.SolarLux, altitude, s.Aerosol, 0f);
        _data[37] = new(new Vector3(s.NightNits) + new Vector3(sky.x, sky.y, sky.z) * (0.5f * s.SkyScatterStrength), 0f);
        var hash = new HashCode();
        hash.Add(_data[36]);
        hash.Add(_data[11]);
        hash.Add(_data[12]);
        hash.Add(_data[13]);
        hash.Add(_data[14]);
        hash.Add(s.SolarLux);
        hash.Add(s.CloudLightSteps);
        hash.Add(s.SkyScatterStrength);
        hash.Add(s.MaxDistance);
        hash.Add(s.Steps);
        int index = Header;
        foreach (var volume in s.Volumes)
        {
            hash.Add(volume);
            _data[index++] = new(volume.Center, volume.Extinction);
            _data[index++] = new(volume.HalfExtent, volume.Edge);
            _data[index++] = new(volume.Albedo, volume.NoiseScale);
            _data[index++] = new(volume.NoiseAmount, 0f, 0f, 0f);
        }
        return hash.ToHashCode();
    }

    private void WriteMatrix(int index, in Matrix4x4 m)
    {
        _data[index] = new(m.M11, m.M21, m.M31, m.M41);
        _data[index + 1] = new(m.M12, m.M22, m.M32, m.M42);
        _data[index + 2] = new(m.M13, m.M23, m.M33, m.M43);
        _data[index + 3] = new(m.M14, m.M24, m.M34, m.M44);
    }

    public void Dispose()
    {
        if (_device is not { } device)
        {
            return;
        }
        foreach (var upload in _uploads)
        {
            if (upload.IsValid)
            {
                device.DestroyBuffer(upload);
            }
        }
        Array.Clear(_uploads);
        ResetHistory();
        device.DestroyPipeline(_pipeline);
        _pipeline = default;
        _device = null;
    }
}
