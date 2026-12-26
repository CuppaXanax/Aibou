using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Vfx;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class VfxEffectTests
{
    [Fact]
    public void OrderedModulesReadLiveParametersAndSnapshotCurves()
    {
        var size = new FloatCurve();
        size.AddKey(0f, 1f);
        size.AddKey(1f, 0f);
        var builder = new VfxEffectBuilder().FixedStep(0.25f);
        var wind = builder.Parameter(Vector3.UnitX);
        var tint = builder.Parameter(Vector4.One);
        var effect = builder.Emitter("dust", e => e.Burst(1).Speed(0, 0).Lifetime(1, 1)
            .Size(2, 2, size)
            .Spawn((ref VfxParticle p, in VfxModuleContext c) => p.Color = c.Get(tint))
            .Spawn(static (ref VfxParticle p, in VfxModuleContext c) => p.Color *= 2)
            .Accelerate(wind).Drag(2)
            .Update(static (ref VfxParticle p, in VfxModuleContext c) => p.Size += p.Velocity.X))
            .Build();
        size.Clear();
        var instance = new VfxEffectInstance(effect);
        var second = new VfxEffectInstance(effect);
        instance.Set(tint, Vector4.UnitY);
        instance.Step(0.25f);
        instance.Set(wind, Vector3.UnitX * 4);
        instance.Step(0.25f);
        second.Step(0.5f);
        var particle = instance.GetEmitter("dust").ActiveParticles[0];
        Assert.Equal(Vector4.UnitY * 2, particle.Color);
        Assert.Equal(0.125f, particle.Position.X);
        Assert.Equal(2f, particle.Size);
        Assert.Equal(1.625f, second.Emitters[0].ActiveParticles[0].Size);
        Assert.Equal(Vector4.One * 2, second.Emitters[0].ActiveParticles[0].Color);
        Assert.Throws<ArgumentException>(() => instance.Get(new VfxEffectBuilder().Parameter(1)));
        Assert.Throws<ArgumentException>(() => instance.Set(builder.Parameter(0), 1));
    }

    [Fact]
    public void CollisionAndDeathRouteToWorldPositionsAfterAllEmittersStep()
    {
        var system = new VfxSystem();
        var effect = new VfxEffectBuilder().FixedStep(0.25f)
            .Emitter("drop", e => e.Burst(1).Floor(0, 0.5f).Lifetime(0.5f, 0.5f)
                .Spawn(static (ref VfxParticle p, in VfxModuleContext c) => p.Velocity = new Vector3(2, -4, 0))
                .On(VfxParticleEventKind.Collision, "splash", 2, 0.5f)
                .On(VfxParticleEventKind.Death, "mist"))
            .Emitter("splash", e => e.Speed(0, 0)
                .Spawn(static (ref VfxParticle p, in VfxModuleContext c) => p.Size = c.Source!.Value.Velocity.Y))
            .Emitter("mist", e => e.Speed(0, 0)).Build();
        var instance = system.AddEffect(effect);
        instance.GetEmitter("drop").Position = Vector3.UnitX;
        int observed = 0;
        system.Step(0.5f, _ => observed++);
        Assert.Equal(4, observed);
        Assert.Equal(3, system.EmitterCount);
        Assert.Equal(3, system.TotalActiveParticles);
        var splash = instance.GetEmitter("splash").ActiveParticles[0];
        Assert.Equal(0, splash.Age);
        Assert.Equal(2, splash.Size);
        Assert.Equal(new Vector3(1.5f, 0, 0), splash.Position);
        Assert.Equal(new Vector3(1, 1, 0), splash.Velocity);
        system.OnOriginShifted(Vector3.UnitZ, default);
        system.Step(0.25f);
        Assert.Equal(splash.Position + Vector3.UnitZ, instance.GetEmitter("mist").ActiveParticles[0].Position);
        Assert.Throws<InvalidOperationException>(() => system.AddEmitter(instance.GetEmitter("drop")));
        Assert.True(system.RemoveEffect(instance));
        Assert.Equal(0, system.TotalActiveParticles);
        system.AddEffect(effect);
        system.Clear();
        Assert.Equal(0, system.EmitterCount);
    }

    [Fact]
    public void FeedbackAndLargeBurstsAreBoundedAndCatchupPreservesRemainder()
    {
        var effect = new VfxEffectBuilder().FixedStep(0.25f, maxSteps: 1).Budget(maxSpawns: 5, maxEvents: 2)
            .Emitter("loop", e => e.Burst(1).On(VfxParticleEventKind.Spawn, "loop", 2))
            .Emitter("burst", e => e.Burst(2, time: 0.5f, cycles: int.MaxValue).Capacity(3)).Build();
        var instance = new VfxEffectInstance(effect);
        instance.Step(1.125f);
        Assert.Equal(1, instance.Tick);
        Assert.Equal(5, instance.Emitters[0].ActiveCount);
        Assert.Equal(3, instance.DroppedEvents);
        instance.Step(0.125f);
        Assert.Equal(2, instance.Tick);
        Assert.Equal(3, instance.Emitters[1].ActiveCount);
        Assert.Equal((2L * int.MaxValue) - 3, instance.DroppedSpawns);
    }

    [Fact]
    public void SeededRandomReplayMatchesAcrossFramePartitionsAndReset()
    {
        var effect = new VfxEffectBuilder().FixedStep(1f / 60f).Budget(2, 4)
            .Emitter("fire", e => e.Rate(180).Shape(VfxEmitterShape.Sphere, Vector3.One)
                .Spawn(static (ref VfxParticle p, in VfxModuleContext c) => p.AngularVelocity = c.NextFloat()))
            .Build();
        var instance = new VfxEffectInstance(effect, seed: 42);
        instance.Step(0.1f);
        var expected = instance.Emitters[0].ActiveParticles.ToArray();
        Assert.Equal(12, expected.Length);
        Assert.Equal(6, instance.DroppedSpawns);
        instance.Reset();
        for (int i = 0; i < 3; i++)
        {
            instance.Step(1f / 30f);
        }

        Assert.Equal(expected, instance.Emitters[0].ActiveParticles.ToArray());
    }

    [Fact]
    public void LiveRateResumesWithoutFrameBoundaryDrift()
    {
        var builder = new VfxEffectBuilder().FixedStep(1f / 60, maxSteps: 60);
        var rate = builder.Parameter(0f);
        var instance = new VfxEffectInstance(builder.Emitter("spray", e => e.Rate(rate).Lifetime(2, 2)).Build());
        instance.Step(1f);
        Assert.Equal(60, instance.Tick);
        Assert.Equal(0, instance.Emitters[0].ActiveCount);
        instance.Set(rate, 60f);
        for (int i = 0; i < 10; i++)
        {
            instance.Step(0.1f);
        }

        Assert.Equal(120, instance.Tick);
        Assert.Equal(60, instance.Emitters[0].ActiveCount);
        Assert.Throws<ArgumentException>(() => new VfxEffectBuilder().Emitter("foreign", e => e.Rate(rate)));
    }

    [Fact]
    public void InvalidGraphsFailBeforeSimulation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new VfxEffectBuilder().FixedStep(float.NaN));
        Assert.Throws<InvalidOperationException>(() => new VfxEffectBuilder()
            .Emitter("source", e => e.On(VfxParticleEventKind.Death, "missing")).Build());
        Assert.Throws<ArgumentException>(() => new VfxEffectBuilder()
            .Emitter("same", e => e.Burst(1)).Emitter("same", e => e.Burst(2)));
    }

    [Fact]
    public void RuntimeParameterWritesAndRoutedSpawnsAllocateNothingInSteadyState()
    {
        var system = new VfxSystem();
        var builder = new VfxEffectBuilder();
        var wind = builder.Parameter(Vector3.Zero);
        var instance = system.AddEffect(builder
            .Emitter("spark", e => e.Rate(60).Lifetime(0.1f, 0.1f).Accelerate(wind)
                .On(VfxParticleEventKind.Death, "smoke", 2))
            .Emitter("smoke", e => e.Spawn(static (ref VfxParticle p, in VfxModuleContext c) =>
                p.Rotation = c.NextFloat())).Build());
        AllocationGate.AssertZeroAllocation(() =>
        {
            instance.Set(wind, Vector3.UnitY);
            system.Step(1f / 60f);
        });
        Assert.True(instance.GetEmitter("smoke").ActiveCount > 0);
    }
}
