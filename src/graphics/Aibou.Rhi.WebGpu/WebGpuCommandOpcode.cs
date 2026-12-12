namespace Aibou.Rhi.WebGpu;

/// <summary>
/// Binary opcodes encoded by <see cref="WebGpuCommandList"/> into a single per-submission command byte stream.
/// </summary>
public enum WebGpuCommandOpcode : byte
{
    BeginRenderPass = 1,
    EndRenderPass = 2,
    SetViewport = 3,
    SetScissor = 4,
    SetPipeline = 5,
    SetStencilReference = 6,
    SetRootConstants = 7,
    SetConstantBuffer = 8,
    SetShaderResourceBuffer = 9,
    SetUnorderedAccessBuffer = 10,
    SetTexture = 11,
    SetVertexBuffer = 12,
    SetIndexBuffer = 13,
    DrawIndexedInstanced = 14,
    DrawInstanced = 15,
    DrawIndexedIndirect = 16,
    DrawIndirect = 17,
    Dispatch = 18,
    DispatchIndirect = 19,
    CopyBuffer = 20,
    CopyTexture = 21,
    SetBlendConstant = 22,
    CopyTextureRegion = 23
}
