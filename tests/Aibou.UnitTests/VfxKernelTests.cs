using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Shaders;
using Aibou.Vfx;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class VfxKernelTests
{
    [Fact]
    public void SubstepsAdvanceTimeAndSampleControlsWithoutAllocating()
    {
        var stack = new VfxKernelStack().Then(VfxShaders.VortexKernel, 4, static (input, step) =>
        {
            input.Control0 = new Float4(input.Time, 0f, 0f, step == 3 ? 1f : 0f);
            return input;
        });
        var slots = new VfxParticle[1];
        var frame = new VfxFrame { DeltaTime = 1f, Time = 2f };
        AllocationGate.AssertZeroAllocation(() =>
        {
            slots[0] = new VfxParticle { Alive = 1, Lifetime = 10f };
            stack.Run(slots, frame);
        });
        Assert.Equal(1f, slots[0].Age);
        Assert.Equal(2.75f * 0.25f, slots[0].Velocity.X);
    }

    [Fact]
    public void FluentKernelReplacesDefaultIntegrationAndRoutesDeaths()
    {
        var builder = new VfxEffectBuilder().FixedStep(0.25f);
        var controls = builder.Parameter(default(VfxFrame));
        var effect = builder.Emitter("orbit", e => e.Burst(1).Lifetime(0.5f, 0.5f).Speed(0, 0)
                .Integrate(VfxShaders.VortexKernel, controls)
                .On(VfxParticleEventKind.Death, "echo"))
            .Emitter("echo", e => e.Speed(0, 0))
            .Build();
        var instance = new VfxEffectInstance(effect);
        instance.Step(0.25f);
        instance.Set(controls, new VfxFrame { Control0 = new Float4(1, 0, 0, 4) });
        instance.Step(0.25f);
        var p = instance.GetEmitter("orbit").ActiveParticles[0];
        Assert.Equal(0.25f, p.Age);
        Assert.Equal(0.25f, p.Position.X);
        instance.Step(0.25f);
        Assert.Equal(0, instance.GetEmitter("orbit").ActiveCount);
        Assert.Equal(1, instance.GetEmitter("echo").ActiveCount);
    }

    [Fact]
    public void ParticleLayoutAndLiveControlsSurviveZeroAllocationUpdates()
    {
        Assert.Equal(Unsafe.SizeOf<VfxParticle>(), Unsafe.SizeOf<VfxPoint>());
        foreach (var field in typeof(VfxParticle).GetFields())
        {
            Assert.Equal(Marshal.OffsetOf<VfxParticle>(field.Name), Marshal.OffsetOf<VfxPoint>(field.Name));
        }
        var kernel = VfxShaders.VortexKernel;
        VfxParticle[] particles =
        [
            new() { Alive = 1, Lifetime = 5f, Position = Vector3.UnitX },
            new() { Alive = 1, Lifetime = 0.1f },
            new() { Position = Vector3.One }
        ];
        var frame = new VfxFrame { DeltaTime = 0.1f, Control1 = new Float4(2, 0, 0, 0) };
        kernel.Run(particles, frame);
        Assert.Equal(-0.2f, particles[0].Velocity.Y, 5);
        Assert.Equal(0u, particles[1].Alive);
        Assert.Equal(Vector3.One, particles[2].Position);
        frame.Control1.x = -2f;
        frame.DeltaTime = 0.001f;
        AllocationGate.AssertZeroAllocation(() => kernel.Run(particles, frame));
        Assert.True(particles[0].Velocity.Y > 0f);
    }
}
