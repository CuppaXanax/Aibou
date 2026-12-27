using System.Numerics;
using Aibou.GameTest.Rendering;
using Aibou.Shaders;
using Aibou.VFX;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class VFXFieldTests
{
    [Fact]
    public void GridInterpolatesInWorldSpaceAndPublishesOnlyCompleteSteps()
    {
        var grid = new VFXVectorGrid(2, 2, 2, new Vector3(-1), 2);
        grid.Step(0, static (_, x, y, z, _) => new Vector3(x, y, z));
        Assert.Equal(new Vector3(0.25f, 0.5f, 0.75f), grid.Sample(new Vector3(-0.5f, 0, 0.5f)));
        Assert.Equal(new Vector3(0, 1, 0.5f), grid.Sample(new Vector3(-10, 20, 0)));
        grid.Step(1, static (g, x, y, z, _) => g[1 - x, y, z]);
        Assert.Equal(Vector3.UnitX, grid[0, 0, 0]);
        Assert.Equal(Vector3.Zero, grid[1, 0, 0]);
        Assert.Throws<InvalidOperationException>(() => grid.Step(1, static (g, x, _, _, _) =>
        {
            if (x == 1)
            {
                g[0, 0, 0] = Vector3.One;
            }

            return Vector3.Zero;
        }));
        Assert.Equal(Vector3.UnitX, grid[0, 0, 0]);
        grid[0, 0, 0] = Vector3.Zero;
        Assert.Throws<ArgumentOutOfRangeException>(() => grid[2, 0, 0]);
    }

    [Fact]
    public void Float4GridMatchesXFastestSrvAddressingAndTrilinearClamping()
    {
        Float4[] values = Enumerable.Range(0, 8)
            .Select(static i => new Float4(i, i * 2, i * 3, i * 4))
            .ToArray();
        var grid = new VFXGrid3D(2, 2, 2, new Vector3(-1, 2, 4), 0.5f, values);

        Assert.Equal(values[1], grid[1, 0, 0]);
        Assert.Equal(values[2], grid[0, 1, 0]);
        Assert.Equal(values[4], grid[0, 0, 1]);
        Assert.Equal(new Float4(3.5f, 7f, 10.5f, 14f), grid.Sample(new Vector3(-0.75f, 2.25f, 4.25f)));
        Assert.Equal(values[0], grid.Sample(new Vector3(-100, -100, -100)));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid[2, 0, 0]);
        Assert.Throws<ArgumentException>(() => new VFXGrid3D(2, 2, 2, Vector3.Zero, 1, values.AsSpan(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VFXGrid3D(1, 1, 1, Vector3.Zero, 0, values.AsSpan(0, 1)));
    }

    [Fact]
    public void DataInterfaceReferenceShaderGeneratesBothPortableLanguagesWithAllResources()
    {
        var module = VFXShaders.DataInterfaceProbe;
        Assert.True(module.TryGetArtifact(ShaderLanguage.Hlsl, out var hlsl));
        Assert.True(module.TryGetArtifact(ShaderLanguage.Wgsl, out var wgsl));
        foreach (var artifact in new[] { hlsl!, wgsl! })
        {
            Assert.Contains("Dimensions", artifact.Source);
            Assert.Contains("Grid", artifact.Source);
            Assert.Contains("ColorTexture", artifact.Source);
            Assert.Contains("SceneDepth", artifact.Source);
            Assert.Contains("MeshVertices", artifact.Source);
            Assert.Contains("MeshIndices", artifact.Source);
        }
    }

    [Fact]
    public void BindingIsLocalToTheInstanceAndSamplesLiveDataWithoutAllocating()
    {
        var builder = new VFXEffectBuilder().FixedStep(0.25f);
        var wind = builder.Data(static () => new VFXVectorGrid(1, 1, 1, Vector3.Zero, 1));
        var effect = builder.Emitter("leaves", e => e.Burst(1).Duration(1).Speed(0, 0)
            .Lifetime(200, 200).Accelerate(wind)).Build();
        var a = new VFXEffectInstance(effect);
        var b = new VFXEffectInstance(effect);
        a.Get(wind)[0, 0, 0] = Vector3.UnitY;
        a.Step(0.5f);
        b.Step(0.5f);
        Assert.Equal(0.25f, a.Emitters[0].ActiveParticles[0].Velocity.Y);
        Assert.Equal(Vector3.Zero, b.Emitters[0].ActiveParticles[0].Velocity);
        a.Bind(wind, b.Get(wind));
        b.Get(wind)[0, 0, 0] = -Vector3.UnitY;
        a.Step(0.25f);
        Assert.Equal(Vector3.Zero, a.Emitters[0].ActiveParticles[0].Velocity);
        var other = new VFXEffectBuilder().Data(() => b.Get(wind));
        Assert.Throws<ArgumentException>(() => a.Bind(other, b.Get(wind)));
        var grid = a.Get(wind);
        var pixels = new byte[16 * 16 * 4];
        AllocationGate.AssertZeroAllocation(() =>
        {
            grid.Step(0.25f, static (g, x, y, z, dt) => g[x, y, z] * (1 - dt));
            a.Step(0.25f);
            VFXDebugView.DrawSlice(grid, 0, 1, a.Emitters[0].ActiveParticles, pixels, 16, 16);
        });
    }

    [Fact]
    public void DebugSliceShowsSignedFieldAndOnlyLiveParticlesAtSelectedDepth()
    {
        var grid = new VFXVectorGrid(9, 9, 2, new Vector3(-4, -4, 0), 1);
        grid.Step(0, static (_, x, y, z, _) => new Vector3(4 - y, x - 4, z));
        VFXParticle[] particles =
        [
            new() { Alive = 1, Lifetime = 1, Age = 0.5f, Position = new Vector3(0, 2, 0) },
            new() { Alive = 1, Position = Vector3.UnitZ },
            new() { Alive = 0, Position = Vector3.Zero }
        ];
        const int size = 129;
        var pixels = new byte[size * size * 4];
        VFXDebugView.DrawSlice(grid, 0, 4, particles, pixels, size, size);
        Assert.Equal(new byte[] { 0, 0, 96, 255 }, pixels[..4]);
        Assert.Equal(new byte[] { 192, 192, 96, 255 }, pixels[^4..]);
        Assert.Equal(96, pixels[(64 * size + 64) * 4]);
        Assert.Equal(255, pixels[(32 * size + 64) * 4]);
        Assert.Equal(180, pixels[(32 * size + 64) * 4 + 1]);
        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            new GameTestFrameCapture(size, size, pixels).SavePng(Path.Combine(directory, "vfx-field.png"));
        }
    }
}
