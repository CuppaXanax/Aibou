using System.Buffers.Binary;
using Aibou.Core.Math;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Headless command-stream-decoding implementation of <see cref="IWebGpuNativeBridge"/> for cross-platform validation and automated testing without a browser DOM.
/// </summary>
public sealed class NullWebGpuBridge : IWebGpuNativeBridge
{
    public string AdapterName => "WebGPU Headless Null Bridge";
    public bool IsSoftwareAdapter => true;
    public RhiFormat PreferredCanvasFormat { get; set; } = RhiFormat.B8G8R8A8_UNorm;

    public int BuffersCreated { get; private set; }
    public int TexturesCreated { get; private set; }
    public int PipelinesCreated { get; private set; }
    public int SubmittedFrames { get; private set; }
    public int SubmittedCommandStreams { get; private set; }
    public int LastCommandStreamBytes { get; private set; }
    public int RecordedRenderPasses { get; private set; }
    public int RecordedColorClears { get; private set; }
    public int RecordedDepthStencilClears { get; private set; }
    public int RecordedDrawCalls { get; private set; }
    public int RecordedDispatches { get; private set; }
    public int RecordedStencilRefs { get; private set; }
    public uint LastStencilRef { get; private set; }
    public int RecordedBlendConstants { get; private set; }
    public Color4 LastBlendConstant { get; private set; }
    public int RecordedTextureBinds { get; private set; }
    public uint LastBoundTextureHandle { get; private set; }
    public int RecordedRootConstantCalls { get; private set; }
    public uint LastRootConstantRingOffset { get; private set; }
    public int RecordedCopies { get; private set; }
    public int BufferWrites { get; private set; }
    public RhiGraphicsPipelineDesc? LastGraphicsPipelineDesc { get; private set; }
    public RhiComputePipelineDesc? LastComputePipelineDesc { get; private set; }
    public uint SurfaceWidth { get; private set; }
    public uint SurfaceHeight { get; private set; }

    public void CreateBuffer(uint handle, in RhiBufferDesc desc) => BuffersCreated++;
    public void DestroyBuffer(uint handle) { }
    public void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes) => BufferWrites++;
    public void CreateTexture(uint handle, in RhiTextureDesc desc) => TexturesCreated++;
    public void DestroyTexture(uint handle) { }
    public void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
    public void WriteTextureMip(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) { }

    public void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc)
    {
        PipelinesCreated++;
        LastGraphicsPipelineDesc = desc;
    }

    public void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc)
    {
        PipelinesCreated++;
        LastComputePipelineDesc = desc;
    }
    public void DestroyPipeline(uint handle) { }

    public void ConfigureSurface(string canvasId, uint width, uint height)
    {
        SurfaceWidth = width;
        SurfaceHeight = height;
    }

    public void BeginFrame() { }

    public void SubmitCommandStream(ReadOnlySpan<byte> commandStream)
    {
        SubmittedCommandStreams++;
        LastCommandStreamBytes = commandStream.Length;

        int pos = 0;
        while (pos < commandStream.Length)
        {
            var op = (WebGpuCommandOpcode)commandStream[pos++];
            switch (op)
            {
                case WebGpuCommandOpcode.BeginRenderPass:
                {
                    RecordedRenderPasses++;
                    byte colorCount = commandStream[pos++];
                    for (int i = 0; i < colorCount; i++)
                    {
                        pos += 4; // texture handle
                        byte clearFlag = commandStream[pos++];
                        if (clearFlag != 0)
                        {
                            RecordedColorClears++;
                            pos += 16; // RGBA floats
                        }
                    }
                    uint depthHandle = BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos, 4));
                    pos += 4;
                    if (depthHandle != 0)
                    {
                        byte depthClear = commandStream[pos++];
                        if (depthClear != 0)
                        {
                            RecordedDepthStencilClears++;
                            pos += 5; // float depth + byte stencil
                        }
                    }
                    break;
                }
                case WebGpuCommandOpcode.EndRenderPass:
                    break;
                case WebGpuCommandOpcode.SetViewport:
                    pos += 24;
                    break;
                case WebGpuCommandOpcode.SetScissor:
                    pos += 16;
                    break;
                case WebGpuCommandOpcode.SetPipeline:
                    pos += 4;
                    break;
                case WebGpuCommandOpcode.SetStencilReference:
                    LastStencilRef = BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos, 4));
                    RecordedStencilRefs++;
                    pos += 4;
                    break;
                case WebGpuCommandOpcode.SetRootConstants:
                    pos += 4; // rootSlot
                    LastRootConstantRingOffset = BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos, 4));
                    pos += 4;
                    pos += 4; // byteLength
                    RecordedRootConstantCalls++;
                    break;
                case WebGpuCommandOpcode.SetConstantBuffer:
                case WebGpuCommandOpcode.SetShaderResourceBuffer:
                case WebGpuCommandOpcode.SetUnorderedAccessBuffer:
                    pos += 16; // slot(4) + handle(4) + offset(8)
                    break;
                case WebGpuCommandOpcode.SetTexture:
                    pos += 4; // slot
                    LastBoundTextureHandle = BinaryPrimitives.ReadUInt32LittleEndian(commandStream.Slice(pos, 4));
                    RecordedTextureBinds++;
                    pos += 4;
                    break;
                case WebGpuCommandOpcode.SetVertexBuffer:
                    pos += 16; // slot(4) + handle(4) + stride(4) + offset(4)
                    break;
                case WebGpuCommandOpcode.SetIndexBuffer:
                    pos += 9; // handle(4) + format(1) + offset(4)
                    break;
                case WebGpuCommandOpcode.DrawIndexedInstanced:
                    RecordedDrawCalls++;
                    pos += 20;
                    break;
                case WebGpuCommandOpcode.DrawInstanced:
                    RecordedDrawCalls++;
                    pos += 16;
                    break;
                case WebGpuCommandOpcode.DrawIndexedIndirect:
                case WebGpuCommandOpcode.DrawIndirect:
                    RecordedDrawCalls++;
                    pos += 12;
                    break;
                case WebGpuCommandOpcode.Dispatch:
                    RecordedDispatches++;
                    pos += 12;
                    break;
                case WebGpuCommandOpcode.DispatchIndirect:
                    RecordedDispatches++;
                    pos += 8;
                    break;
                case WebGpuCommandOpcode.CopyBuffer:
                    RecordedCopies++;
                    pos += 32;
                    break;
                case WebGpuCommandOpcode.CopyTexture:
                    RecordedCopies++;
                    pos += 8;
                    break;
                case WebGpuCommandOpcode.CopyTextureRegion:
                    RecordedCopies++;
                    pos += 32;
                    break;
                case WebGpuCommandOpcode.SetBlendConstant:
                {
                    float r = BinaryPrimitives.ReadSingleLittleEndian(commandStream.Slice(pos, 4));
                    float g = BinaryPrimitives.ReadSingleLittleEndian(commandStream.Slice(pos + 4, 4));
                    float b = BinaryPrimitives.ReadSingleLittleEndian(commandStream.Slice(pos + 8, 4));
                    float a = BinaryPrimitives.ReadSingleLittleEndian(commandStream.Slice(pos + 12, 4));
                    LastBlendConstant = new Color4(r, g, b, a);
                    RecordedBlendConstants++;
                    pos += 16;
                    break;
                }
                default:
                    throw new InvalidOperationException($"Unknown WebGPU command opcode: {(byte)op}");
            }
        }
    }

    public void SubmitAndPresent() => SubmittedFrames++;
    public void Dispose() { }
}
