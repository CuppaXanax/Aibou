using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Physics;
using Aibou.Platform.Web;
using Aibou.Plugin.Jolt;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Aibou.Samples.Shared;
using Aibou.World;

namespace Aibou.Samples.WebDemo;

/// <summary>
/// Browser WebAssembly host entry point exposing Aibou engine lifecycle, SoA ECS swarm, Jolt 3D WASM physics, and per-frame WebGPU rendering to JavaScript.
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class WebDemoApp
{
    private static IAibouHost? _host;
    private static IRhiDevice? _rhi;
    private static EntityWorld? _world;
    private static SwarmSimulationSystem? _swarm;
    private static IPhysicsWorld3D? _physics;
    private static readonly PhysicsTowerSimulation _tower = new();
    private static RhiBufferHandle _cameraBuf;
    private static RhiBufferHandle _instanceBuf;

    private static readonly float[] _cameraData = new float[20];
    private static readonly float[] _instanceData = new float[SwarmSimulationSystem.EntityCount * 20];
    private static float _elapsed;
    private static bool _physicsMode;

    [JSExport]
    public static void Initialize(int width, int height)
    {
        var bridge = new BrowserWebGpuBridge();

        _host = AibouHostBuilder.Create()
            .UseWebPlatform(o =>
            {
                o.Title = "Aibou WebGPU Demo";
                o.Width = (uint)width;
                o.Height = (uint)height;
            })
            .UseWebGpuRhi(o =>
            {
                o.CanvasElementId = "aibou-canvas";
                o.InitialWidth = (uint)width;
                o.InitialHeight = (uint)height;
                o.Bridge = bridge;
            })
            .UsePlugin<JoltPhysicsPlugin>()
            .AddWorld(maxEntities: 2048)
            .Build();

        _host.Start();
        _rhi = _host.Services.GetRequiredService<IRhiDevice>();
        SetFallbackShader(FallbackCubeShader.Wgsl, nameof(FallbackCubeShader.FallbackVS), nameof(FallbackCubeShader.FallbackPS));
        _world = _host.Services.GetRequiredService<EntityWorld>();
        _physics = _host.Services.GetRequiredService<IPhysicsWorld3D>();
        _swarm = SampleSceneSetup.AttachSwarm(_world);

        _cameraBuf = _rhi.CreateBuffer(new RhiBufferDesc(256, RhiBufferUsage.Constant, RhiHeapType.Upload));
        _instanceBuf = _rhi.CreateBuffer(new RhiBufferDesc(
            (ulong)(_instanceData.Length * sizeof(float)),
            RhiBufferUsage.ShaderResource,
            RhiHeapType.Upload,
            80));
    }

    [JSImport("setFallbackShader", "aibouWebGpu")]
    private static partial void SetFallbackShader(string wgsl, string vertexEntry, string fragmentEntry);

    [JSExport]
    public static void SetPattern(int pattern)
    {
        if (pattern == 3)
        {
            _physicsMode = true;
            if (_physics is not null)
                _tower.ResetTower(_physics);
            return;
        }
        _physicsMode = false;
        if (_swarm is not null)
            _swarm.Pattern = pattern;
    }

    [JSExport]
    public static void FireCannonball()
    {
        if (_physics is null || !_physicsMode)
            return;

        _tower.FireCannonball(_physics, SwarmSimulationSystem.EntityCount);
    }

    [JSExport]
    public static void TogglePause()
    {
        if (_physicsMode) _tower.Paused = !_tower.Paused;
        else if (_swarm is not null) _swarm.Paused = !_swarm.Paused;
    }

    [JSExport]
    public static double StepFrame(float dt, float yaw, float pitch, float distance, int width, int height)
    {
        if (_host is null || _rhi is null || _world is null || _swarm is null)
            return 0.0;

        long t0 = Stopwatch.GetTimestamp();
        _elapsed += dt;

        float aspect = MathF.Max(0.1f, (float)width / MathF.Max(1, height));
        var target = _physicsMode ? new Vector3(0f, 4.5f, 0f) : Vector3.Zero;
        var camPos = SampleSceneSetup.ComputeOrbitCameraPosition(target, yaw, pitch, distance, verticalOffset: 1.5f);
        var view = Matrix4x4.CreateLookAt(camPos, target, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.5f, aspect, 0.1f, 150f);
        var viewProj = view * proj;

        MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref viewProj, 1)).CopyTo(_cameraData);
        _cameraData[16] = camPos.X;
        _cameraData[17] = camPos.Y;
        _cameraData[18] = camPos.Z;
        _cameraData[19] = _elapsed;

        int drawCount;
        if (_physicsMode && _physics is not null)
        {
            drawCount = _tower.StepAndWriteInstanceData(_physics, 1f / 60f, _instanceData);
        }
        else
        {
            _host.RunFrames(1);
            drawCount = _swarm.WriteInstanceData(_world, _elapsed, _instanceData);
        }

        _rhi.BeginFrame();
        _rhi.UploadBufferData<float>(_cameraBuf, _cameraData);
        _rhi.UploadBufferData<float>(_instanceBuf, _instanceData.AsSpan(0, drawCount * 20));

        var cmd = _rhi.AcquireCommandList(RhiQueueType.Graphics);
        cmd.ClearRenderTarget(_rhi.GetBackBufferTexture(), new Color4(0.05f, 0.07f, 0.12f, 1.0f));
        cmd.DrawIndexedInstanced(36, (uint)drawCount);
        _rhi.Submit(cmd);
        _rhi.Present();

        return (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
    }

    [JSExport]
    public static int GetEntityCount() => _physicsMode ? _tower.BodyCount : SwarmSimulationSystem.EntityCount;
}

