using System.Diagnostics;
using Aibou.Core.Math;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class VulkanRHIWave1Tests
{
    [Fact]
    public void VulkanPortraitReadbackPreservesBothMotionChannelsAndRejectsShortHdrStorage()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            throw Xunit.Sdk.SkipException.ForSkip("Vulkan runtime or SPIR-V compiler unavailable.");
        }

        using var device = new VulkanRHIDevice(new VulkanRHIOptions { EnableValidation = true });
        const RHITextureUsage usage = RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc | RHITextureUsage.CopyDst;
        var motion = device.CreateTexture(new RHITextureDesc(2, 1, RHIFormat.R16G16_Float, usage));
        var hdr = device.CreateTexture(new RHITextureDesc(2, 1, RHIFormat.R16G16B16A16_Float, usage));
        byte[] values = [0, 60, 0, 188, 0, 56, 0, 184];
        device.UploadTexture2D(motion, values, 2, 1);
        device.BeginFrame();
        device.EndFrame();

        byte[] result = new byte[values.Length];
        Assert.False(device.TryReadbackTexture2D(hdr, result, out _, out _));
        Assert.True(device.TryReadbackTexture2D(motion, result, out _, out _));
        Assert.Equal(values, result);
        Assert.Equal(0, device.ValidationErrorCount);
    }

    [Fact]
    public void VulkanRejectsAttachmentCapacityOverflow()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }
        using var device = new VulkanRHIDevice(new VulkanRHIOptions());
        Assert.Equal(4, device.Capabilities.MaxColorAttachments);
        Assert.Throws<ArgumentOutOfRangeException>(() => device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = default,
            PixelShaderBytecode = default,
            ColorTargetFormats = new RHIFormat[5]
        }));
        device.BeginFrame();
        using var commands = (VulkanCommandList)device.AcquireCommandList();
        Assert.Throws<ArgumentOutOfRangeException>(() => commands.SetRenderTargets(new RHITextureHandle[5]));
        device.Submit(commands);
        device.EndFrame();
    }

    [Fact]
    public void VulkanMultisampledColorAttachment_UsesMatchingPipelineAndExplicitResolve()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        using var device = new VulkanRHIDevice(new VulkanRHIOptions());
        if (device.Capabilities.MaxTextureSampleCount < 4)
        {
            return;
        }

        string cacheDirectory = Path.Combine(AppContext.BaseDirectory, "VulkanMsaaResolve", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cacheDirectory);
        RHITextureHandle multisampled = default;
        RHITextureHandle resolved = default;
        RHIPipelineHandle pipeline = default;
        try
        {
            SpirvDxcShaderCompiler compiler = new(cacheDirectory: cacheDirectory);
            byte[] vertex = compiler.Compile(new ShaderCompileRequest(
                "Vulkan MSAA fixture", TriangleShader, "MainVS", ShaderStage.Vertex)).Bytecode;
            byte[] pixel = compiler.Compile(new ShaderCompileRequest(
                "Vulkan MSAA fixture", TriangleShader, "MainPS", ShaderStage.Pixel)).Bytecode;
            pipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
            {
                VertexShaderBytecode = vertex,
                PixelShaderBytecode = pixel,
                ColorTargetFormats = [RHIFormat.R16G16B16A16_Float],
                DepthMode = RHIDepthMode.Disabled,
                SampleCount = 4
            });
            multisampled = device.CreateTexture(new RHITextureDesc(
                16, 16, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.RenderTarget | RHITextureUsage.CopySrc,
                DebugName: "VulkanMsaaSource",
                SampleCount: 4));
            resolved = device.CreateTexture(new RHITextureDesc(
                16, 16, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.RenderTarget | RHITextureUsage.CopyDst,
                DebugName: "VulkanMsaaResolved"));

            device.BeginFrame();
            using (var commands = (VulkanCommandList)device.AcquireCommandList())
            {
                RHITextureHandle[] targets = [multisampled];
                commands.SetRenderTargets(targets);
                commands.SetPipeline(pipeline);
                commands.ClearRenderTarget(multisampled, Color4.Black);
                RHIResourceBarrier[] barriers =
                [
                    RHIResourceBarrier.Transition(multisampled, RHIResourceState.RenderTarget, RHIResourceState.ResolveSource),
                    RHIResourceBarrier.Transition(resolved, RHIResourceState.Undefined, RHIResourceState.ResolveDest)
                ];
                commands.ResourceBarrier(barriers);
                commands.ResolveTexture(resolved, multisampled);
                device.Submit(commands);
            }
            device.EndFrame();
        }
        finally
        {
            if (multisampled.IsValid)
            {
                device.DestroyTexture(multisampled);
            }
            if (resolved.IsValid)
            {
                device.DestroyTexture(resolved);
            }
            if (pipeline.IsValid)
            {
                device.DestroyPipeline(pipeline);
            }
            device.WaitIdle();
            Directory.Delete(cacheDirectory, recursive: true);
        }
    }

    private const string TriangleShader = """
        cbuffer DrawConstants : register(b0)
        {
            uint4 values[10];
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
            return asfloat(values[9]);
        }
        """;

    [Fact]
    public void DxcProducesValidVulkan13Spirv()
    {
        if (!VulkanTestEnvironment.HasSpirvDxc)
        {
            return;
        }
        SpirvDxcShaderCompiler compiler = new();
        ShaderCompileResult result = compiler.Compile(new ShaderCompileRequest(
            "Vulkan wave-one ABI",
            TriangleShader,
            "MainVS",
            ShaderStage.Vertex));

        Assert.True(result.Bytecode.Length >= sizeof(uint));
        Assert.Equal(0x07230203u, BitConverter.ToUInt32(result.Bytecode));

        string? spirvValidator = ResolveSpirvValidator();
        if (spirvValidator is null)
        {
            return;
        }

        string bytecodePath = Path.Combine(AppContext.BaseDirectory, "vulkan-wave1-validation.spv");
        try
        {
            File.WriteAllBytes(bytecodePath, result.Bytecode);
            ProcessStartInfo startInfo = new(spirvValidator)
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("--target-env");
            startInfo.ArgumentList.Add("vulkan1.3");
            startInfo.ArgumentList.Add(bytecodePath);
            using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start spirv-val.");
            string output = process.StandardOutput.ReadToEnd();
            string errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, $"{errors}{output}");
        }
        finally
        {
            File.Delete(bytecodePath);
        }
    }

    [Fact]
    public void DrawsTriangleWithFortyDwordRootConstantsAndNoValidationErrors()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }
        SpirvDxcShaderCompiler compiler = new();
        byte[] vertexShader = compiler.Compile(new ShaderCompileRequest(
            "Vulkan triangle",
            TriangleShader,
            "MainVS",
            ShaderStage.Vertex)).Bytecode;
        byte[] pixelShader = compiler.Compile(new ShaderCompileRequest(
            "Vulkan triangle",
            TriangleShader,
            "MainPS",
            ShaderStage.Pixel)).Bytecode;

        VulkanRHIDevice device = new(new VulkanRHIOptions
        {
            EnableValidation = true,
            RequireValidation = false,
            InitialWidth = 64,
            InitialHeight = 64
        });
        RHIPipelineHandle pipeline = default;
        RHIBufferHandle vertexBuffer = default;
        try
        {
            Assert.True(device.Capabilities.BindlessTier >= 1);
            Assert.True(device.Capabilities.SupportsIndirectDraw);
            pipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
            {
                VertexShaderBytecode = vertexShader,
                PixelShaderBytecode = pixelShader,
                VertexLayout = [new RHIVertexElement("POSITION", 0, RHIVertexFormat.Float2, 0, 0)],
                VertexStrideBytes = 2 * sizeof(float),
                ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm],
                CullMode = RHICullMode.None,
                DepthMode = RHIDepthMode.Disabled
            });

            float[] vertices =
            [
                -0.8f, -0.8f,
                 0.8f, -0.8f,
                 0.0f,  0.8f
            ];
            vertexBuffer = device.CreateBuffer(new RHIBufferDesc(
                (ulong)(vertices.Length * sizeof(float)),
                RHIBufferUsage.Vertex,
                RHIHeapType.Upload));
            device.UploadBufferData(vertexBuffer, vertices);

            RHITextureHandle target = device.GetBackBufferTexture();
            uint[] rootConstants = new uint[40];
            rootConstants[36] = BitConverter.SingleToUInt32Bits(0.25f);
            rootConstants[37] = BitConverter.SingleToUInt32Bits(0.5f);
            rootConstants[38] = BitConverter.SingleToUInt32Bits(0.75f);
            rootConstants[39] = BitConverter.SingleToUInt32Bits(1.0f);

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList();
            commands.SetRenderTargets([target]);
            commands.ClearRenderTarget(target, Color4.Black);
            commands.SetViewport(new RHIViewport(0, 0, 64, 64));
            commands.SetScissor(new RHIScissorRect(0, 0, 64, 64));
            commands.SetPipeline(pipeline);
            commands.SetVertexBuffer(0, vertexBuffer, 2 * sizeof(float));
            commands.DrawInstanced(3);
            commands.SetRootConstants(0, rootConstants);
            commands.SetRootConstants(0, [0x12345678]);
            commands.DrawInstanced(3);
            device.Submit(commands);
            device.EndFrame();

            byte[] pixels = new byte[64 * 64 * 4];
            Assert.True(device.TryReadbackTexture2D(target, pixels, out uint width, out uint height));
            Assert.Equal(64u, width);
            Assert.Equal(64u, height);
            int centerPixel = ((32 * 64) + 32) * 4;
            Assert.InRange(pixels[centerPixel], (byte)63, (byte)65);
            Assert.InRange(pixels[centerPixel + 1], (byte)127, (byte)129);
            Assert.InRange(pixels[centerPixel + 2], (byte)190, (byte)192);
            Assert.Equal((byte)255, pixels[centerPixel + 3]);
            device.WaitIdle();
            Assert.True(
                device.ValidationErrorCount == 0,
                $"Validation errors: {string.Join(Environment.NewLine, device.ValidationMessages)}");
        }
        finally
        {
            if (vertexBuffer.IsValid)
            {
                device.DestroyBuffer(vertexBuffer);
            }

            if (pipeline.IsValid)
            {
                device.DestroyPipeline(pipeline);
            }

            device.Dispose();
        }

        Assert.Equal(0, device.ValidationErrorCount);
    }

    [Fact]
    public void BackFaceCullingPreservesCounterClockwiseWindingAndYOrientation()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }
        SpirvDxcShaderCompiler compiler = new();
        byte[] vertexShader = compiler.Compile(new ShaderCompileRequest(
            "Vulkan orientation",
            TriangleShader,
            "MainVS",
            ShaderStage.Vertex)).Bytecode;
        byte[] pixelShader = compiler.Compile(new ShaderCompileRequest(
            "Vulkan orientation",
            TriangleShader,
            "MainPS",
            ShaderStage.Pixel)).Bytecode;

        VulkanRHIDevice device = new(new VulkanRHIOptions
        {
            EnableValidation = true,
            RequireValidation = false,
            InitialWidth = 64,
            InitialHeight = 64
        });
        RHIPipelineHandle pipeline = default;
        RHIBufferHandle vertexBuffer = default;
        try
        {
            pipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
            {
                VertexShaderBytecode = vertexShader,
                PixelShaderBytecode = pixelShader,
                VertexLayout = [new RHIVertexElement("POSITION", 0, RHIVertexFormat.Float2, 0, 0)],
                VertexStrideBytes = 2 * sizeof(float),
                ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm],
                CullMode = RHICullMode.Back,
                DepthMode = RHIDepthMode.Disabled
            });

            float[] vertices =
            [
                -0.75f, -0.65f,
                 0.62f, -0.45f,
                -0.15f,  0.75f
            ];
            vertexBuffer = device.CreateBuffer(new RHIBufferDesc(
                (ulong)(vertices.Length * sizeof(float)),
                RHIBufferUsage.Vertex,
                RHIHeapType.Upload));
            device.UploadBufferData(vertexBuffer, vertices);

            uint[] rootConstants = new uint[40];
            rootConstants[36] = BitConverter.SingleToUInt32Bits(0.25f);
            rootConstants[37] = BitConverter.SingleToUInt32Bits(0.5f);
            rootConstants[38] = BitConverter.SingleToUInt32Bits(0.75f);
            rootConstants[39] = BitConverter.SingleToUInt32Bits(1.0f);

            device.BeginFrame();
            using VulkanCommandList commands = (VulkanCommandList)device.AcquireCommandList();
            RHITextureHandle target = device.GetBackBufferTexture();
            commands.SetRenderTargets([target]);
            commands.ClearRenderTarget(target, Color4.Black);
            commands.SetViewport(new RHIViewport(0, 0, 64, 64));
            commands.SetScissor(new RHIScissorRect(0, 0, 64, 64));
            commands.SetPipeline(pipeline);
            commands.SetVertexBuffer(0, vertexBuffer, 2 * sizeof(float));
            commands.SetRootConstants(0, rootConstants);
            commands.DrawInstanced(3);
            device.Submit(commands);
            device.EndFrame();

            byte[] pixels = new byte[64 * 64 * 4];
            Assert.True(device.TryReadbackTexture2D(target, pixels, out _, out _));
            int topPixel = ((14 * 64) + 28) * 4;
            int bottomPixel = ((58 * 64) + 32) * 4;
            Assert.InRange(pixels[topPixel], (byte)63, (byte)65);
            Assert.InRange(pixels[topPixel + 1], (byte)127, (byte)129);
            Assert.InRange(pixels[topPixel + 2], (byte)190, (byte)192);
            Assert.Equal((byte)255, pixels[topPixel + 3]);
            Assert.Equal((byte)0, pixels[bottomPixel]);
            Assert.Equal((byte)0, pixels[bottomPixel + 1]);
            Assert.Equal((byte)0, pixels[bottomPixel + 2]);
            Assert.Equal((byte)255, pixels[bottomPixel + 3]);
            device.WaitIdle();
            Assert.True(
                device.ValidationErrorCount == 0,
                $"Validation errors: {string.Join(Environment.NewLine, device.ValidationMessages)}");
        }
        finally
        {
            if (vertexBuffer.IsValid)
            {
                device.DestroyBuffer(vertexBuffer);
            }

            if (pipeline.IsValid)
            {
                device.DestroyPipeline(pipeline);
            }

            device.Dispose();
        }

        Assert.Equal(0, device.ValidationErrorCount);
    }

    private static string? ResolveSpirvValidator()
    {
        string? sdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
        if (!string.IsNullOrWhiteSpace(sdk))
        {
            string validator = Path.Combine(sdk, "Bin", OperatingSystem.IsWindows() ? "spirv-val.exe" : "spirv-val");
            if (File.Exists(validator))
            {
                return validator;
            }
        }

        return OperatingSystem.IsWindows() ? FindOnPath("spirv-val.exe") : FindOnPath("spirv-val");
    }

    private static string? FindOnPath(string executable)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory, executable);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
