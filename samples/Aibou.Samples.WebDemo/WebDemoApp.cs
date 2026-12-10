using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Platform.Web;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Aibou.World;

namespace Aibou.Samples.WebDemo;

/// <summary>
/// Browser WebAssembly host entry point exposing Aibou engine lifecycle and per-frame WebGPU rendering to JavaScript.
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class WebDemoApp
{
    private static IAibouHost? _host;
    private static IRhiDevice? _rhi;
    private static Aibou.World.World? _world;
    private static SwarmSimulationSystem? _swarm;
    private static RhiBufferHandle _cameraBuf;
    private static RhiBufferHandle _instanceBuf;

    private static readonly float[] _cameraData = new float[20]; // ViewProj (16) + CameraPos/Time (4)
    private static readonly float[] _instanceData = new float[SwarmSimulationSystem.EntityCount * 20]; // Matrix4x4 (16) + Color (4) per entity
    private static float _elapsed;

    [JSExport]
    public static void Initialize(int width, int height)
    {
        var bridge = new BrowserWebGpuBridge();
        _swarm = new SwarmSimulationSystem();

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
            .AddWorld(maxEntities: 2048)
            .Build();

        _host.Start();
        _rhi = _host.Services.GetRequiredService<IRhiDevice>();
        _world = _host.Services.GetRequiredService<Aibou.World.World>();
        _world.AddSystem(_swarm);
        _swarm.SpawnSwarm(_world);

        _cameraBuf = _rhi.CreateBuffer(new RhiBufferDesc(256, RhiBufferUsage.Constant, RhiHeapType.Upload));
        _instanceBuf = _rhi.CreateBuffer(new RhiBufferDesc(
            (ulong)(_instanceData.Length * sizeof(float)),
            RhiBufferUsage.ShaderResource,
            RhiHeapType.Upload,
            80));
    }

    [JSExport]
    public static void SetPattern(int pattern)
    {
        if (_swarm is not null)
            _swarm.Pattern = pattern;
    }

    [JSExport]
    public static void TogglePause()
    {
        if (_swarm is not null)
            _swarm.Paused = !_swarm.Paused;
    }

    [JSExport]
    public static double StepFrame(float dt, float yaw, float pitch, float distance, int width, int height)
    {
        if (_host is null || _rhi is null || _world is null || _swarm is null)
            return 0.0;

        long t0 = Stopwatch.GetTimestamp();
        _elapsed += dt;

        // 1. Tick Aibou.World SoA ECS simulation in C# WebAssembly
        _host.RunFrames(1);
        _world.Transforms.PropagateWorldMatrices();

        // 2. Pack camera ViewProjection matrix
        float aspect = MathF.Max(0.1f, (float)width / MathF.Max(1, height));
        float cp = MathF.Cos(pitch);
        var camPos = new Vector3(
            MathF.Sin(yaw) * cp * distance,
            MathF.Sin(pitch) * distance + 1.5f,
            MathF.Cos(yaw) * cp * distance);
        var view = Matrix4x4.CreateLookAt(camPos, Vector3.Zero, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.5f, aspect, 0.1f, 150f);
        var viewProj = view * proj;

        MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref viewProj, 1)).CopyTo(_cameraData);
        _cameraData[16] = camPos.X;
        _cameraData[17] = camPos.Y;
        _cameraData[18] = camPos.Z;
        _cameraData[19] = _elapsed;

        // 3. Pack 1,024 SoA world matrices + vibrant per-entity PBR colors
        var entities = _swarm.Entities;
        var transforms = _world.Transforms;
        for (int i = 0; i < entities.Length; i++)
        {
            Matrix4x4 m = transforms.GetWorldMatrix(entities[i].SlotIndex);
            int dst = i * 20;
            MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref m, 1))
                .CopyTo(_instanceData.AsSpan(dst, 16));

            float h = ((float)(i % SwarmSimulationSystem.GridSide) / SwarmSimulationSystem.GridSide + _elapsed * 0.06f) % 1.0f;
            float v = (float)(i / SwarmSimulationSystem.GridSide) / SwarmSimulationSystem.GridSide;
            _instanceData[dst + 16] = 0.45f + 0.50f * MathF.Sin(h * 6.2831f + 0.0f);
            _instanceData[dst + 17] = 0.45f + 0.50f * MathF.Sin(h * 6.2831f + 2.094f);
            _instanceData[dst + 18] = 0.55f + 0.40f * MathF.Sin(v * 6.2831f + 4.188f);
            _instanceData[dst + 19] = 1.0f;
        }

        // 4. Upload buffers & submit frame through WebGpuRhiDevice
        _rhi.BeginFrame();
        _rhi.UploadBufferData<float>(_cameraBuf, _cameraData);
        _rhi.UploadBufferData<float>(_instanceBuf, _instanceData);

        var cmd = _rhi.AcquireCommandList(RhiQueueType.Graphics);
        cmd.ClearRenderTarget(_rhi.GetBackBufferTexture(), new Color4(0.05f, 0.07f, 0.12f, 1.0f));
        cmd.DrawIndexedInstanced(36, (uint)entities.Length);
        _rhi.Submit(cmd);
        _rhi.Present();

        return (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
    }

    [JSExport]
    public static int GetEntityCount() => SwarmSimulationSystem.EntityCount;
}
