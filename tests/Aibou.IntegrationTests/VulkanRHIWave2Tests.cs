using System.Runtime.InteropServices;
using Aibou.Core.Math;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class VulkanRHIWave2Tests
{
    [Fact]
    public void MeshShaderCapabilityMatchesTaskMeshDispatch()
    {
        using var device = CreateValidatedDevice();
        if (device.Capabilities.MeshShaderTier == 0)
        {
            Assert.Throws<NotSupportedException>(() => device.CreateMeshPipeline(new RHIMeshPipelineDesc { MeshShaderBytecode = default }));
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
        using VulkanRHIDevice device = CreateValidatedDevice();
        Assert.True(device.SupportsDescriptorIndexing);

        RHIPipelineHandle pipeline = default;
        RHIBufferHandle vertexBuffer = default;
        RHITextureHandle sourceTexture = default;
        VulkanTextureViewHandle sourceView = default;
        RHITextureHandle arrayTexture = default;
        VulkanTextureViewHandle arraySliceView = default;
        RHITextureHandle colorTarget = default;
        RHITextureHandle depthTarget = default;
        try
        {
            pipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
            {
                VertexShaderBytecode = vertexShader,
                PixelShaderBytecode = pixelShader,
                VertexLayout =
                [
                    new RHIVertexElement("POSITION", 0, RHIVertexFormat.Float3, 0, 0),
                    new RHIVertexElement("TEXCOORD", 0, RHIVertexFormat.Float2, 0, 3 * sizeof(float))
                ],
                VertexStrideBytes = 5 * sizeof(float),
                ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm],
                DepthTargetFormat = RHIFormat.D32_Float,
                DepthMode = RHIDepthMode.ReadWriteLessEqual,
                BlendState = RHIBlendDesc.AlphaBlend,
                CullMode = RHICullMode.None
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
            vertexBuffer = device.CreateBuffer(new RHIBufferDesc(
                (ulong)(vertices.Length * sizeof(float)),
                RHIBufferUsage.Vertex,
                RHIHeapType.Upload));
            device.UploadBufferData(vertexBuffer, vertices);

            sourceTexture = device.CreateTexture(new RHITextureDesc(
                2,
                2,
                RHIFormat.R8G8B8A8_UNorm,
                RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst,
                MipLevels: 2));
            device.UploadTextureMip(sourceTexture, new byte[16], 2, 2, 0);
            device.UploadTextureMip(sourceTexture, [200, 100, 50, 128], 1, 1, 1);
            sourceView = device.CreateTextureView(sourceTexture, mipLevel: 1);
            uint bindlessIndex = device.GetBindlessIndex(sourceView).Index;
            arrayTexture = device.CreateTexture(new RHITextureDesc(
                2,
                2,
                RHIFormat.R8G8B8A8_UNorm,
                RHITextureUsage.ShaderResource,
                ArraySize: 2));
            arraySliceView = device.CreateTextureView(arrayTexture, firstArraySlice: 1);
            Assert.True(device.GetBindlessIndex(arraySliceView).IsValid);

            colorTarget = CreateColorTarget(device);
            depthTarget = device.CreateTexture(new RHITextureDesc(
                64,
                64,
                RHIFormat.D32_Float,
                RHITextureUsage.DepthStencil));

            uint[] rootConstants = new uint[40];
            rootConstants[0] = bindlessIndex;

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList();
            commands.SetRenderTargets([colorTarget], depthTarget);
            commands.ClearRenderTarget(colorTarget, Color4.Black);
            commands.ClearDepthStencil(depthTarget);
            commands.SetViewport(new RHIViewport(0, 0, 64, 64));
            commands.SetScissor(new RHIScissorRect(0, 0, 64, 64));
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
        using VulkanRHIDevice device = CreateValidatedDevice();
        RHIPipelineHandle pipeline = default;
        RHIBufferHandle input = default;
        RHIBufferHandle output = default;
        try
        {
            pipeline = device.CreateComputePipeline(new RHIComputePipelineDesc
            {
                ComputeShaderBytecode = computeShader
            });
            input = device.CreateBuffer(new RHIBufferDesc(
                sizeof(uint),
                RHIBufferUsage.ShaderResource,
                RHIHeapType.Upload,
                sizeof(uint)));
            device.UploadBufferData(input, [0x1234ABCDu]);
            output = device.CreateBuffer(new RHIBufferDesc(
                sizeof(uint),
                RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopySrc,
                RHIHeapType.Default,
                sizeof(uint)));

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList(RHIQueueType.Compute);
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
        using VulkanRHIDevice device = CreateValidatedDevice();
        RHIPipelineHandle pipeline = default;
        RHITextureHandle sourceTexture = default;
        RHIBufferHandle output = default;
        try
        {
            RHIShaderLayout oversizedConstants = new(
                new RHIShaderBinding(
                    0,
                    3,
                    RHIBindingKind.UniformBuffer,
                    RHIBindingVisibility.Compute,
                    Register: 0,
                    Space: 0,
                    ByteSize: checked((uint)(device.MaximumUniformBufferRange + sizeof(uint)))));
            Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateComputePipeline(new RHIComputePipelineDesc
            {
                ComputeShaderBytecode = computeShader,
                ShaderLayout = oversizedConstants
            }));

            RHIShaderLayout shaderLayout = new(
                new RHIShaderBinding(5, 8, RHIBindingKind.Texture2D, RHIBindingVisibility.Compute,
                    Register: 0, Space: 1, SampleType: RHIBindingSampleType.Float),
                new RHIShaderBinding(5, 9, RHIBindingKind.Sampler, RHIBindingVisibility.Compute,
                    Register: 0, Space: 0, SamplerType: RHIBindingSamplerType.Filtering),
                new RHIShaderBinding(5, 10, RHIBindingKind.ReadWriteStorageBuffer, RHIBindingVisibility.Compute,
                    Register: 0, Space: 0, HasDynamicOffset: true));
            pipeline = device.CreateComputePipeline(new RHIComputePipelineDesc
            {
                ComputeShaderBytecode = computeShader,
                ShaderLayout = shaderLayout
            });
            sourceTexture = device.CreateTexture(new RHITextureDesc(
                1,
                1,
                RHIFormat.R8G8B8A8_UNorm,
                RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst));
            device.UploadTexture2D(sourceTexture, [17, 34, 51, 255], 1, 1);

            ulong storageAlignment = device.MinimumStorageBufferOffsetAlignment;
            ulong outputOffset = storageAlignment;
            output = device.CreateBuffer(new RHIBufferDesc(
                outputOffset + sizeof(uint),
                RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopySrc,
                RHIHeapType.Default,
                sizeof(uint)));

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList(RHIQueueType.Compute);
            commands.SetPipeline(pipeline);
            Assert.Throws<ArgumentException>(() =>
                commands.SetShaderBuffer(5, 10, RHIBindingKind.ReadOnlyStorageBuffer, output, outputOffset));
            if (storageAlignment > 1)
            {
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    commands.SetShaderBuffer(5, 10, RHIBindingKind.ReadWriteStorageBuffer, output, outputOffset + 1));
            }
            commands.SetShaderTexture(5, 8, sourceTexture);
            commands.SetShaderSampler(5, 9, RHIBindingSamplerType.Filtering);
            Assert.Throws<InvalidOperationException>(() => commands.Dispatch(1, 1, 1));
            commands.SetShaderBuffer(5, 10, RHIBindingKind.ReadWriteStorageBuffer, output, outputOffset);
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
        using VulkanRHIDevice device = CreateValidatedDevice();
        RHIPipelineHandle pipeline = default;
        RHIBufferHandle output = default;
        try
        {
            RHIShaderLayout shaderLayout = new(
                new RHIShaderBinding(
                    9,
                    4,
                    RHIBindingKind.UniformBuffer,
                    RHIBindingVisibility.Compute,
                    Register: 0,
                    Space: 0,
                    ByteSize: 4 * sizeof(uint)),
                new RHIShaderBinding(
                    9,
                    7,
                    RHIBindingKind.ReadWriteStorageBuffer,
                    RHIBindingVisibility.Compute,
                    Register: 0,
                    Space: 0));
            pipeline = device.CreateComputePipeline(new RHIComputePipelineDesc
            {
                ComputeShaderBytecode = computeShader,
                ShaderLayout = shaderLayout
            });
            output = device.CreateBuffer(new RHIBufferDesc(
                4 * sizeof(uint),
                RHIBufferUsage.UnorderedAccess | RHIBufferUsage.CopySrc,
                RHIHeapType.Default,
                sizeof(uint)));

            uint[] expected = [0x12345678, 0xA5A55A5A, 0x0BADF00D, 0xC001D00D];
            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList(RHIQueueType.Compute);
            commands.SetPipeline(pipeline);
            commands.SetShaderBuffer(9, 7, RHIBindingKind.ReadWriteStorageBuffer, output);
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
        using VulkanRHIDevice device = CreateValidatedDevice();
        RHIPipelineHandle pipeline = default;
        RHIBufferHandle vertexBuffer = default;
        RHIBufferHandle drawArguments = default;
        RHITextureHandle depthTarget = default;
        RHITextureHandle[] colorTargets = new RHITextureHandle[4];
        try
        {
            pipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
            {
                VertexShaderBytecode = vertexShader,
                PixelShaderBytecode = pixelShader,
                VertexLayout = [new RHIVertexElement("POSITION", 0, RHIVertexFormat.Float2, 0, 0)],
                VertexStrideBytes = 2 * sizeof(float),
                ColorTargetFormats =
                [
                    RHIFormat.R8G8B8A8_UNorm,
                    RHIFormat.R8G8B8A8_UNorm,
                    RHIFormat.R8G8B8A8_UNorm,
                    RHIFormat.R8G8B8A8_UNorm
                ],
                DepthTargetFormat = RHIFormat.D24_UNorm_S8_UInt,
                DepthMode = RHIDepthMode.ReadWriteLessEqual,
                Stencil = new RHIStencilDesc
                {
                    Enabled = true,
                    ReadMask = 0xFF,
                    WriteMask = 0xFF,
                    Compare = RHICompareFunc.Always,
                    PassOp = RHIStencilOp.Replace,
                    FailOp = RHIStencilOp.Keep,
                    DepthFailOp = RHIStencilOp.Keep
                },
                CullMode = RHICullMode.None
            });

            float[] vertices = [-0.75f, -0.75f, 0.75f, -0.75f, 0, 0.75f];
            vertexBuffer = device.CreateBuffer(new RHIBufferDesc(
                (ulong)(vertices.Length * sizeof(float)),
                RHIBufferUsage.Vertex,
                RHIHeapType.Upload));
            device.UploadBufferData(vertexBuffer, vertices);

            uint[] indirectArguments = [3, 1, 0, 0];
            drawArguments = device.CreateBuffer(new RHIBufferDesc(
                (ulong)(indirectArguments.Length * sizeof(uint)),
                RHIBufferUsage.IndirectArgument,
                RHIHeapType.Upload));
            device.UploadBufferData(drawArguments, indirectArguments);

            for (int i = 0; i < colorTargets.Length; i++)
            {
                colorTargets[i] = CreateColorTarget(device);
            }

            depthTarget = device.CreateTexture(new RHITextureDesc(
                64,
                64,
                RHIFormat.D24_UNorm_S8_UInt,
                RHITextureUsage.DepthStencil));

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList();
            commands.SetRenderTargets(colorTargets, depthTarget);
            foreach (RHITextureHandle target in colorTargets)
            {
                commands.ClearRenderTarget(target, Color4.Black);
            }

            commands.ClearDepthStencil(depthTarget);
            commands.SetViewport(new RHIViewport(0, 0, 64, 64));
            commands.SetScissor(new RHIScissorRect(0, 0, 64, 64));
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
        using VulkanRHIDevice device = CreateValidatedDevice();
        RHIPipelineHandle pipeline = default;
        RHIBufferHandle vertexBuffer = default;
        RHIBufferHandle firstConstants = default;
        RHIBufferHandle secondConstants = default;
        RHITextureHandle colorTarget = default;
        try
        {
            pipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
            {
                VertexShaderBytecode = vertexShader,
                PixelShaderBytecode = pixelShader,
                VertexLayout = [new RHIVertexElement("POSITION", 0, RHIVertexFormat.Float2, 0, 0)],
                VertexStrideBytes = 2 * sizeof(float),
                ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm],
                DepthTargetFormat = RHIFormat.Unknown,
                DepthMode = RHIDepthMode.Disabled,
                CullMode = RHICullMode.None
            });

            float[] vertices = [-0.8f, -0.8f, 0.8f, -0.8f, 0.8f, 0.8f, -0.8f, -0.8f, 0.8f, 0.8f, -0.8f, 0.8f];
            vertexBuffer = device.CreateBuffer(new RHIBufferDesc(
                (ulong)(vertices.Length * sizeof(float)),
                RHIBufferUsage.Vertex,
                RHIHeapType.Upload));
            device.UploadBufferData(vertexBuffer, vertices);
            firstConstants = device.CreateBuffer(new RHIBufferDesc(4 * sizeof(float), RHIBufferUsage.Constant, RHIHeapType.Upload));
            secondConstants = device.CreateBuffer(new RHIBufferDesc(4 * sizeof(float), RHIBufferUsage.Constant, RHIHeapType.Upload));
            device.UploadBufferData(firstConstants, new float[] { 1, 0, 0, 1 });
            device.UploadBufferData(secondConstants, new float[] { 0, 1, 0, 1 });
            colorTarget = CreateColorTarget(device);

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList();
            commands.SetRenderTargets([colorTarget]);
            commands.ClearRenderTarget(colorTarget, Color4.Black);
            commands.SetViewport(new RHIViewport(0, 0, 64, 64));
            commands.SetScissor(new RHIScissorRect(0, 0, 64, 64));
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
        using VulkanRHIDevice device = CreateValidatedDevice();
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
        using VulkanRHIDevice device = CreateValidatedDevice();
        Assert.True(device.SupportsDescriptorIndexing);
        RHIPipelineHandle depthDisabledPipeline = default;
        RHIPipelineHandle depthOnlyPipeline = default;
        RHIBufferHandle vertexBuffer = default;
        RHIBufferHandle constants = default;
        RHITextureHandle colorTarget = default;
        RHITextureHandle depthTarget = default;
        RHITextureHandle sampledDepth = default;
        try
        {
            depthDisabledPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
            {
                VertexShaderBytecode = colorVertex,
                PixelShaderBytecode = colorPixel,
                VertexLayout = [new RHIVertexElement("POSITION", 0, RHIVertexFormat.Float2, 0, 0)],
                VertexStrideBytes = 2 * sizeof(float),
                ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm],
                DepthTargetFormat = RHIFormat.D24_UNorm_S8_UInt,
                DepthMode = RHIDepthMode.Disabled,
                CullMode = RHICullMode.None
            });
            depthOnlyPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
            {
                VertexShaderBytecode = depthVertex,
                PixelShaderBytecode = depthPixel,
                VertexLayout = [new RHIVertexElement("POSITION", 0, RHIVertexFormat.Float2, 0, 0)],
                VertexStrideBytes = 2 * sizeof(float),
                ColorTargetFormats = [],
                DepthTargetFormat = RHIFormat.D24_UNorm_S8_UInt,
                DepthMode = RHIDepthMode.ReadWriteLessEqual,
                CullMode = RHICullMode.None
            });

            float[] vertices = [-0.8f, -0.8f, 0.8f, -0.8f, 0, 0.8f];
            vertexBuffer = device.CreateBuffer(new RHIBufferDesc(
                (ulong)(vertices.Length * sizeof(float)),
                RHIBufferUsage.Vertex,
                RHIHeapType.Upload));
            device.UploadBufferData(vertexBuffer, vertices);
            constants = device.CreateBuffer(new RHIBufferDesc(4 * sizeof(float), RHIBufferUsage.Constant, RHIHeapType.Upload));
            device.UploadBufferData(constants, new float[] { 1, 0, 0, 1 });
            colorTarget = CreateColorTarget(device);
            depthTarget = device.CreateTexture(new RHITextureDesc(
                64,
                64,
                RHIFormat.D24_UNorm_S8_UInt,
                RHITextureUsage.DepthStencil));
            sampledDepth = device.CreateTexture(new RHITextureDesc(
                64,
                64,
                RHIFormat.D24_UNorm_S8_UInt,
                RHITextureUsage.ShaderResource | RHITextureUsage.DepthStencil));
            Assert.True(device.GetBindlessIndex(sampledDepth).IsValid);

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList();
            commands.SetTexture(0, sampledDepth);
            commands.SetViewport(new RHIViewport(0, 0, 64, 64));
            commands.SetScissor(new RHIScissorRect(0, 0, 64, 64));
            commands.SetRenderTargets([colorTarget], depthTarget);
            commands.ClearRenderTarget(colorTarget, Color4.Black);
            commands.ClearDepthStencil(depthTarget);
            commands.SetPipeline(depthDisabledPipeline);
            commands.SetVertexBuffer(0, vertexBuffer, 2 * sizeof(float));
            commands.SetConstantBuffer(1, constants);
            commands.DrawInstanced(3);

            commands.SetRenderTargets(ReadOnlySpan<RHITextureHandle>.Empty, depthTarget);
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

    private static VulkanRHIDevice CreateValidatedDevice()
    {
        return new VulkanRHIDevice(new VulkanRHIOptions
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

    private static RHITextureHandle CreateColorTarget(VulkanRHIDevice device)
    {
        return device.CreateTexture(new RHITextureDesc(
            64,
            64,
            RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.RenderTarget | RHITextureUsage.CopySrc));
    }

    private static void AssertValidationClean(VulkanRHIDevice device)
    {
        device.WaitIdle();
        Assert.True(
            device.ValidationErrorCount == 0,
            $"Validation errors: {string.Join(Environment.NewLine, device.ValidationMessages)}");
    }

    private static void DestroyResources(
        VulkanRHIDevice device,
        RHIBufferHandle[] buffers,
        RHITextureHandle[] textures,
        RHIPipelineHandle[] pipelines)
    {
        foreach (RHIBufferHandle buffer in buffers)
        {
            if (buffer.IsValid)
            {
                device.DestroyBuffer(buffer);
            }
        }

        foreach (RHITextureHandle texture in textures)
        {
            if (texture.IsValid)
            {
                device.DestroyTexture(texture);
            }
        }

        foreach (RHIPipelineHandle pipeline in pipelines)
        {
            if (pipeline.IsValid)
            {
                device.DestroyPipeline(pipeline);
            }
        }
    }
}
