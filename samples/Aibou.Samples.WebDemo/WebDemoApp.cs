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
    private static Aibou.World.World? _world;
    private static SwarmSimulationSystem? _swarm;
    private static IPhysicsWorld3D? _physics;
    private static RhiBufferHandle _cameraBuf;
    private static RhiBufferHandle _instanceBuf;

    private static readonly List<(PhysicsBodyHandle Body, Vector3 Scale, Vector3 Color)> _physicsBodies = [];
    private static readonly float[] _cameraData = new float[20];
    private static readonly float[][] _instanceBuffers =
    [
        new float[SwarmSimulationSystem.EntityCount * 20],
        new float[SwarmSimulationSystem.EntityCount * 20]
    ];
    private static volatile int _readBufIdx;
    private static volatile int _publishedCount;
    private static volatile int _requestedPattern;
    private static volatile int _patternChanged;
    private static volatile int _cannonRequests;
    private static volatile int _pausedFlag;
    private static volatile bool _physicsMode;
    private static double _lastSimMs;
    private static float _elapsed;
    private static Thread? _simThread;

    [JSExport]
    public static Task Initialize(int width, int height)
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
            .UsePlugin<JoltPhysicsPlugin>()
            .AddWorld(maxEntities: 2048)
            .Build();

        _host.Start();
        _rhi = _host.Services.GetRequiredService<IRhiDevice>();
        _world = _host.Services.GetRequiredService<Aibou.World.World>();
        _world.AddSystem(_swarm);
        _swarm.SpawnSwarm(_world);

        _cameraBuf = _rhi.CreateBuffer(new RhiBufferDesc(256, RhiBufferUsage.Constant, RhiHeapType.Upload));
        _instanceBuf = _rhi.CreateBuffer(new RhiBufferDesc(
            (ulong)(SwarmSimulationSystem.EntityCount * 20 * sizeof(float)),
            RhiBufferUsage.ShaderResource,
            RhiHeapType.Upload,
            80));

        // Start dedicated Coordinator Web Worker thread so Jolt's pthread pool & Atomics.wait never block the browser UI thread
        _simThread = new Thread(SimulationWorkerLoop) { IsBackground = true, Name = "AibouSimCoordinator" };
        _simThread.Start();
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task SetPattern(int pattern)
    {
        _requestedPattern = pattern;
        Interlocked.Exchange(ref _patternChanged, 1);
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task FireCannonball()
    {
        Interlocked.Increment(ref _cannonRequests);
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task TogglePause()
    {
        Interlocked.Exchange(ref _pausedFlag, _pausedFlag == 0 ? 1 : 0);
        return Task.CompletedTask;
    }

    private static void SimulationWorkerLoop()
    {
        if (_host is null || _world is null || _swarm is null) return;
        _physics = _host.Services.GetRequiredService<IPhysicsWorld3D>();

        while (true)
        {
            long t0 = Stopwatch.GetTimestamp();

            if (Interlocked.Exchange(ref _patternChanged, 0) != 0)
            {
                int pat = _requestedPattern;
                if (pat == 3)
                {
                    _physicsMode = true;
                    ResetJoltTower();
                }
                else
                {
                    _physicsMode = false;
                    _swarm.Pattern = pat;
                }
            }

            while (Interlocked.Decrement(ref _cannonRequests) >= 0)
                SpawnCannonball();
            Interlocked.Exchange(ref _cannonRequests, 0);

            bool paused = _pausedFlag != 0;
            _swarm.Paused = paused;
            if (!paused) _elapsed += 1f / 60f;

            int writeIdx = 1 - _readBufIdx;
            float[] dstBuf = _instanceBuffers[writeIdx];
            int drawCount;

            if (_physicsMode && _physics is not null)
            {
                if (!paused) _physics.Step(1f / 60f);

                drawCount = _physicsBodies.Count;
                for (int i = 0; i < drawCount; i++)
                {
                    var (body, scale, col) = _physicsBodies[i];
                    Vector3 p = _physics.GetPosition(body);
                    Quaternion r = _physics.GetRotation(body);
                    Matrix4x4 m = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(r) * Matrix4x4.CreateTranslation(p);
                    int dst = i * 20;
                    MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref m, 1))
                        .CopyTo(dstBuf.AsSpan(dst, 16));
                    dstBuf[dst + 16] = col.X;
                    dstBuf[dst + 17] = col.Y;
                    dstBuf[dst + 18] = col.Z;
                    dstBuf[dst + 19] = 1.0f;
                }
            }
            else
            {
                _host.RunFrames(1);
                _world.Transforms.PropagateWorldMatrices();

                var entities = _swarm.Entities;
                var transforms = _world.Transforms;
                drawCount = entities.Length;
                for (int i = 0; i < drawCount; i++)
                {
                    Matrix4x4 m = transforms.GetWorldMatrix(entities[i].SlotIndex);
                    int dst = i * 20;
                    MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref m, 1))
                        .CopyTo(dstBuf.AsSpan(dst, 16));

                    float h = ((float)(i % SwarmSimulationSystem.GridSide) / SwarmSimulationSystem.GridSide + _elapsed * 0.06f) % 1.0f;
                    float v = (float)(i / SwarmSimulationSystem.GridSide) / SwarmSimulationSystem.GridSide;
                    dstBuf[dst + 16] = 0.45f + 0.50f * MathF.Sin(h * 6.2831f + 0.0f);
                    dstBuf[dst + 17] = 0.45f + 0.50f * MathF.Sin(h * 6.2831f + 2.094f);
                    dstBuf[dst + 18] = 0.55f + 0.40f * MathF.Sin(v * 6.2831f + 4.188f);
                    dstBuf[dst + 19] = 1.0f;
                }
            }

            _publishedCount = drawCount;
            _readBufIdx = writeIdx;
            _lastSimMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;

            Thread.Sleep(16);
        }
    }

    private static void SpawnCannonball()
    {
        if (_physics is null || !_physicsMode || _physicsBodies.Count >= SwarmSimulationSystem.EntityCount)
            return;

        var startPos = new Vector3(0f, 5.5f, 16f);
        var ball = _physics.CreateBody(RigidBody3DDesc.DynamicSphere(startPos, radius: 1.1f, restitution: 0.35f));
        _physics.SetLinearVelocity(ball, new Vector3(0f, 1.5f, -32f));
        _physicsBodies.Add((ball, new Vector3(2.2f), new Vector3(0.98f, 0.32f, 0.18f)));
    }

    private static void ResetJoltTower()
    {
        if (_physics is null) return;
        for (int i = 0; i < _physicsBodies.Count; i++)
            _physics.DestroyBody(_physicsBodies[i].Body);
        _physicsBodies.Clear();

        var floor = _physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0f, -0.5f, 0f), new Vector3(18f, 0.5f, 18f)));
        _physicsBodies.Add((floor, new Vector3(36f, 1f, 36f), new Vector3(0.20f, 0.25f, 0.34f)));

        for (int y = 0; y < 12; y++)
        {
            for (int z = 0; z < 4; z++)
            {
                for (int x = 0; x < 4; x++)
                {
                    var pos = new Vector3((x - 1.5f) * 1.12f, 0.52f + y * 1.02f, (z - 1.5f) * 1.12f);
                    var crate = _physics.CreateBody(RigidBody3DDesc.DynamicBox(pos, new Vector3(0.5f, 0.5f, 0.5f), restitution: 0.15f, friction: 0.6f));
                    float t = y / 11f;
                    var col = new Vector3(0.25f + 0.65f * t, 0.65f - 0.25f * t, 0.85f - 0.45f * t);
                    _physicsBodies.Add((crate, Vector3.One, col));
                }
            }
        }
    }

    [JSExport]
    public static Task<double> StepFrame(float dt, float yaw, float pitch, float distance, int width, int height)
    {
        if (_rhi is null) return Task.FromResult(0.0);
        int drawCount = _publishedCount;
        if (drawCount <= 0) return Task.FromResult(_lastSimMs);

        float aspect = MathF.Max(0.1f, (float)width / MathF.Max(1, height));
        float cp = MathF.Cos(pitch);
        var target = _physicsMode ? new Vector3(0f, 4.5f, 0f) : Vector3.Zero;
        var camPos = target + new Vector3(
            MathF.Sin(yaw) * cp * distance,
            MathF.Sin(pitch) * distance + 1.5f,
            MathF.Cos(yaw) * cp * distance);
        var view = Matrix4x4.CreateLookAt(camPos, target, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.5f, aspect, 0.1f, 150f);
        var viewProj = view * proj;

        MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref viewProj, 1)).CopyTo(_cameraData);
        _cameraData[16] = camPos.X;
        _cameraData[17] = camPos.Y;
        _cameraData[18] = camPos.Z;
        _cameraData[19] = _elapsed;

        float[] srcBuf = _instanceBuffers[_readBufIdx];

        _rhi.BeginFrame();
        _rhi.UploadBufferData<float>(_cameraBuf, _cameraData);
        _rhi.UploadBufferData<float>(_instanceBuf, srcBuf.AsSpan(0, drawCount * 20));

        var cmd = _rhi.AcquireCommandList(RhiQueueType.Graphics);
        cmd.ClearRenderTarget(_rhi.GetBackBufferTexture(), new Color4(0.05f, 0.07f, 0.12f, 1.0f));
        cmd.DrawIndexedInstanced(36, (uint)drawCount);
        _rhi.Submit(cmd);
        _rhi.Present();

        return Task.FromResult(_lastSimMs);
    }

    [JSExport]
    public static Task<int> GetEntityCount() => Task.FromResult(_publishedCount);

    [JSExport]
    public static Task<int> GetProcessorCount() => Task.FromResult(Environment.ProcessorCount);
}

