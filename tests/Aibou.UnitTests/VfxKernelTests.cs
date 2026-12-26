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
