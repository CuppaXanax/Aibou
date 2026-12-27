using System.Runtime.InteropServices;
using Aibou.Core.Math;
using Aibou.Rhi;
using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class VulkanRhiWave2Tests
{
    [Fact]
    public void MeshShaderCapabilityMatchesTaskMeshDispatch()
    {
        using var device = CreateValidatedDevice();
        if (device.Capabilities.MeshShaderTier == 0)
        {
            Assert.Throws<NotSupportedException>(() => device.CreateMeshPipeline(new RhiMeshPipelineDesc { MeshShaderBytecode = default }));
        }
        else
        {
            MaterialShaderE2ETests.VerifyMeshDispatch(device, new SpirvDxcShaderCompiler());
        }
        AssertValidationClean(device);
    }

    private const string BindlessTexturedQuadShader = """
        cbuffer DrawConstants : register(b0)
        {
            uint textureIndex;
        };

        Texture2D<float4> textures[] : register(t0, space1);
        SamplerState linearClamp : register(s0);

        struct VertexInput
        {
            float3 position : POSITION;
            float2 uv : TEXCOORD0;
        };

        struct VertexOutput
        {
            float4 position : SV_Position;
            float2 uv : TEXCOORD0;
        };

        VertexOutput MainVS(VertexInput input)
        {
            VertexOutput output;
            output.position = float4(input.position, 1.0);
            output.uv = input.uv;
            return output;
        }

        float4 MainPS(VertexOutput input) : SV_Target0
        {
            return textures[textureIndex].Sample(linearClamp, input.uv);
        }
        """;

    private const string ComputeShader = """
        StructuredBuffer<uint> source : register(t0);
        RWStructuredBuffer<uint> results : register(u0);

        [numthreads(1, 1, 1)]
        void CSMain(uint3 dispatchThreadId : SV_DispatchThreadID)
        {
            results[dispatchThreadId.x] = source[dispatchThreadId.x] + 5;
        }
        """;

    private const string GeneratedTextureBindingComputeShader = """
        Texture2D<float4> sourceTexture : register(t0, space1);
        SamplerState sourceSampler : register(s0);
        RWStructuredBuffer<uint> results : register(u0);

        [numthreads(1, 1, 1)]
        void CSMain(uint3 dispatchThreadId : SV_DispatchThreadID)
        {
            float red = sourceTexture.SampleLevel(sourceSampler, float2(0.5, 0.5), 0).r;
            results[dispatchThreadId.x] = asuint(red);
        }
        """;

    private const string PushConstantComputeShader = """
        struct PushValues
        {
            uint4 values;
        };
        [[vk::push_constant]] ConstantBuffer<PushValues> pushValues;

        RWStructuredBuffer<uint> results : register(u0);

        [numthreads(1, 1, 1)]
        void CSMain(uint3 dispatchThreadId : SV_DispatchThreadID)
        {
            results[dispatchThreadId.x] = pushValues.values[dispatchThreadId.x];
        }
        """;

    private const string FourTargetShader = """
        struct VertexInput
        {
            float2 position : POSITION;
        };

        struct VertexOutput
        {
            float4 position : SV_Position;
        };

        VertexOutput MainVS(VertexInput input)
        {
            VertexOutput output;
            output.position = float4(input.position, 0.25, 1.0);
            return output;
        }

        struct PixelOutput
        {
            float4 target0 : SV_Target0;
            float4 target1 : SV_Target1;
            float4 target2 : SV_Target2;
            float4 target3 : SV_Target3;
        };

        PixelOutput MainPS()
        {
            PixelOutput output;
            output.target0 = float4(1, 0, 0, 1);
            output.target1 = float4(0, 1, 0, 1);
            output.target2 = float4(0, 0, 1, 1);
            output.target3 = float4(1, 1, 0, 1);
            return output;
        }
        """;

    private const string ConstantBufferShader = """
        cbuffer DrawConstants : register(b1)
        {
            float4 tint;
        };

        struct VertexInput
        {
            float2 position : POSITION;
        };

        struct VertexOutput
        {
            float4 position : SV_Position;
        };

        VertexOutput MainVS(VertexInput input)
        {
            VertexOutput output;
            output.position = float4(input.position, 0.0, 1.0);
            return output;
        }

        float4 MainPS() : SV_Target0
        {
            return tint;
        }
        """;

    private const string DepthOnlyShader = """
        struct VertexInput
        {
            float2 position : POSITION;
        };

        struct VertexOutput
        {
            float4 position : SV_Position;
        };

        VertexOutput MainVS(VertexInput input)
        {
            VertexOutput output;
            output.position = float4(input.position, 0.5, 1.0);
            return output;
        }

        void MainPS()
        {
        }
        """;

    [Fact]
    public void RendersDepthTestedAlphaBlendedQuadWithBindlessTexture()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }
        SpirvDxcShaderCompiler compiler = new();
        byte[] vertexShader = Compile(compiler, BindlessTexturedQuadShader, "MainVS", ShaderStage.Vertex);
        byte[] pixelShader = Compile(compiler, BindlessTexturedQuadShader, "MainPS", ShaderStage.Pixel);
        using VulkanRhiDevice device = CreateValidatedDevice();
        Assert.True(device.SupportsDescriptorIndexing);

        RhiPipelineHandle pipeline = default;
        RhiBufferHandle vertexBuffer = default;
        RhiTextureHandle sourceTexture = default;
        VulkanTextureViewHandle sourceView = default;
        RhiTextureHandle arrayTexture = default;
        VulkanTextureViewHandle arraySliceView = default;
        RhiTextureHandle colorTarget = default;
        RhiTextureHandle depthTarget = default;
        try
        {
            pipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = vertexShader,
                PixelShaderBytecode = pixelShader,
                VertexLayout =
                [
                    new RhiVertexElement("POSITION", 0, RhiVertexFormat.Float3, 0, 0),
                    new RhiVertexElement("TEXCOORD", 0, RhiVertexFormat.Float2, 0, 3 * sizeof(float))
                ],
                VertexStrideBytes = 5 * sizeof(float),
                ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm],
                DepthTargetFormat = RhiFormat.D32_Float,
                DepthMode = RhiDepthMode.ReadWriteLessEqual,
                BlendState = RhiBlendDesc.AlphaBlend,
                CullMode = RhiCullMode.None
            });

            float[] vertices =
            [
                -0.8f, -0.8f, 0.25f, 0, 1,
                 0.8f, -0.8f, 0.25f, 1, 1,
                 0.8f,  0.8f, 0.25f, 1, 0,
                -0.8f, -0.8f, 0.25f, 0, 1,
                 0.8f,  0.8f, 0.25f, 1, 0,
                -0.8f,  0.8f, 0.25f, 0, 0
            ];
            vertexBuffer = device.CreateBuffer(new RhiBufferDesc(
                (ulong)(vertices.Length * sizeof(float)),
                RhiBufferUsage.Vertex,
                RhiHeapType.Upload));
            device.UploadBufferData(vertexBuffer, vertices);

            sourceTexture = device.CreateTexture(new RhiTextureDesc(
                2,
                2,
                RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst,
                MipLevels: 2));
            device.UploadTextureMip(sourceTexture, new byte[16], 2, 2, 0);
            device.UploadTextureMip(sourceTexture, [200, 100, 50, 128], 1, 1, 1);
            sourceView = device.CreateTextureView(sourceTexture, mipLevel: 1);
            uint bindlessIndex = device.GetBindlessIndex(sourceView).Index;
            arrayTexture = device.CreateTexture(new RhiTextureDesc(
                2,
                2,
                RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.ShaderResource,
                ArraySize: 2));
            arraySliceView = device.CreateTextureView(arrayTexture, firstArraySlice: 1);
            Assert.True(device.GetBindlessIndex(arraySliceView).IsValid);

            colorTarget = CreateColorTarget(device);
            depthTarget = device.CreateTexture(new RhiTextureDesc(
                64,
                64,
                RhiFormat.D32_Float,
                RhiTextureUsage.DepthStencil));

            uint[] rootConstants = new uint[40];
            rootConstants[0] = bindlessIndex;

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList();
            commands.SetRenderTargets([colorTarget], depthTarget);
            commands.ClearRenderTarget(colorTarget, Color4.Black);
            commands.ClearDepthStencil(depthTarget);
            commands.SetViewport(new RhiViewport(0, 0, 64, 64));
            commands.SetScissor(new RhiScissorRect(0, 0, 64, 64));
            commands.SetPipeline(pipeline);
            commands.SetVertexBuffer(0, vertexBuffer, 5 * sizeof(float));
            commands.SetRootConstants(0, rootConstants);
            commands.DrawInstanced(6);
            device.Submit(commands);
            device.EndFrame();

            byte[] pixels = new byte[64 * 64 * 4];
            Assert.True(device.TryReadbackTexture2D(colorTarget, pixels, out uint width, out uint height));
            Assert.Equal(64u, width);
            Assert.Equal(64u, height);
            int center = ((32 * 64) + 32) * 4;
            Assert.InRange(pixels[center], (byte)99, (byte)101);
            Assert.InRange(pixels[center + 1], (byte)49, (byte)51);
            Assert.InRange(pixels[center + 2], (byte)24, (byte)26);
            Assert.Equal((byte)255, pixels[center + 3]);
            AssertValidationClean(device);
        }
        finally
        {
            if (sourceView.IsValid)
            {
                device.DestroyTextureView(sourceView);
            }

            if (arraySliceView.IsValid)
            {
                device.DestroyTextureView(arraySliceView);
            }

            DestroyResources(device, [vertexBuffer], [sourceTexture, arrayTexture, colorTarget, depthTarget], [pipeline]);
        }
    }

    [Fact]
    public void DispatchWritesDeviceLocalStorageBufferAndReadsItBack()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }
        SpirvDxcShaderCompiler compiler = new();
        byte[] computeShader = Compile(compiler, ComputeShader, "CSMain", ShaderStage.Compute);
        using VulkanRhiDevice device = CreateValidatedDevice();
        RhiPipelineHandle pipeline = default;
        RhiBufferHandle input = default;
        RhiBufferHandle output = default;
        try
        {
            pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
            {
                ComputeShaderBytecode = computeShader
            });
            input = device.CreateBuffer(new RhiBufferDesc(
                sizeof(uint),
                RhiBufferUsage.ShaderResource,
                RhiHeapType.Upload,
                sizeof(uint)));
            device.UploadBufferData(input, [0x1234ABCDu]);
            output = device.CreateBuffer(new RhiBufferDesc(
                sizeof(uint),
                RhiBufferUsage.UnorderedAccess | RhiBufferUsage.CopySrc,
                RhiHeapType.Default,
                sizeof(uint)));

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList(RhiQueueType.Compute);
            commands.SetPipeline(pipeline);
            commands.SetShaderResourceBuffer(0, input);
            commands.SetUnorderedAccessBuffer(0, output);
            commands.Dispatch(1, 1, 1);
            device.Submit(commands);
            device.EndFrame();

            Span<byte> bytes = stackalloc byte[sizeof(uint)];
            Assert.True(device.TryReadbackBuffer(output, bytes));
            Assert.Equal(0x1234ABD2u, BitConverter.ToUInt32(bytes));
            AssertValidationClean(device);
        }
        finally
        {
            DestroyResources(device, [input, output], [], [pipeline]);
        }
    }

    [Fact]
    public void GeneratedLayoutBindsSampledTextureSamplerAndAlignedStorageBuffer()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        SpirvDxcShaderCompiler compiler = new();
        byte[] computeShader = Compile(compiler, GeneratedTextureBindingComputeShader, "CSMain", ShaderStage.Compute);
        using VulkanRhiDevice device = CreateValidatedDevice();
        RhiPipelineHandle pipeline = default;
        RhiTextureHandle sourceTexture = default;
        RhiBufferHandle output = default;
        try
        {
            RhiShaderLayout oversizedConstants = new(
                new RhiShaderBinding(
                    0,
                    3,
                    RhiBindingKind.UniformBuffer,
                    RhiBindingVisibility.Compute,
                    Register: 0,
                    Space: 0,
                    ByteSize: checked((uint)(device.MaximumUniformBufferRange + sizeof(uint)))));
            Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateComputePipeline(new RhiComputePipelineDesc
            {
                ComputeShaderBytecode = computeShader,
                ShaderLayout = oversizedConstants
            }));

            RhiShaderLayout shaderLayout = new(
                new RhiShaderBinding(5, 8, RhiBindingKind.Texture2D, RhiBindingVisibility.Compute,
                    Register: 0, Space: 1, SampleType: RhiBindingSampleType.Float),
                new RhiShaderBinding(5, 9, RhiBindingKind.Sampler, RhiBindingVisibility.Compute,
                    Register: 0, Space: 0, SamplerType: RhiBindingSamplerType.Filtering),
                new RhiShaderBinding(5, 10, RhiBindingKind.ReadWriteStorageBuffer, RhiBindingVisibility.Compute,
                    Register: 0, Space: 0, HasDynamicOffset: true));
            pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
            {
                ComputeShaderBytecode = computeShader,
                ShaderLayout = shaderLayout
            });
            sourceTexture = device.CreateTexture(new RhiTextureDesc(
                1,
                1,
                RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst));
            device.UploadTexture2D(sourceTexture, [17, 34, 51, 255], 1, 1);

            ulong storageAlignment = device.MinimumStorageBufferOffsetAlignment;
            ulong outputOffset = storageAlignment;
            output = device.CreateBuffer(new RhiBufferDesc(
                outputOffset + sizeof(uint),
                RhiBufferUsage.UnorderedAccess | RhiBufferUsage.CopySrc,
                RhiHeapType.Default,
                sizeof(uint)));

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList(RhiQueueType.Compute);
            commands.SetPipeline(pipeline);
            Assert.Throws<ArgumentException>(() =>
                commands.SetShaderBuffer(5, 10, RhiBindingKind.ReadOnlyStorageBuffer, output, outputOffset));
            if (storageAlignment > 1)
            {
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    commands.SetShaderBuffer(5, 10, RhiBindingKind.ReadWriteStorageBuffer, output, outputOffset + 1));
            }
            commands.SetShaderTexture(5, 8, sourceTexture);
            commands.SetShaderSampler(5, 9, RhiBindingSamplerType.Filtering);
            Assert.Throws<InvalidOperationException>(() => commands.Dispatch(1, 1, 1));
            commands.SetShaderBuffer(5, 10, RhiBindingKind.ReadWriteStorageBuffer, output, outputOffset);
            commands.Dispatch(1, 1, 1);
            device.Submit(commands);
            device.EndFrame();

            Span<byte> bytes = stackalloc byte[sizeof(uint)];
            Assert.True(device.TryReadbackBuffer(output, bytes, outputOffset));
            float actualRed = BitConverter.UInt32BitsToSingle(BitConverter.ToUInt32(bytes));
            Assert.InRange(actualRed, 17f / 255f - 0.00001f, 17f / 255f + 0.00001f);
            AssertValidationClean(device);
        }
        finally
        {
            DestroyResources(device, [output], [sourceTexture], [pipeline]);
        }
    }

    [Fact]
    public void DispatchWritesAndReadsBackAlreadyCompiledPushConstantBlock()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        SpirvDxcShaderCompiler compiler = new();
        byte[] computeShader = Compile(compiler, PushConstantComputeShader, "CSMain", ShaderStage.Compute);
        using VulkanRhiDevice device = CreateValidatedDevice();
        RhiPipelineHandle pipeline = default;
        RhiBufferHandle output = default;
        try
        {
            RhiShaderLayout shaderLayout = new(
                new RhiShaderBinding(
                    9,
                    4,
                    RhiBindingKind.UniformBuffer,
                    RhiBindingVisibility.Compute,
                    Register: 0,
                    Space: 0,
                    ByteSize: 4 * sizeof(uint)),
                new RhiShaderBinding(
                    9,
                    7,
                    RhiBindingKind.ReadWriteStorageBuffer,
                    RhiBindingVisibility.Compute,
                    Register: 0,
                    Space: 0));
            pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
            {
                ComputeShaderBytecode = computeShader,
                ShaderLayout = shaderLayout
            });
            output = device.CreateBuffer(new RhiBufferDesc(
                4 * sizeof(uint),
                RhiBufferUsage.UnorderedAccess | RhiBufferUsage.CopySrc,
                RhiHeapType.Default,
                sizeof(uint)));

            uint[] expected = [0x12345678, 0xA5A55A5A, 0x0BADF00D, 0xC001D00D];
            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList(RhiQueueType.Compute);
            commands.SetPipeline(pipeline);
            commands.SetShaderBuffer(9, 7, RhiBindingKind.ReadWriteStorageBuffer, output);
            Assert.Throws<InvalidOperationException>(() => commands.Dispatch(1, 1, 1));
            commands.SetShaderConstants(9, 4, expected);
            commands.Dispatch(4, 1, 1);
            device.Submit(commands);
            device.EndFrame();

            Span<byte> bytes = stackalloc byte[4 * sizeof(uint)];
            Assert.True(device.TryReadbackBuffer(output, bytes));
            Assert.Equal(expected, MemoryMarshal.Cast<byte, uint>(bytes).ToArray());
            AssertValidationClean(device);
        }
        finally
        {
            DestroyResources(device, [output], [], [pipeline]);
        }
    }

    [Fact]
    public void RendersFourTargetsWithDepthStencilAndIndirectDrawTimestamps()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }
        SpirvDxcShaderCompiler compiler = new();
        byte[] vertexShader = Compile(compiler, FourTargetShader, "MainVS", ShaderStage.Vertex);
        byte[] pixelShader = Compile(compiler, FourTargetShader, "MainPS", ShaderStage.Pixel);
        using VulkanRhiDevice device = CreateValidatedDevice();
        RhiPipelineHandle pipeline = default;
        RhiBufferHandle vertexBuffer = default;
        RhiBufferHandle drawArguments = default;
        RhiTextureHandle depthTarget = default;
        RhiTextureHandle[] colorTargets = new RhiTextureHandle[4];
        try
        {
            pipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = vertexShader,
                PixelShaderBytecode = pixelShader,
                VertexLayout = [new RhiVertexElement("POSITION", 0, RhiVertexFormat.Float2, 0, 0)],
                VertexStrideBytes = 2 * sizeof(float),
                ColorTargetFormats =
                [
                    RhiFormat.R8G8B8A8_UNorm,
                    RhiFormat.R8G8B8A8_UNorm,
                    RhiFormat.R8G8B8A8_UNorm,
                    RhiFormat.R8G8B8A8_UNorm
                ],
                DepthTargetFormat = RhiFormat.D24_UNorm_S8_UInt,
                DepthMode = RhiDepthMode.ReadWriteLessEqual,
                Stencil = new RhiStencilDesc
                {
                    Enabled = true,
                    ReadMask = 0xFF,
                    WriteMask = 0xFF,
                    Compare = RhiCompareFunc.Always,
                    PassOp = RhiStencilOp.Replace,
                    FailOp = RhiStencilOp.Keep,
                    DepthFailOp = RhiStencilOp.Keep
                },
                CullMode = RhiCullMode.None
            });

            float[] vertices = [-0.75f, -0.75f, 0.75f, -0.75f, 0, 0.75f];
            vertexBuffer = device.CreateBuffer(new RhiBufferDesc(
                (ulong)(vertices.Length * sizeof(float)),
                RhiBufferUsage.Vertex,
                RhiHeapType.Upload));
            device.UploadBufferData(vertexBuffer, vertices);

            uint[] indirectArguments = [3, 1, 0, 0];
            drawArguments = device.CreateBuffer(new RhiBufferDesc(
                (ulong)(indirectArguments.Length * sizeof(uint)),
                RhiBufferUsage.IndirectArgument,
                RhiHeapType.Upload));
            device.UploadBufferData(drawArguments, indirectArguments);

            for (int i = 0; i < colorTargets.Length; i++)
            {
                colorTargets[i] = CreateColorTarget(device);
            }

            depthTarget = device.CreateTexture(new RhiTextureDesc(
                64,
                64,
                RhiFormat.D24_UNorm_S8_UInt,
                RhiTextureUsage.DepthStencil));

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList();
            commands.SetRenderTargets(colorTargets, depthTarget);
            foreach (RhiTextureHandle target in colorTargets)
            {
                commands.ClearRenderTarget(target, Color4.Black);
            }

            commands.ClearDepthStencil(depthTarget);
            commands.SetViewport(new RhiViewport(0, 0, 64, 64));
            commands.SetScissor(new RhiScissorRect(0, 0, 64, 64));
            commands.SetPipeline(pipeline);
            commands.SetStencilReference(7);
            commands.SetVertexBuffer(0, vertexBuffer, 2 * sizeof(float));
            commands.BeginProfileScope("four-target-indirect");
            commands.DrawIndirect(drawArguments);
            commands.EndProfileScope();
            device.Submit(commands);
            device.EndFrame();
            device.WaitIdle();

            byte[] pixels = new byte[64 * 64 * 4];
            Assert.True(device.TryReadbackTexture2D(colorTargets[0], pixels, out _, out _));
            int center = ((32 * 64) + 32) * 4;
            Assert.Equal((byte)255, pixels[center]);
            Assert.Equal((byte)0, pixels[center + 1]);
            Assert.Equal((byte)0, pixels[center + 2]);
            Assert.Equal((byte)255, pixels[center + 3]);
            Assert.True(device.LastGpuFrameTimeMs > 0);
            ReadOnlySpan<GpuPassTiming> timings = device.GetLastGpuPassTimings();
            Assert.Single(timings.ToArray());
            Assert.Equal("four-target-indirect", timings[0].Name);
            Assert.True(timings[0].DurationMs >= 0);
            AssertValidationClean(device);
        }
        finally
        {
            DestroyResources(device, [vertexBuffer, drawArguments], colorTargets.Append(depthTarget).ToArray(), [pipeline]);
        }
    }

    [Fact]
    public void RebindsSet0ConstantBuffersBetweenDrawsInOneCommandList()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }
        SpirvDxcShaderCompiler compiler = new();
        byte[] vertexShader = Compile(compiler, ConstantBufferShader, "MainVS", ShaderStage.Vertex);
        byte[] pixelShader = Compile(compiler, ConstantBufferShader, "MainPS", ShaderStage.Pixel);
        using VulkanRhiDevice device = CreateValidatedDevice();
        RhiPipelineHandle pipeline = default;
        RhiBufferHandle vertexBuffer = default;
        RhiBufferHandle firstConstants = default;
        RhiBufferHandle secondConstants = default;
        RhiTextureHandle colorTarget = default;
        try
        {
            pipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = vertexShader,
                PixelShaderBytecode = pixelShader,
                VertexLayout = [new RhiVertexElement("POSITION", 0, RhiVertexFormat.Float2, 0, 0)],
                VertexStrideBytes = 2 * sizeof(float),
                ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm],
                DepthTargetFormat = RhiFormat.Unknown,
                DepthMode = RhiDepthMode.Disabled,
                CullMode = RhiCullMode.None
            });

            float[] vertices = [-0.8f, -0.8f, 0.8f, -0.8f, 0.8f, 0.8f, -0.8f, -0.8f, 0.8f, 0.8f, -0.8f, 0.8f];
            vertexBuffer = device.CreateBuffer(new RhiBufferDesc(
                (ulong)(vertices.Length * sizeof(float)),
                RhiBufferUsage.Vertex,
                RhiHeapType.Upload));
            device.UploadBufferData(vertexBuffer, vertices);
            firstConstants = device.CreateBuffer(new RhiBufferDesc(4 * sizeof(float), RhiBufferUsage.Constant, RhiHeapType.Upload));
            secondConstants = device.CreateBuffer(new RhiBufferDesc(4 * sizeof(float), RhiBufferUsage.Constant, RhiHeapType.Upload));
            device.UploadBufferData(firstConstants, new float[] { 1, 0, 0, 1 });
            device.UploadBufferData(secondConstants, new float[] { 0, 1, 0, 1 });
            colorTarget = CreateColorTarget(device);

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList();
            commands.SetRenderTargets([colorTarget]);
            commands.ClearRenderTarget(colorTarget, Color4.Black);
            commands.SetViewport(new RhiViewport(0, 0, 64, 64));
            commands.SetScissor(new RhiScissorRect(0, 0, 64, 64));
            commands.SetPipeline(pipeline);
            commands.SetVertexBuffer(0, vertexBuffer, 2 * sizeof(float));
            commands.SetConstantBuffer(1, firstConstants);
            commands.DrawInstanced(6);
            commands.SetConstantBuffer(1, secondConstants);
            commands.DrawInstanced(6);
            device.Submit(commands);
            device.EndFrame();

            byte[] pixels = new byte[64 * 64 * 4];
            Assert.True(device.TryReadbackTexture2D(colorTarget, pixels, out _, out _));
            int center = ((32 * 64) + 32) * 4;
            Assert.Equal((byte)0, pixels[center]);
            Assert.Equal((byte)255, pixels[center + 1]);
            Assert.Equal((byte)0, pixels[center + 2]);
            Assert.Equal((byte)255, pixels[center + 3]);
            AssertValidationClean(device);
        }
        finally
        {
            DestroyResources(device, [vertexBuffer, firstConstants, secondConstants], [colorTarget], [pipeline]);
        }
    }

    [Fact]
    public void ReusesCommandBuffersAndTimestampQueriesAcrossSixFrames()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }
        using VulkanRhiDevice device = CreateValidatedDevice();
        for (int frame = 0; frame < 6; frame++)
        {
            device.BeginFrame();
            using (VulkanCommandList first = (VulkanCommandList)device.AcquireCommandList())
            using (VulkanCommandList second = (VulkanCommandList)device.AcquireCommandList())
            {
                Assert.Throws<InvalidOperationException>(() => device.Submit(second));
                device.Submit(first);
                device.Submit(second);
            }

            device.EndFrame();
        }

        device.WaitIdle();
        Assert.Equal(6ul, device.CurrentFrameIndex);
        Assert.True(device.LastGpuFrameTimeMs > 0);
        AssertValidationClean(device);
    }

    [Fact]
    public void SupportsDepthOnlyPipelinesAndSampledD24S8Views()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }
        SpirvDxcShaderCompiler compiler = new();
        byte[] colorVertex = Compile(compiler, ConstantBufferShader, "MainVS", ShaderStage.Vertex);
        byte[] colorPixel = Compile(compiler, ConstantBufferShader, "MainPS", ShaderStage.Pixel);
        byte[] depthVertex = Compile(compiler, DepthOnlyShader, "MainVS", ShaderStage.Vertex);
        byte[] depthPixel = Compile(compiler, DepthOnlyShader, "MainPS", ShaderStage.Pixel);
        using VulkanRhiDevice device = CreateValidatedDevice();
        Assert.True(device.SupportsDescriptorIndexing);
        RhiPipelineHandle depthDisabledPipeline = default;
        RhiPipelineHandle depthOnlyPipeline = default;
        RhiBufferHandle vertexBuffer = default;
        RhiBufferHandle constants = default;
        RhiTextureHandle colorTarget = default;
        RhiTextureHandle depthTarget = default;
        RhiTextureHandle sampledDepth = default;
        try
        {
            depthDisabledPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = colorVertex,
                PixelShaderBytecode = colorPixel,
                VertexLayout = [new RhiVertexElement("POSITION", 0, RhiVertexFormat.Float2, 0, 0)],
                VertexStrideBytes = 2 * sizeof(float),
                ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm],
                DepthTargetFormat = RhiFormat.D24_UNorm_S8_UInt,
                DepthMode = RhiDepthMode.Disabled,
                CullMode = RhiCullMode.None
            });
            depthOnlyPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
            {
                VertexShaderBytecode = depthVertex,
                PixelShaderBytecode = depthPixel,
                VertexLayout = [new RhiVertexElement("POSITION", 0, RhiVertexFormat.Float2, 0, 0)],
                VertexStrideBytes = 2 * sizeof(float),
                ColorTargetFormats = [],
                DepthTargetFormat = RhiFormat.D24_UNorm_S8_UInt,
                DepthMode = RhiDepthMode.ReadWriteLessEqual,
                CullMode = RhiCullMode.None
            });

            float[] vertices = [-0.8f, -0.8f, 0.8f, -0.8f, 0, 0.8f];
            vertexBuffer = device.CreateBuffer(new RhiBufferDesc(
                (ulong)(vertices.Length * sizeof(float)),
                RhiBufferUsage.Vertex,
                RhiHeapType.Upload));
            device.UploadBufferData(vertexBuffer, vertices);
            constants = device.CreateBuffer(new RhiBufferDesc(4 * sizeof(float), RhiBufferUsage.Constant, RhiHeapType.Upload));
            device.UploadBufferData(constants, new float[] { 1, 0, 0, 1 });
            colorTarget = CreateColorTarget(device);
            depthTarget = device.CreateTexture(new RhiTextureDesc(
                64,
                64,
                RhiFormat.D24_UNorm_S8_UInt,
                RhiTextureUsage.DepthStencil));
            sampledDepth = device.CreateTexture(new RhiTextureDesc(
                64,
                64,
                RhiFormat.D24_UNorm_S8_UInt,
                RhiTextureUsage.ShaderResource | RhiTextureUsage.DepthStencil));
            Assert.True(device.GetBindlessIndex(sampledDepth).IsValid);

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList();
            commands.SetTexture(0, sampledDepth);
            commands.SetViewport(new RhiViewport(0, 0, 64, 64));
            commands.SetScissor(new RhiScissorRect(0, 0, 64, 64));
            commands.SetRenderTargets([colorTarget], depthTarget);
            commands.ClearRenderTarget(colorTarget, Color4.Black);
            commands.ClearDepthStencil(depthTarget);
            commands.SetPipeline(depthDisabledPipeline);
            commands.SetVertexBuffer(0, vertexBuffer, 2 * sizeof(float));
            commands.SetConstantBuffer(1, constants);
            commands.DrawInstanced(3);

            commands.SetRenderTargets(ReadOnlySpan<RhiTextureHandle>.Empty, depthTarget);
            commands.ClearDepthStencil(depthTarget);
            commands.SetPipeline(depthOnlyPipeline);
            commands.DrawInstanced(3);
            device.Submit(commands);
            device.EndFrame();
            AssertValidationClean(device);
        }
        finally
        {
            DestroyResources(
                device,
                [vertexBuffer, constants],
                [colorTarget, depthTarget, sampledDepth],
                [depthDisabledPipeline, depthOnlyPipeline]);
        }
    }

    private static VulkanRhiDevice CreateValidatedDevice()
    {
        return new VulkanRhiDevice(new VulkanRhiOptions
        {
            EnableValidation = true,
            RequireValidation = false,
            InitialWidth = 64,
            InitialHeight = 64
        });
    }

    private static byte[] Compile(SpirvDxcShaderCompiler compiler, string source, string entryPoint, ShaderStage stage)
    {
        return compiler.Compile(new ShaderCompileRequest("Vulkan wave-two ABI", source, entryPoint, stage)).Bytecode;
    }

    private static RhiTextureHandle CreateColorTarget(VulkanRhiDevice device)
    {
        return device.CreateTexture(new RhiTextureDesc(
            64,
            64,
            RhiFormat.R8G8B8A8_UNorm,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.CopySrc));
    }

    private static void AssertValidationClean(VulkanRhiDevice device)
    {
        device.WaitIdle();
        Assert.True(
            device.ValidationErrorCount == 0,
            $"Validation errors: {string.Join(Environment.NewLine, device.ValidationMessages)}");
    }

    private static void DestroyResources(
        VulkanRhiDevice device,
        RhiBufferHandle[] buffers,
        RhiTextureHandle[] textures,
        RhiPipelineHandle[] pipelines)
    {
        foreach (RhiBufferHandle buffer in buffers)
        {
            if (buffer.IsValid)
            {
                device.DestroyBuffer(buffer);
            }
        }

        foreach (RhiTextureHandle texture in textures)
        {
            if (texture.IsValid)
            {
                device.DestroyTexture(texture);
            }
        }

        foreach (RhiPipelineHandle pipeline in pipelines)
        {
            if (pipeline.IsValid)
            {
                device.DestroyPipeline(pipeline);
            }
        }
    }
}
