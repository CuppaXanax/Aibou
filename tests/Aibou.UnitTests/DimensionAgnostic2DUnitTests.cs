using System.Numerics;
using System.Text;
using Aibou.Audio;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Sprites;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Aibou.World;
using Aibou.World.Components;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DimensionAgnostic2DUnitTests
{
    [Fact]
    public void Transform2DStorage_AllocatesPropagatesHierarchyAndRecyclesSlots()
    {
        var storage = new Transform2DStorage(16);

        EntityId parent = storage.Allocate(new Transform2D(new Vector2(10f, 5f), MathF.PI * 0.5f, new Vector2(2f, 2f), depth: 1f));
        EntityId child = storage.Allocate(new Transform2D(new Vector2(3f, 0f), 0f, Vector2.One, depth: 2f));

        storage.SetParent(child, parent);
        storage.Propagate();

        Matrix3x2 childWorld = storage.GetWorldMatrix(child.SlotIndex);
        // Child local (3, 0) scaled by (2, 2) => (6, 0), rotated +90 deg => (0, 6), translated by (10, 5) => (10, 11)
        Assert.Equal(10f, childWorld.M31, 3);
        Assert.Equal(11f, childWorld.M32, 3);
        Assert.Equal(2f, storage.GetDepthRef(child.SlotIndex));

        storage.Free(child);
        Assert.False(storage.IsValid(child));
        Assert.Equal(1, storage.ActiveCount);

        EntityId recycled = storage.Allocate(Transform2D.Identity);
        Assert.Equal(child.SlotIndex, recycled.SlotIndex);
        Assert.NotEqual(child.Generation, recycled.Generation);
        Assert.True(storage.IsValid(recycled));

        storage.FreeAll();
        Assert.Equal(0, storage.ActiveCount);
    }

    [Fact]
    public void SpriteBatch_SortModes_OrderAndCoalesceDeterministically()
    {
        var texA = new SpriteTexture(new RHITextureHandle(10), 16, 16);
        var texB = new SpriteTexture(new RHITextureHandle(20), 16, 16);

        // 1. Texture sort coalesces A, B, A -> 2 segments (A x2, B x1)
        var batch = new SpriteBatch(64);
        batch.Begin(SpriteSortMode.Texture);
        batch.Draw(texA, Vector2.Zero, depth: 0.5f);
        batch.Draw(texB, Vector2.Zero, depth: 0.1f);
        batch.Draw(texA, Vector2.Zero, depth: 0.9f);
        batch.End();

        int segCount = batch.BuildFrameBatches(out int totalQuads, out _);
        Assert.Equal(3, totalQuads);
        Assert.Equal(2, segCount);
        var segs = batch.GetBuiltSegments(segCount);
        Assert.Equal(texA.Handle, segs[0].Texture);
        Assert.Equal(2, segs[0].QuadCount);
        Assert.Equal(texB.Handle, segs[1].Texture);
        Assert.Equal(1, segs[1].QuadCount);

        // 2. BackToFront sorts descending depth: 0.9 (B), 0.5 (A), 0.1 (B) -> 3 segments
        batch.Clear();
        batch.Begin(SpriteSortMode.BackToFront);
        batch.Draw(texA, new Vector2(1, 0), depth: 0.5f);
        batch.Draw(texB, new Vector2(2, 0), depth: 0.9f);
        batch.Draw(texB, new Vector2(3, 0), depth: 0.1f);
        batch.End();

        segCount = batch.BuildFrameBatches(out totalQuads, out _);
        Assert.Equal(3, totalQuads);
        Assert.Equal(3, segCount);
        var verts = batch.GetBuiltVertices(totalQuads);
        Assert.Equal(2f, verts[0].Position.X, 3); // depth 0.9 first
        Assert.Equal(1f, verts[4].Position.X, 3); // depth 0.5 second
        Assert.Equal(3f, verts[8].Position.X, 3); // depth 0.1 last

        // 3. FrontToBack sorts ascending depth: 0.1 (3), 0.5 (1), 0.9 (2)
        batch.Clear();
        batch.Begin(SpriteSortMode.FrontToBack);
        batch.Draw(texA, new Vector2(1, 0), depth: 0.5f);
        batch.Draw(texB, new Vector2(2, 0), depth: 0.9f);
        batch.Draw(texB, new Vector2(3, 0), depth: 0.1f);
        batch.End();

        segCount = batch.BuildFrameBatches(out totalQuads, out _);
        verts = batch.GetBuiltVertices(totalQuads);
        Assert.Equal(3f, verts[0].Position.X, 3);
        Assert.Equal(1f, verts[4].Position.X, 3);
        Assert.Equal(2f, verts[8].Position.X, 3);

        // 4. Immediate does NOT coalesce adjacent identical textures
        batch.Clear();
        batch.Begin(SpriteSortMode.Immediate);
        batch.Draw(texA, Vector2.Zero);
        batch.Draw(texA, Vector2.Zero);
        batch.End();

        segCount = batch.BuildFrameBatches(out totalQuads, out _);
        Assert.Equal(2, totalQuads);
        Assert.Equal(2, segCount);

        // 5. Deferred coalesces adjacent identical textures in submission order
        batch.Clear();
        batch.Begin(SpriteSortMode.Deferred);
        batch.Draw(texA, Vector2.Zero);
        batch.Draw(texA, Vector2.Zero);
        batch.Draw(texB, Vector2.Zero);
        batch.End();

        segCount = batch.BuildFrameBatches(out totalQuads, out _);
        Assert.Equal(3, totalQuads);
        Assert.Equal(2, segCount);
    }

    [Fact]
    public void Camera2D_MapsYUpWorldToYDownScreenCoordinates()
    {
        var cam = Camera2D.CreatePrimary(pixelsPerUnit: 50f, zoom: new Vector2(1f, 1f));

        Vector2 center = cam.WorldToScreen(Vector2.Zero, Vector2.Zero, 0f, 800f, 600f);
        Assert.Equal(400f, center.X, 3);
        Assert.Equal(300f, center.Y, 3);

        // +Y in Box2D world space moves UP on screen (smaller Y in screen pixels)
        Vector2 up = cam.WorldToScreen(new Vector2(0f, 1f), Vector2.Zero, 0f, 800f, 600f);
        Assert.Equal(400f, up.X, 3);
        Assert.Equal(250f, up.Y, 3);

        // +X in world space moves RIGHT on screen (larger X in screen pixels)
        Vector2 right = cam.WorldToScreen(new Vector2(2f, 0f), Vector2.Zero, 0f, 800f, 600f);
        Assert.Equal(500f, right.X, 3);
        Assert.Equal(300f, right.Y, 3);
    }

    [Fact]
    public void PrecompiledWgslShaderCompiler_EncodesProvidedSpriteWgsl()
    {
        var compiler = new PrecompiledWgslShaderCompiler();
        RendererOptions options = new RendererOptions().AddSprites();
        IReadOnlyList<ShaderCompileRequest> wgslRequests = RendererShaderRequirements.Create(
            options, new RendererShaderTier("test"), RHIShaderTarget.Wgsl).BuiltInRequests;
        ShaderCompileResult vs = compiler.Compile(wgslRequests.Single(request => request.Name == "AibouSpriteVS"));
        ShaderCompileResult ps = compiler.Compile(wgslRequests.Single(request => request.Name == "AibouSpritePS"));
        Assert.Throws<ArgumentException>(() => compiler.Compile(new ShaderCompileRequest("Empty", "", "Main", ShaderStage.Vertex)));
        string hlsl = RendererShaderRequirements.Create(
            options, new RendererShaderTier("test"), RHIShaderTarget.Hlsl6_6).BuiltInRequests
            .Single(request => request.Name == "AibouSpriteVS").Source;
        Assert.Throws<ArgumentException>(() => compiler.Compile(new ShaderCompileRequest("WrongLanguage", hlsl, "SpriteVS", ShaderStage.Vertex)));

        Assert.NotEmpty(vs.Bytecode);
        Assert.NotEmpty(ps.Bytecode);

        string wgslVertex = Encoding.UTF8.GetString(vs.Bytecode);
        string wgslPixel = Encoding.UTF8.GetString(ps.Bytecode);
        Assert.Contains("fn SpriteVS", wgslVertex);
        Assert.Contains("fn SpritePS", wgslPixel);
        Assert.Contains("PointClamp", wgslPixel);
        Assert.Contains("LinearWrap", wgslPixel);
        Assert.Contains("PointWrap", wgslPixel);
    }

    [Fact]
    public void AudioPlayParams_DefaultsPanToCenterAndAcceptsStereoPan()
    {
        var def = new AudioPlayParams();
        Assert.Equal(0f, def.Pan);

        var panned = new AudioPlayParams(Volume: 0.8f, Pitch: 1.0f, Loop: false, Pan: -0.75f);
        Assert.Equal(-0.75f, panned.Pan);
    }
}
