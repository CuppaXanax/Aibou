namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Binary opcodes encoded by <see cref="WebGpuCommandList"/> into a single per-submission command byte stream.
/// </summary>
public enum WebGpuCommandOpcode : byte
{
    /// <summary>
    /// Reserved sentinel opcode indicating no command.
    /// </summary>
    None = 0,
    /// <summary>The begin render pass option.</summary>
    BeginRenderPass = 1,
    /// <summary>The end render pass option.</summary>
    EndRenderPass = 2,
    /// <summary>The set viewport option.</summary>
    SetViewport = 3,
    /// <summary>The set scissor option.</summary>
    SetScissor = 4,
    /// <summary>The set pipeline option.</summary>
    SetPipeline = 5,
    /// <summary>The set stencil reference option.</summary>
    SetStencilReference = 6,
    /// <summary>The set root constants option.</summary>
    SetRootConstants = 7,
    /// <summary>The set constant buffer option.</summary>
    SetConstantBuffer = 8,
    /// <summary>The set shader resource buffer option.</summary>
    SetShaderResourceBuffer = 9,
    /// <summary>The set unordered access buffer option.</summary>
    SetUnorderedAccessBuffer = 10,
    /// <summary>The set texture option.</summary>
    SetTexture = 11,
    /// <summary>The set vertex buffer option.</summary>
    SetVertexBuffer = 12,
    /// <summary>The set index buffer option.</summary>
    SetIndexBuffer = 13,
    /// <summary>The draw indexed instanced option.</summary>
    DrawIndexedInstanced = 14,
    /// <summary>The draw instanced option.</summary>
    DrawInstanced = 15,
    /// <summary>The draw indexed indirect option.</summary>
    DrawIndexedIndirect = 16,
    /// <summary>The draw indirect option.</summary>
    DrawIndirect = 17,
    /// <summary>The dispatch option.</summary>
    Dispatch = 18,
    /// <summary>The dispatch indirect option.</summary>
    DispatchIndirect = 19,
    /// <summary>The copy buffer option.</summary>
    CopyBuffer = 20,
    /// <summary>The copy texture option.</summary>
    CopyTexture = 21,
    /// <summary>The set blend constant option.</summary>
    SetBlendConstant = 22,
    /// <summary>The copy texture region option.</summary>
    CopyTextureRegion = 23,
    /// <summary>Binds a shader-contract buffer resource.</summary>
    SetShaderBuffer = 24,
    /// <summary>Binds a shader-contract texture resource.</summary>
    SetShaderTexture = 25,
    /// <summary>Binds a shader-contract sampler resource.</summary>
    SetShaderSampler = 26
}
