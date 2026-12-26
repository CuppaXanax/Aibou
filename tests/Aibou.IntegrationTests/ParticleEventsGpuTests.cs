using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Aibou.Shaders;
using Aibou.Vfx;
using Xunit;

namespace Aibou.IntegrationTests;

/// <summary>
/// Paired D3D12 and Vulkan GPU integration tests for GPU-resident bounded particle event
/// generation, routing, child spawning, indirect dispatch, debug counter ABI, and overflow handling.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class ParticleEventsGpuTests
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void BirthDeathAndCollisionEventsRouteAndSpawnChildrenOnGpu(string backend)
    {
        var probe = PrismGpuFixture.ProbeBackend(backend);
        if (!probe.Available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(probe.Detail);
        }

        using IRhiDevice device = CreateDevice(backend);
        IShaderCompiler compiler = CreateCompiler(backend);

        // Parent slots:
        // [0..1]: dead -> born in step 1 (Spawn x2)
        // [2..4]: alive with short lifetime -> die in step 1 (Death x3)
        // [5..6]: alive above floor moving down -> collide with floor y=0 in step 1 (Collision x2)
        var parentInitial = new VfxParticle[8];
        for (int i = 2; i <= 4; i++)
        {
            parentInitial[i] = new VfxParticle
            {
                Position = new Vector3(10f + i, 3f, 0f),
                Velocity = new Vector3(2f, 0f, 0f),
                Age = 0.05f,
                Lifetime = 0.08f,
                Color = Vector4.One,
                Size = 4f,
                Alive = 1u
            };
        }
        for (int i = 5; i <= 6; i++)
        {
            parentInitial[i] = new VfxParticle
            {
                Position = new Vector3(20f + i, 0.05f, 0f),
                Velocity = new Vector3(0f, -4f, 0f),
                Age = 0f,
                Lifetime = 2f,
                Color = Vector4.One,
                Size = 4f,
                Alive = 1u
            };
        }

        using var parentPool = new GpuParticlePool(device, parentInitial);
        using var birthPool = new GpuParticlePool(device, new VfxParticle[8]);
        using var deathPool = new GpuParticlePool(device, new VfxParticle[16]);
        using var collisionPool = new GpuParticlePool(device, new VfxParticle[16]);

        var eventPipelines = GpuParticleEventPipelines.Bind((m, p) => ShaderPipelineFactory.CreateCompute(device, compiler, m, p));
        RhiPipelineHandle simPipeline = ShaderPipelineFactory.CreateCompute(device, compiler, EventParentStep.Module, EventParentStep.Pass);
        RhiPipelineHandle debugReadPipeline = ShaderPipelineFactory.CreateCompute(device, compiler, CounterDebugReadShader.Module, CounterDebugReadShader.Pass);

        using var router = parentPool.CreateEventRouter()
            .Budget(maxEvents: 32u, maxSpawns: 64u)
            .Floor(height: 0f)
            .On(VfxParticleEventKind.Spawn, birthPool, r => r
                .Count(1)
                .Lifetime(0.5f, 0.5f)
                .Speed(0f, 0f)
                .Size(6f, 6f)
                .Color(new Vector4(0.1f, 0.9f, 1f, 1f))
                .InheritVelocity(1f))
            .On(VfxParticleEventKind.Death, deathPool, r => r
                .Count(2)
                .Lifetime(0.75f, 0.75f)
                .Speed(0f, 0f)
                .Size(5f, 5f)
                .Color(new Vector4(1f, 0.2f, 0.1f, 1f))
                .InheritVelocity(0.5f))
            .On(VfxParticleEventKind.Collision, collisionPool, r => r
                .Count(3)
                .Lifetime(0.4f, 0.4f)
                .Speed(0.5f, 1.5f)
                .Size(3f, 3f)
                .Color(new Vector4(1f, 0.8f, 0.1f, 1f))
                .InheritVelocity(0.5f))
            .Build(device, eventPipelines);

        var debugOut = device.CreateBuffer(new RhiBufferDesc(
            16UL,
            RhiBufferUsage.UnorderedAccess | RhiBufferUsage.CopySrc,
            RhiHeapType.Default,
            sizeof(uint)));
        var counterReadback = device.CreateBuffer(new RhiBufferDesc(16UL, RhiBufferUsage.CopyDst, RhiHeapType.Readback));
        var birthReadback = device.CreateBuffer(new RhiBufferDesc(birthPool.Count * 64UL, RhiBufferUsage.CopyDst, RhiHeapType.Readback));
        var deathReadback = device.CreateBuffer(new RhiBufferDesc(deathPool.Count * 64UL, RhiBufferUsage.CopyDst, RhiHeapType.Readback));
        var collisionReadback = device.CreateBuffer(new RhiBufferDesc(collisionPool.Count * 64UL, RhiBufferUsage.CopyDst, RhiHeapType.Readback));

        try
        {
            var frame = new VfxFrame
            {
                DeltaTime = 0.05f,
                Time = 0.05f,
                Seed = 1337u,
                Control0 = new Float4(2f, 0f, 0f, 0.5f)
            };

            device.BeginFrame();
            var cmd = device.AcquireCommandList();
            router.Step(cmd, c => parentPool.Dispatch(c, simPipeline, frame), frame, captureBeforeSim: true);

            // Verify Debug ABI: router.Counters is already in ShaderResource state and readable as StructuredBuffer<uint>.
            cmd.ResourceBarrier([RhiResourceBarrier.Transition(debugOut, RhiResourceState.Common, RhiResourceState.UnorderedAccess)]);
            cmd.SetPipeline(debugReadPipeline);
            CounterDebugReadShader.Bindings.SetCountersSrv(cmd, router.Counters);
            CounterDebugReadShader.Bindings.SetOutputUav(cmd, debugOut);
            cmd.Dispatch(1u, 1u, 1u);

            cmd.ResourceBarrier([
                RhiResourceBarrier.Transition(debugOut, RhiResourceState.UnorderedAccess, RhiResourceState.CopySource),
                RhiResourceBarrier.Transition(birthPool.Buffer, RhiResourceState.ShaderResource, RhiResourceState.CopySource),
                RhiResourceBarrier.Transition(deathPool.Buffer, RhiResourceState.ShaderResource, RhiResourceState.CopySource),
                RhiResourceBarrier.Transition(collisionPool.Buffer, RhiResourceState.ShaderResource, RhiResourceState.CopySource)
            ]);
            cmd.CopyBuffer(counterReadback, 0, debugOut, 0, 16UL);
            cmd.CopyBuffer(birthReadback, 0, birthPool.Buffer, 0, birthPool.Count * 64UL);
            cmd.CopyBuffer(deathReadback, 0, deathPool.Buffer, 0, deathPool.Count * 64UL);
            cmd.CopyBuffer(collisionReadback, 0, collisionPool.Buffer, 0, collisionPool.Count * 64UL);
            cmd.BarrierBufferForHostRead(counterReadback);
            cmd.BarrierBufferForHostRead(birthReadback);
            cmd.BarrierBufferForHostRead(deathReadback);
            cmd.BarrierBufferForHostRead(collisionReadback);

            device.Submit(cmd);
            device.EndFrame();
            device.WaitIdle();

            Span<GpuParticleEventCounters> counters = stackalloc GpuParticleEventCounters[1];
            Assert.True(device.TryCopyReadbackBuffer(counterReadback, MemoryMarshal.AsBytes(counters)));

            // Expected: 2 births (1 child each = 2) + 3 deaths (2 children each = 6) + 2 collisions (3 children each = 6) = 7 events, 14 spawns.
            Assert.Equal(7u, counters[0].EventCount);
            Assert.Equal(0u, counters[0].DroppedEvents);
            Assert.Equal(14u, counters[0].SpawnedCount);
            Assert.Equal(0u, counters[0].DroppedSpawns);

            var births = ReadParticles(device, birthReadback, (int)birthPool.Count);
            var deaths = ReadParticles(device, deathReadback, (int)deathPool.Count);
            var collisions = ReadParticles(device, collisionReadback, (int)collisionPool.Count);

            var liveBirths = births.Where(p => p.Alive != 0u).ToArray();
            var liveDeaths = deaths.Where(p => p.Alive != 0u).ToArray();
            var liveCollisions = collisions.Where(p => p.Alive != 0u).ToArray();

            Assert.Equal(2, liveBirths.Length);
            Assert.All(liveBirths, p =>
            {
                Assert.Equal(2.0f, p.Position.Y, 4);
                Assert.Equal(1.0f, p.Velocity.X, 4);
                Assert.Equal(0.5f, p.Lifetime, 4);
                Assert.Equal(6.0f, p.Size, 4);
                Assert.Equal(new Vector4(0.1f, 0.9f, 1f, 1f), p.Color);
            });

            Assert.Equal(6, liveDeaths.Length);
            Assert.All(liveDeaths, p =>
            {
                Assert.Equal(3.0f, p.Position.Y, 4);
                Assert.Equal(1.0f, p.Velocity.X, 4); // inherited 0.5 * 2.0
                Assert.Equal(0.75f, p.Lifetime, 4);
                Assert.Equal(5.0f, p.Size, 4);
                Assert.Equal(new Vector4(1f, 0.2f, 0.1f, 1f), p.Color);
            });

            Assert.Equal(6, liveCollisions.Length);
            Assert.All(liveCollisions, p =>
            {
                Assert.Equal(0.0f, p.Position.Y, 4);
                Assert.Equal(0.4f, p.Lifetime, 4);
                Assert.Equal(3.0f, p.Size, 4);
                Assert.Equal(new Vector4(1f, 0.8f, 0.1f, 1f), p.Color);
            });

            AssertNoValidationErrors(device);
        }
        finally
        {
            device.WaitIdle();
            device.DestroyBuffer(collisionReadback);
            device.DestroyBuffer(deathReadback);
            device.DestroyBuffer(birthReadback);
            device.DestroyBuffer(counterReadback);
            device.DestroyBuffer(debugOut);
            device.DestroyPipeline(debugReadPipeline);
            device.DestroyPipeline(simPipeline);
            eventPipelines.Destroy(device);
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void BoundedEventAndSpawnBudgetsReportOverflowWithoutCorruptingPools(string backend)
    {
        var probe = PrismGpuFixture.ProbeBackend(backend);
        if (!probe.Available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(probe.Detail);
        }

        using IRhiDevice device = CreateDevice(backend);
        IShaderCompiler compiler = CreateCompiler(backend);

        // 10 parent particles all die on step 1 -> 10 death events generated.
        var parentInitial = new VfxParticle[10];
        for (int i = 0; i < parentInitial.Length; i++)
        {
            parentInitial[i] = new VfxParticle
            {
                Position = new Vector3(i, 1f, 0f),
                Age = 0.09f,
                Lifetime = 0.1f,
                Color = Vector4.One,
                Size = 4f,
                Alive = 1u
            };
        }

        // Child pool has 6 total slots: 2 already alive (must be preserved!), 4 free.
        var childInitial = new VfxParticle[6];
        childInitial[0] = new VfxParticle { Position = new Vector3(99f, 99f, 99f), Lifetime = 5f, Color = Vector4.One, Size = 9f, Alive = 1u };
        childInitial[3] = new VfxParticle { Position = new Vector3(88f, 88f, 88f), Lifetime = 5f, Color = Vector4.One, Size = 8f, Alive = 1u };

        using var parentPool = new GpuParticlePool(device, parentInitial);
        using var childPool = new GpuParticlePool(device, childInitial);

        var eventPipelines = GpuParticleEventPipelines.Bind((m, p) => ShaderPipelineFactory.CreateCompute(device, compiler, m, p));
        RhiPipelineHandle simPipeline = ShaderPipelineFactory.CreateCompute(device, compiler, EventParentStep.Module, EventParentStep.Pass);

        // MaxEvents = 4 (so 6 of 10 events drop), each accepted event requests 2 children (= 8 requests),
        // MaxSpawns = 6 (so 2 requests hit budget limit), and childPool only has 4 free slots (so 2 more hit pool capacity).
        using var router = parentPool.CreateEventRouter()
            .Budget(maxEvents: 4u, maxSpawns: 6u)
            .On(VfxParticleEventKind.Death, childPool, r => r.Count(2).Lifetime(1f, 1f).Color(new Vector4(0.5f, 0.5f, 1f, 1f)))
            .Build(device, eventPipelines);

        var counterReadback = device.CreateBuffer(new RhiBufferDesc(16UL, RhiBufferUsage.CopyDst, RhiHeapType.Readback));
        var childReadback = device.CreateBuffer(new RhiBufferDesc(childPool.Count * 64UL, RhiBufferUsage.CopyDst, RhiHeapType.Readback));

        try
        {
            var frame = new VfxFrame { DeltaTime = 0.05f, Time = 0.05f, Seed = 77u };

            // Step 1: overflow step.
            device.BeginFrame();
            var cmd = device.AcquireCommandList();
            router.Step(cmd, c => parentPool.Dispatch(c, simPipeline, frame), frame, captureBeforeSim: true);

            cmd.ResourceBarrier([
                RhiResourceBarrier.Transition(router.Counters, RhiResourceState.ShaderResource, RhiResourceState.CopySource),
                RhiResourceBarrier.Transition(childPool.Buffer, RhiResourceState.ShaderResource, RhiResourceState.CopySource)
            ]);
            cmd.CopyBuffer(counterReadback, 0, router.Counters, 0, 16UL);
            cmd.CopyBuffer(childReadback, 0, childPool.Buffer, 0, childPool.Count * 64UL);
            cmd.BarrierBufferForHostRead(counterReadback);
            cmd.BarrierBufferForHostRead(childReadback);
            cmd.ResourceBarrier([
                RhiResourceBarrier.Transition(router.Counters, RhiResourceState.CopySource, RhiResourceState.ShaderResource),
                RhiResourceBarrier.Transition(childPool.Buffer, RhiResourceState.CopySource, RhiResourceState.ShaderResource)
            ]);
            device.Submit(cmd);
            device.EndFrame();
            device.WaitIdle();

            Span<GpuParticleEventCounters> counters = stackalloc GpuParticleEventCounters[1];
            Assert.True(device.TryCopyReadbackBuffer(counterReadback, MemoryMarshal.AsBytes(counters)));

            Assert.Equal(4u, counters[0].EventCount);
            Assert.Equal(6u, counters[0].DroppedEvents);
            Assert.Equal(4u, counters[0].SpawnedCount);
            Assert.Equal(4u, counters[0].DroppedSpawns);

            var children = ReadParticles(device, childReadback, (int)childPool.Count);
            Assert.Equal(6, children.Count(p => p.Alive != 0u));
            Assert.Equal(new Vector3(99f, 99f, 99f), children[0].Position);
            Assert.Equal(new Vector3(88f, 88f, 88f), children[3].Position);

            // Step 2: zero-event step exercises DispatchIndirect with groupCountX == 0 without errors.
            device.BeginFrame();
            var cmd2 = device.AcquireCommandList();
            router.Step(cmd2, c => parentPool.Dispatch(c, simPipeline, frame), frame, captureBeforeSim: false);
            cmd2.ResourceBarrier([RhiResourceBarrier.Transition(router.Counters, RhiResourceState.ShaderResource, RhiResourceState.CopySource)]);
            cmd2.CopyBuffer(counterReadback, 0, router.Counters, 0, 16UL);
            cmd2.BarrierBufferForHostRead(counterReadback);
            cmd2.ResourceBarrier([RhiResourceBarrier.Transition(router.Counters, RhiResourceState.CopySource, RhiResourceState.ShaderResource)]);
            device.Submit(cmd2);
            device.EndFrame();
            device.WaitIdle();

            Assert.True(device.TryCopyReadbackBuffer(counterReadback, MemoryMarshal.AsBytes(counters)));
            Assert.Equal(0u, counters[0].EventCount);
            Assert.Equal(0u, counters[0].DroppedEvents);
            Assert.Equal(0u, counters[0].SpawnedCount);
            Assert.Equal(0u, counters[0].DroppedSpawns);

            AssertNoValidationErrors(device);
        }
        finally
        {
            device.WaitIdle();
            device.DestroyBuffer(childReadback);
            device.DestroyBuffer(counterReadback);
            device.DestroyPipeline(simPipeline);
            eventPipelines.Destroy(device);
        }
    }

    private static IRhiDevice CreateDevice(string backend) => backend == "vulkan"
        ? new VulkanRhiDevice(new VulkanRhiOptions { InitialWidth = 64, InitialHeight = 64, EnableValidation = true })
        : new D3D12RhiDevice(new D3D12RhiOptions { InitialWidth = 64, InitialHeight = 64 });

    private static IShaderCompiler CreateCompiler(string backend) => backend == "vulkan"
        ? new SpirvDxcShaderCompiler()
        : new DxcShaderCompiler();

    private static VfxParticle[] ReadParticles(IRhiDevice device, RhiBufferHandle readback, int count)
    {
        var particles = new VfxParticle[count];
        Assert.True(device.TryCopyReadbackBuffer(readback, MemoryMarshal.AsBytes(particles.AsSpan())));
        return particles;
    }

    private static void AssertNoValidationErrors(IRhiDevice device)
    {
        if (device is VulkanRhiDevice vk)
        {
            Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
        }
    }
}
