using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.UI;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Shaders.Graph;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using Xunit;

namespace Aibou.IntegrationTests;

/// <summary>
/// D3D12 WARP integration tests verifying Wave 1 RHI upgrades: explicit per-target blend descriptors
/// (<see cref="RHIBlendDesc"/> + <see cref="IRHICommandList.SetBlendConstant"/>), explicit vertex formats
/// (<see cref="RHIVertexFormat.UNorm8x4"/> and <see cref="RHIVertexFormat.UNorm16x2"/>), and real
/// <c>COLOR0</c> (including overbright HDR &gt; 1.0) + <c>TEXCOORD1</c> vertex streams.
/// </summary>
[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class Wave1RHIAndVertexStreamTests
{
    private const uint TargetSize = 64;

    [Fact]
    public void ExplicitBlendDesc_MultiplySubtractRevSubtractAndConstantAlpha_RenderExactPixelsOnD3D12()
    {
        using var device = new D3D12RHIDevice(new D3D12RHIOptions
        {
            InitialWidth = TargetSize,
            InitialHeight = TargetSize,
            AdapterPreference = RHIAdapterPreference.Software
        });
        var compiler = new DxcShaderCompiler();
        GeneratedShaderModule uiOverlay = UiOverlayShaders.UiOverlay;
        byte[] vsBytecode = uiOverlay.CompileShader(device, compiler, EntryReference(uiOverlay, "UiVS")).Bytecode;
        byte[] psBytecode = uiOverlay.CompileShader(device, compiler, EntryReference(uiOverlay, "UiPS")).Bytecode;
        RHITextureHandle whiteTex = device.CreateTexture(new RHITextureDesc(1, 1, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.ShaderResource));
        device.UploadTexture2D(whiteTex, [255, 255, 255, 255], 1, 1);
        uint[] indices = [0, 1, 2, 0, 2, 3];
        RHIBufferHandle ib = device.CreateBuffer(new RHIBufferDesc((ulong)(indices.Length * sizeof(uint)), RHIBufferUsage.Index, RHIHeapType.Upload));
        device.UploadBufferData<uint>(ib, indices);

        // 1) Multiply: dst (0.8, 0.6, 0.4) * src (0.5, 0.5, 1.0) = (0.4, 0.3, 0.4) => ~(102, 77, 102)
        var mulPixel = RenderBlendedQuad(
            device, vsBytecode, psBytecode, whiteTex, ib,
            clearColor: new Color4(0.8f, 0.6f, 0.4f, 1.0f),
            quadColor: new Vector4(0.5f, 0.5f, 1.0f, 1.0f),
            blendDesc: RHIBlendDesc.Multiply);
        AssertChannelNear(102, mulPixel.R, "Multiply.R");
        AssertChannelNear(77, mulPixel.G, "Multiply.G");
        AssertChannelNear(102, mulPixel.B, "Multiply.B");

        // 2) Subtract: src (0.9, 0.2, 0.8) - dst (0.3, 0.5, 0.2) = (0.6, 0.0, 0.6) => ~(153, 0, 153)
        var subPixel = RenderBlendedQuad(
            device, vsBytecode, psBytecode, whiteTex, ib,
            clearColor: new Color4(0.3f, 0.5f, 0.2f, 1.0f),
            quadColor: new Vector4(0.9f, 0.2f, 0.8f, 1.0f),
            blendDesc: RHIBlendDesc.Subtract);
        AssertChannelNear(153, subPixel.R, "Subtract.R");
        AssertChannelNear(0, subPixel.G, "Subtract.G");
        AssertChannelNear(153, subPixel.B, "Subtract.B");

        // 3) RevSubtract: dst (0.8, 0.6, 0.4) - src (0.3, 0.2, 0.6) = (0.5, 0.4, 0.0) => ~(128, 102, 0)
        var revSubPixel = RenderBlendedQuad(
            device, vsBytecode, psBytecode, whiteTex, ib,
            clearColor: new Color4(0.8f, 0.6f, 0.4f, 1.0f),
            quadColor: new Vector4(0.3f, 0.2f, 0.6f, 1.0f),
            blendDesc: RHIBlendDesc.RevSubtract);
        AssertChannelNear(128, revSubPixel.R, "RevSubtract.R");
        AssertChannelNear(102, revSubPixel.G, "RevSubtract.G");
        AssertChannelNear(0, revSubPixel.B, "RevSubtract.B");

        // 4) ConstantAlpha + SetBlendConstant(0.25): src (0.0, 0.8, 0.0) * 0.25 + dst (0.8, 0.0, 0.0) * 0.75 = (0.6, 0.2, 0.0) => ~(153, 51, 0)
        var constPixel = RenderBlendedQuad(
            device, vsBytecode, psBytecode, whiteTex, ib,
            clearColor: new Color4(0.8f, 0.0f, 0.0f, 1.0f),
            quadColor: new Vector4(0.0f, 0.8f, 0.0f, 1.0f),
            blendDesc: RHIBlendDesc.ConstantAlpha,
            blendConstant: new Color4(0.25f, 0.25f, 0.25f, 0.25f));
        AssertChannelNear(153, constPixel.R, "ConstantAlpha.R");
        AssertChannelNear(51, constPixel.G, "ConstantAlpha.G");
        AssertChannelNear(0, constPixel.B, "ConstantAlpha.B");

        device.DestroyBuffer(ib);
        device.DestroyTexture(whiteTex);
    }

    [Fact]
    public void VertexColorAndTexCoord1_GouraudAndOverbrightVertexColors_RenderOnD3D12()
    {
        using var host = MaterialShaderE2ETests.CreateWarpHost();
        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        // Build an Unlit ShaderGraph material whose BaseColor is driven directly by SurfaceInput.VertexColor!
        var gb = new ShaderGraphBuilder("Wave1/VertexColorUnlit");
        gb.Surface(albedo: gb.VertexColor().Rgb, alpha: gb.Constant(1f));
        ShaderAsset shaderAsset = renderer.ShaderLibrary!.RegisterShaderGraph(gb.Build(), ShadingModelId.Unlit);
        renderer.Materials!.RegisterTemplate(new MaterialTemplate("Wave1/VertexColorUnlit", shaderAsset, ShadingModelId.Unlit));

        var matHandle = content.RegisterMaterial(new AibouMaterial
        { Name = "VertexColorMat", ShaderTemplate = "Wave1/VertexColorUnlit", ShadingModel = MaterialShadingModel.Unlit, Vectors = new(StringComparer.OrdinalIgnoreCase) { [MaterialParameterNames.BaseColor] = Vector4.One } });

        // 1) Gouraud gradient quad: left vertices pure red (1,0,0,1), right vertices pure blue (0,0,1,1), distinct TexCoord1
        var gouraudMesh = content.RegisterMesh(CreateFullViewQuad(
            "GouraudQuad",
            leftColor: new Vector4(1f, 0f, 0f, 1f),
            rightColor: new Vector4(0f, 0f, 1f, 1f)));

        renderer.Scene.Camera = MaterialShaderE2ETests.MakeCamera(new Vector3(0f, 0f, 2.2f), Vector3.Zero);
        uint instId = renderer.Scene.AddInstance(gouraudMesh, matHandle, Matrix4x4.Identity);
        host.RunFrames(2);

        byte[] gouraudImg = MaterialShaderE2ETests.ReadBackbuffer(host, out uint w, out uint h);
        var pLeft = MaterialShaderE2ETests.ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(-0.9f, 0f, 0f), w, h);
        var pRight = MaterialShaderE2ETests.ProjectWorldToPixel(renderer.Scene.Camera, new Vector3(0.9f, 0f, 0f), w, h);
        var leftPx = MaterialShaderE2ETests.Pixel(gouraudImg, w, pLeft.X, pLeft.Y);
        var midPx = MaterialShaderE2ETests.Pixel(gouraudImg, w, (int)(w / 2), (int)(h / 2));
        var rightPx = MaterialShaderE2ETests.Pixel(gouraudImg, w, pRight.X, pRight.Y);

        // Left must be strongly red (not white!), right strongly blue (not white!), center interpolated magenta
        Assert.True(leftPx.R > 180 && leftPx.G < 20 && leftPx.R > leftPx.B + 80,
            $"Expected red on left edge, got ({leftPx.R},{leftPx.G},{leftPx.B})");
        Assert.True(rightPx.B > 180 && rightPx.G < 20 && rightPx.B > rightPx.R + 80,
            $"Expected blue on right edge, got ({rightPx.R},{rightPx.G},{rightPx.B})");
        Assert.True(midPx.R > 120 && midPx.B > 120 && midPx.G < 20,
            $"Expected interpolated magenta at center, got ({midPx.R},{midPx.G},{midPx.B})");

        // 2) Overbright HDR vertex color (> 1.0): (2.5, 0.0, 0.0, 1.0) vs (0.5, 0.0, 0.0, 1.0)
        renderer.Scene.RemoveInstance(instId);
        var dimMesh = content.RegisterMesh(CreateFullViewQuad(
            "DimQuad",
            leftColor: new Vector4(0.5f, 0f, 0f, 1f),
            rightColor: new Vector4(0.5f, 0f, 0f, 1f)));
        uint dimId = renderer.Scene.AddInstance(dimMesh, matHandle, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] dimImg = MaterialShaderE2ETests.ReadBackbuffer(host, out w, out h);
        var dimCenter = MaterialShaderE2ETests.Pixel(dimImg, w, (int)(w / 2), (int)(h / 2));

        renderer.Scene.RemoveInstance(dimId);
        var hdrMesh = content.RegisterMesh(CreateFullViewQuad(
            "OverbrightQuad",
            leftColor: new Vector4(2.5f, 0f, 0f, 1f),
            rightColor: new Vector4(2.5f, 0f, 0f, 1f)));
        renderer.Scene.AddInstance(hdrMesh, matHandle, Matrix4x4.Identity);
        host.RunFrames(2);
        byte[] hdrImg = MaterialShaderE2ETests.ReadBackbuffer(host, out w, out h);
        var hdrCenter = MaterialShaderE2ETests.Pixel(hdrImg, w, (int)(w / 2), (int)(h / 2));

        Assert.True(hdrCenter.R > dimCenter.R + 30,
            $"Expected overbright HDR vertex color (R={hdrCenter.R}) to be brighter than 0.5 red (R={dimCenter.R})");
    }

    [Fact]
    public void CustomVertexLayout_UNorm8x4AndUNorm16x2_CreatesValidD3D12PipelineAndRenders()
    {
        using var device = new D3D12RHIDevice(new D3D12RHIOptions
        {
            InitialWidth = TargetSize,
            InitialHeight = TargetSize,
            AdapterPreference = RHIAdapterPreference.Software
        });
        var compiler = new DxcShaderCompiler();
        GeneratedShaderModule uiOverlay = UiOverlayShaders.UiOverlay;
        var vs = uiOverlay.CompileShader(device, compiler, EntryReference(uiOverlay, "UiVS"));
        var ps = uiOverlay.CompileShader(device, compiler, EntryReference(uiOverlay, "UiPS"));

        // Compact packed vertex using UNorm16x2 for UV and UNorm8x4 for Color!
        RHIVertexElement[] packedLayout =
        [
            new("POSITION", 0, RHIVertexFormat.Float2, 0, Location: 0),
            new("TEXCOORD", 0, RHIVertexFormat.UNorm16x2, 8, Location: 1),
            new("COLOR", 0, RHIVertexFormat.UNorm8x4, 12, Location: 2),
        ];

        RHIPipelineHandle pso = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = packedLayout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<PackedUiVertex>(),
            ColorTargetFormats = [device.BackBufferFormat],
            DepthTargetFormat = RHIFormat.Unknown,
            CullMode = RHICullMode.None,
            BlendState = RHIBlendDesc.Opaque,
            DepthMode = RHIDepthMode.Disabled,
            VertexEntryPoint = "UiVS",
            PixelEntryPoint = "UiPS",
            DebugName = "Wave1PackedVertexPso"
        });
        Assert.True(pso.IsValid);

        RHITextureHandle whiteTex = device.CreateTexture(new RHITextureDesc(1, 1, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.ShaderResource));
        device.UploadTexture2D(whiteTex, [255, 255, 255, 255], 1, 1);

        PackedUiVertex[] verts =
        [
            new(0f, 0f, 0, 0, 50, 200, 100, 255),
            new(TargetSize, 0f, 65535, 0, 50, 200, 100, 255),
            new(TargetSize, TargetSize, 65535, 65535, 50, 200, 100, 255),
            new(0f, TargetSize, 0, 65535, 50, 200, 100, 255),
        ];
        uint[] indices = [0, 1, 2, 0, 2, 3];

        RHIBufferHandle vb = device.CreateBuffer(new RHIBufferDesc((ulong)(verts.Length * Unsafe.SizeOf<PackedUiVertex>()), RHIBufferUsage.Vertex, RHIHeapType.Upload));
        RHIBufferHandle ib = device.CreateBuffer(new RHIBufferDesc((ulong)(indices.Length * sizeof(uint)), RHIBufferUsage.Index, RHIHeapType.Upload));
        device.UploadBufferData<PackedUiVertex>(vb, verts);
        device.UploadBufferData<uint>(ib, indices);

        device.BeginFrame();
        IRHICommandList cmd = device.AcquireCommandList(RHIQueueType.Graphics);
        RHITextureHandle back = device.GetBackBufferTexture();
        cmd.SetRenderTargets([back], RHITextureHandle.Invalid);
        cmd.ClearRenderTarget(back, new Color4(0, 0, 0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, TargetSize, TargetSize));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)TargetSize, (int)TargetSize));
        cmd.SetPipeline(pso);
        cmd.SetVertexBuffer(0, vb, (uint)Unsafe.SizeOf<PackedUiVertex>());
        cmd.SetIndexBuffer(ib);
        uint invSize = BitConverter.SingleToUInt32Bits(1f / TargetSize);
        uint[] rc = [device.GetBindlessIndex(whiteTex).Index, invSize, invSize, 0u];
        cmd.SetRootConstants(0, rc);
        cmd.SetTexture(0, whiteTex);
        cmd.DrawIndexedInstanced(6, 1, 0, 0, 0);
        device.Submit(cmd);
        device.EndFrame();
        device.WaitIdle();

        byte[] rgba = new byte[TargetSize * TargetSize * 4];
        Assert.True(device.TryReadbackTexture2D(back, rgba, out uint w, out uint h));
        var center = MaterialShaderE2ETests.Pixel(rgba, w, (int)(w / 2), (int)(h / 2));
        AssertChannelNear(50, center.R, "PackedUNorm8x4.R");
        AssertChannelNear(200, center.G, "PackedUNorm8x4.G");
        AssertChannelNear(100, center.B, "PackedUNorm8x4.B");

        device.DestroyBuffer(vb);
        device.DestroyBuffer(ib);
        device.DestroyTexture(whiteTex);
        device.DestroyPipeline(pso);
    }

    private static (byte R, byte G, byte B, byte A) RenderBlendedQuad(
        D3D12RHIDevice device,
        byte[] vsBytecode,
        byte[] psBytecode,
        RHITextureHandle whiteTex,
        RHIBufferHandle indexBuffer,
        Color4 clearColor,
        Vector4 quadColor,
        RHIBlendDesc blendDesc,
        Color4? blendConstant = null)
    {
        RHIVertexElement[] layout =
        [
            new("POSITION", 0, RHIVertexFormat.Float2, 0),
            new("TEXCOORD", 0, RHIVertexFormat.Float2, 8),
            new("COLOR", 0, RHIVertexFormat.Float4, 16)
        ];

        RHIPipelineHandle pso = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vsBytecode,
            PixelShaderBytecode = psBytecode,
            VertexLayout = layout,
            VertexStrideBytes = (uint)Unsafe.SizeOf<UiVertex>(),
            ColorTargetFormats = [device.BackBufferFormat],
            DepthTargetFormat = RHIFormat.Unknown,
            CullMode = RHICullMode.None,
            BlendState = blendDesc,
            DepthMode = RHIDepthMode.Disabled,
            VertexEntryPoint = "UiVS",
            PixelEntryPoint = "UiPS",
            DebugName = $"Wave1Blend_{blendDesc.ColorOp}"
        });

        var color4 = new Color4(quadColor.X, quadColor.Y, quadColor.Z, quadColor.W);
        UiVertex[] verts =
        [
            new(new Vector2(0f, 0f), Vector2.Zero, color4),
            new(new Vector2(TargetSize, 0f), Vector2.UnitX, color4),
            new(new Vector2(TargetSize, TargetSize), Vector2.One, color4),
            new(new Vector2(0f, TargetSize), Vector2.UnitY, color4),
        ];
        RHIBufferHandle vb = device.CreateBuffer(new RHIBufferDesc((ulong)(verts.Length * Unsafe.SizeOf<UiVertex>()), RHIBufferUsage.Vertex, RHIHeapType.Upload));
        device.UploadBufferData<UiVertex>(vb, verts);

        device.BeginFrame();
        IRHICommandList cmd = device.AcquireCommandList(RHIQueueType.Graphics);
        RHITextureHandle back = device.GetBackBufferTexture();
        cmd.SetRenderTargets([back], RHITextureHandle.Invalid);
        cmd.ClearRenderTarget(back, clearColor);
        cmd.SetViewport(new RHIViewport(0, 0, TargetSize, TargetSize));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)TargetSize, (int)TargetSize));
        cmd.SetPipeline(pso);
        cmd.SetVertexBuffer(0, vb, (uint)Unsafe.SizeOf<UiVertex>());
        cmd.SetIndexBuffer(indexBuffer);
        uint invSize = BitConverter.SingleToUInt32Bits(1f / TargetSize);
        uint[] rc = [device.GetBindlessIndex(whiteTex).Index, invSize, invSize, 0u];
        cmd.SetRootConstants(0, rc);
        if (blendConstant is { } factor)
        {
            cmd.SetBlendConstant(factor);
        }
        cmd.SetTexture(0, whiteTex);
        cmd.DrawIndexedInstanced(6, 1, 0, 0, 0);
        device.Submit(cmd);
        device.EndFrame();
        device.WaitIdle();

        byte[] rgba = new byte[TargetSize * TargetSize * 4];
        Assert.True(device.TryReadbackTexture2D(back, rgba, out uint w, out uint h));
        device.DestroyBuffer(vb);
        device.DestroyPipeline(pso);
        return MaterialShaderE2ETests.Pixel(rgba, w, (int)(w / 2), (int)(h / 2));
    }

    private static AibouMesh CreateFullViewQuad(string name, Vector4 leftColor, Vector4 rightColor)
    {
        AibouVertex[] vertices =
        [
            new AibouVertex { Position = new(-1.0f, -1.0f, 0f), Normal = Vector3.UnitZ, TexCoord = new(0f, 1f), Tangent = new(1, 0, 0, 1), Color = leftColor, TexCoord1 = new(0f, 1f) },
            new AibouVertex { Position = new( 1.0f, -1.0f, 0f), Normal = Vector3.UnitZ, TexCoord = new(1f, 1f), Tangent = new(1, 0, 0, 1), Color = rightColor, TexCoord1 = new(1f, 1f) },
            new AibouVertex { Position = new( 1.0f,  1.0f, 0f), Normal = Vector3.UnitZ, TexCoord = new(1f, 0f), Tangent = new(1, 0, 0, 1), Color = rightColor, TexCoord1 = new(1f, 0f) },
            new AibouVertex { Position = new(-1.0f,  1.0f, 0f), Normal = Vector3.UnitZ, TexCoord = new(0f, 0f), Tangent = new(1, 0, 0, 1), Color = leftColor, TexCoord1 = new(0f, 0f) },
        ];
        return new AibouMesh
        {
            Name = name,
            Vertices = vertices,
            Indices = [0, 1, 2, 0, 2, 3],
            Bounds = new BoundingBox(new(-1.0f, -1.0f, -0.05f), new(1.0f, 1.0f, 0.05f))
        };
    }

    private static void AssertChannelNear(byte expected, byte actual, string label)
    {
        Assert.True(Math.Abs(expected - actual) <= 2, $"{label}: expected ~{expected}, got {actual}");
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PackedUiVertex(float x, float y, ushort u, ushort v, byte r, byte g, byte b, byte a)
    {
        public readonly float X = x;
        public readonly float Y = y;
        public readonly ushort U = u;
        public readonly ushort V = v;
        public readonly byte R = r;
        public readonly byte G = g;
        public readonly byte B = b;
        public readonly byte A = a;
    }

    private static ShaderEntryReference EntryReference(GeneratedShaderModule module, string entryName)
    {
        GeneratedShaderEntry entry = module.Entries.Single(candidate => candidate.Name == entryName);
        return new ShaderEntryReference(Guid.Parse(module.Contract!.AssetId), Guid.Parse(entry.AssetId), entry.Stage);
    }
}
