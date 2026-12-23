using System.Buffers.Binary;
using Aibou.Core.Math;

namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Headless command-stream-decoding implementation of <see cref="IWebGpuNativeBridge"/> for cross-platform validation and automated testing without a browser DOM.
/// </summary>
public sealed class NullWebGpuBridge : IWebGpuNativeBridge
{
    /// <summary>Gets the adapter name.</summary>
    public string AdapterName => "WebGPU Headless Null Bridge";
    /// <summary>Gets the is software adapter.</summary>
    public bool IsSoftwareAdapter => true;
    /// <summary>Gets or sets the simulated BC-compression capability.</summary>
    public bool SupportsTextureCompressionBc { get; set; }
    /// <summary>Gets or sets the preferred canvas format.</summary>
    public RhiFormat PreferredCanvasFormat { get; set; } = RhiFormat.B8G8R8A8_UNorm;

    /// <summary>Gets or sets the buffers created.</summary>
    public int BuffersCreated { get; private set; }
    /// <summary>Gets or sets the textures created.</summary>
    public int TexturesCreated { get; private set; }
    /// <summary>Gets the texture destroy requests recorded by this headless bridge.</summary>
    public int TexturesDestroyed { get; private set; }
    /// <summary>Gets or sets the pipelines created.</summary>
    public int PipelinesCreated { get; private set; }
    /// <summary>Gets the number of headless frame-finalization calls recorded; no frame is displayed.</summary>
    public int SubmittedFrames { get; private set; }
    /// <summary>Gets the number of command streams decoded by this headless bridge.</summary>
    public int SubmittedCommandStreams { get; private set; }
    /// <summary>Gets or sets the last command stream bytes.</summary>
    public int LastCommandStreamBytes { get; private set; }
    /// <summary>Gets or sets the recorded render passes.</summary>
    public int RecordedRenderPasses { get; private set; }
    /// <summary>Gets or sets the recorded color clears.</summary>
    public int RecordedColorClears { get; private set; }
    /// <summary>Gets or sets the recorded depth stencil clears.</summary>
    public int RecordedDepthStencilClears { get; private set; }
    /// <summary>Gets or sets the recorded draw calls.</summary>
    public int RecordedDrawCalls { get; private set; }
    /// <summary>Gets or sets the recorded dispatches.</summary>
    public int RecordedDispatches { get; private set; }
    /// <summary>Gets or sets the recorded stencil refs.</summary>
    public int RecordedStencilRefs { get; private set; }
    /// <summary>Gets or sets the last stencil ref.</summary>
    public uint LastStencilRef { get; private set; }
    /// <summary>Gets or sets the recorded blend constants.</summary>
    public int RecordedBlendConstants { get; private set; }
    /// <summary>Gets or sets the last blend constant.</summary>
    public Color4 LastBlendConstant { get; private set; }
    /// <summary>Gets or sets the recorded texture binds.</summary>
    public int RecordedTextureBinds { get; private set; }
    /// <summary>Gets or sets the last bound texture handle.</summary>
    public uint LastBoundTextureHandle { get; private set; }
    /// <summary>Gets or sets the recorded root constant calls.</summary>
    public int RecordedRootConstantCalls { get; private set; }
    /// <summary>Gets or sets the last root constant ring offset.</summary>
    public uint LastRootConstantRingOffset { get; private set; }
    /// <summary>Gets or sets the recorded copies.</summary>
    public int RecordedCopies { get; private set; }
    /// <summary>Gets or sets the buffer writes.</summary>
    public int BufferWrites { get; private set; }
    /// <summary>Gets or sets the last graphics pipeline desc.</summary>
    public RhiGraphicsPipelineDesc? LastGraphicsPipelineDesc { get; private set; }
    /// <summary>Gets or sets the last compute pipeline desc.</summary>
    public RhiComputePipelineDesc? LastComputePipelineDesc { get; private set; }
    /// <summary>Gets or sets the surface width.</summary>
    public uint SurfaceWidth { get; private set; }
    /// <summary>Gets or sets the surface height.</summary>
    public uint SurfaceHeight { get; private set; }

    /// <summary>Creates buffer.</summary>
    public void CreateBuffer(uint handle, in RhiBufferDesc desc) => BuffersCreated++;
    /// <summary>Destroys buffer.</summary>
    public void DestroyBuffer(uint handle) { }
    /// <summary>Counts the buffer-write request without storing the supplied bytes.</summary>
    public void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes) => BufferWrites++;
    /// <summary>Creates texture.</summary>
    public void CreateTexture(uint handle, in RhiTextureDesc desc) => TexturesCreated++;
    /// <summary>Destroys texture.</summary>
    public void DestroyTexture(uint handle) => TexturesDestroyed++;
    /// <summary>No-op: the headless bridge does not store texture pixel data.</summary>
    public void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
    /// <summary>No-op: the headless bridge does not store texture pixel data.</summary>
    public void WriteTextureRegion2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0) { }
    /// <summary>No-op: the headless bridge does not store texture pixel data.</summary>
    public void WriteTextureMip(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) { }

    /// <summary>Creates graphics pipeline.</summary>
    public void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc)
    {
        PipelinesCreated++;
        LastGraphicsPipelineDesc = desc;
    }

    /// <summary>Creates compute pipeline.</summary>
    public void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc)
    {
        PipelinesCreated++;
        LastComputePipelineDesc = desc;
    }
    /// <summary>Destroys pipeline.</summary>
    public void DestroyPipeline(uint handle) { }

    /// <summary>Configures the rendering surface for the requested window and dimensions.</summary>
    public void ConfigureSurface(string canvasId, uint width, uint height)
    {
        SurfaceWidth = width;
        SurfaceHeight = height;
    }

    /// <summary>No-op: the headless bridge has no frame resources or GPU work to synchronize.</summary>
    public void BeginFrame() { }

    /// <summary>Decodes the command stream and updates headless validation counters without submitting GPU work.</summary>
    /// <exception cref="InvalidOperationException">The stream contains an unknown command opcode.</exception>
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
                case WebGpuCommandOpcode.SetShaderBuffer:
                    pos += 21;
                    break;
                case WebGpuCommandOpcode.SetShaderTexture:
                    pos += 13;
                    break;
                case WebGpuCommandOpcode.SetShaderSampler:
                    pos += 9;
                    break;
                default:
                    throw new InvalidOperationException($"Unknown WebGPU command opcode: {(byte)op}");
            }
        }
    }

    /// <summary>Records a simulated frame-finalization call; this bridge does not execute GPU work or display a frame.</summary>
    public void SubmitAndPresent() => SubmittedFrames++;
    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose() { }
}
