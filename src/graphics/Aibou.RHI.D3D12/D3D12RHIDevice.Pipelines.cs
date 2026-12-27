using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Memory;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.D3D_FEATURE_LEVEL;
using static TerraFX.Interop.DirectX.D3D_PRIMITIVE_TOPOLOGY;
using static TerraFX.Interop.DirectX.D3D_ROOT_SIGNATURE_VERSION;
using static TerraFX.Interop.DirectX.D3D12_COMMAND_LIST_TYPE;
using static TerraFX.Interop.DirectX.D3D12_COMPARISON_FUNC;
using static TerraFX.Interop.DirectX.D3D12_CPU_PAGE_PROPERTY;
using static TerraFX.Interop.DirectX.D3D12_CULL_MODE;
using static TerraFX.Interop.DirectX.D3D12_DEPTH_WRITE_MASK;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_DESCRIPTOR_RANGE_TYPE;
using static TerraFX.Interop.DirectX.D3D12_FEATURE;
using static TerraFX.Interop.DirectX.D3D12_FENCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_FILL_MODE;
using static TerraFX.Interop.DirectX.D3D12_FILTER;
using static TerraFX.Interop.DirectX.D3D12_HEAP_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INDIRECT_ARGUMENT_TYPE;
using static TerraFX.Interop.DirectX.D3D12_INPUT_CLASSIFICATION;
using static TerraFX.Interop.DirectX.D3D12_MEMORY_POOL;
using static TerraFX.Interop.DirectX.D3D12_PRIMITIVE_TOPOLOGY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_QUERY_HEAP_TYPE;
using static TerraFX.Interop.DirectX.D3D12_QUERY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_RESOURCE_STATES;
using static TerraFX.Interop.DirectX.D3D12_ROOT_PARAMETER_TYPE;
using static TerraFX.Interop.DirectX.D3D12_ROOT_SIGNATURE_FLAGS;
using static TerraFX.Interop.DirectX.D3D12_SHADER_VISIBILITY;
using static TerraFX.Interop.DirectX.D3D12_SRV_DIMENSION;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_ADDRESS_MODE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_COPY_TYPE;
using static TerraFX.Interop.DirectX.D3D12_TEXTURE_LAYOUT;
using static TerraFX.Interop.DirectX.DXGI_ADAPTER_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;
using static TerraFX.Interop.DirectX.DXGI_SWAP_EFFECT;

namespace Aibou.RHI.D3D12;

public sealed unsafe partial class D3D12RHIDevice
{
    /// <summary>Creates a graphics pipeline.</summary>
    public RHIPipelineHandle CreateGraphicsPipeline(RHIGraphicsPipelineDesc desc)
    {
        ArgumentNullException.ThrowIfNull(desc);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(desc.ColorTargetFormats.Length, ColorAttachmentLimit, nameof(desc));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(desc.TargetBlends?.Length ?? 0, ColorAttachmentLimit, nameof(desc));
        ValidatePipelineSampleCount(desc.SampleCount, desc.ColorTargetFormats, desc.DepthTargetFormat,
            desc.DepthMode != RHIDepthMode.Disabled || desc.Stencil.Enabled);
        ShaderBindingEntry[]? shaderBindings = null;
        ID3D12RootSignature* pipelineRootSignature = RootSignature;
        if (desc.ShaderLayout is { } shaderLayout)
        {
            pipelineRootSignature = CreateShaderLayoutRootSignature(shaderLayout, graphics: true, out shaderBindings);
        }

        int elemCount = desc.VertexLayout.Length;
        D3D12_INPUT_ELEMENT_DESC* inputElems = stackalloc D3D12_INPUT_ELEMENT_DESC[System.Math.Max(1, elemCount)];
        nint* semanticPtrs = stackalloc nint[System.Math.Max(1, elemCount)];
        uint id = 0;
        try
        {
            for (int i = 0; i < elemCount; i++)
            {
                semanticPtrs[i] = Marshal.StringToHGlobalAnsi(desc.VertexLayout[i].SemanticName);
                inputElems[i] = new D3D12_INPUT_ELEMENT_DESC
                {
                    SemanticName = (sbyte*)semanticPtrs[i],
                    SemanticIndex = desc.VertexLayout[i].SemanticIndex,
                    Format = desc.VertexLayout[i].Format switch
                    {
                        RHIVertexFormat.Float2 => DXGI_FORMAT_R32G32_FLOAT,
                        RHIVertexFormat.Float3 => DXGI_FORMAT_R32G32B32_FLOAT,
                        RHIVertexFormat.Float4 => DXGI_FORMAT_R32G32B32A32_FLOAT,
                        RHIVertexFormat.UInt4 => DXGI_FORMAT_R32G32B32A32_UINT,
                        RHIVertexFormat.UNorm8x4 => DXGI_FORMAT_R8G8B8A8_UNORM,
                        RHIVertexFormat.UNorm16x2 => DXGI_FORMAT_R16G16_UNORM,
                        _ => DXGI_FORMAT_R32G32B32_FLOAT
                    },
                    InputSlot = 0,
                    AlignedByteOffset = desc.VertexLayout[i].OffsetBytes,
                    InputSlotClass = D3D12_INPUT_CLASSIFICATION_PER_VERTEX_DATA
                };
            }

            fixed (byte* vsPtr = desc.VertexShaderBytecode.Span)
            fixed (byte* psPtr = desc.PixelShaderBytecode.Span)
            {
                var psoDesc = new D3D12_GRAPHICS_PIPELINE_STATE_DESC
                {
                    pRootSignature = pipelineRootSignature,
                    VS = new D3D12_SHADER_BYTECODE { pShaderBytecode = vsPtr, BytecodeLength = (nuint)desc.VertexShaderBytecode.Length },
                    PS = new D3D12_SHADER_BYTECODE { pShaderBytecode = psPtr, BytecodeLength = (nuint)desc.PixelShaderBytecode.Length },
                    InputLayout = new D3D12_INPUT_LAYOUT_DESC
                    {
                        pInputElementDescs = elemCount > 0 ? inputElems : null,
                        NumElements = (uint)elemCount
                    },
                    RasterizerState = new D3D12_RASTERIZER_DESC
                    {
                        FillMode = D3D12_FILL_MODE_SOLID,
                        CullMode = desc.CullMode switch
                        {
                            RHICullMode.None => D3D12_CULL_MODE_NONE,
                            RHICullMode.Front => D3D12_CULL_MODE_FRONT,
                            _ => D3D12_CULL_MODE_BACK
                        },
                        FrontCounterClockwise = BOOL.TRUE,
                        DepthClipEnable = BOOL.TRUE,
                        MultisampleEnable = desc.SampleCount > 1 ? BOOL.TRUE : BOOL.FALSE
                    },
                    BlendState = CreateBlendDesc(desc.TargetBlends, desc.BlendState, desc.BlendMode, desc.ColorWriteEnabled, desc.ColorTargetFormats.Length),
                    DepthStencilState = CreateDepthStencilDesc(desc.DepthMode, desc.Stencil),
                    SampleMask = uint.MaxValue,
                    PrimitiveTopologyType = desc.Topology == RHIPrimitiveTopology.LineList
                        ? D3D12_PRIMITIVE_TOPOLOGY_TYPE_LINE
                        : D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE,
                    NumRenderTargets = (uint)desc.ColorTargetFormats.Length,
                    DSVFormat = (desc.DepthMode != RHIDepthMode.Disabled || desc.Stencil.Enabled)
                        ? ToDxgiFormat(desc.DepthTargetFormat)
                        : DXGI_FORMAT_UNKNOWN,
                    SampleDesc = new DXGI_SAMPLE_DESC { Count = desc.SampleCount, Quality = 0 }
                };

                for (int i = 0; i < desc.ColorTargetFormats.Length; i++)
                {
                    psoDesc.RTVFormats[i] = ToDxgiFormat(desc.ColorTargetFormats[i]);
                }

                Guid psoGuid = typeof(ID3D12PipelineState).GUID;
                ID3D12PipelineState* pso = null;
                Marshal.ThrowExceptionForHR(_device->CreateGraphicsPipelineState(&psoDesc, &psoGuid, (void**)&pso));

                id = AllocatePipelineSlot();
                _pipelines[id] = new PipelineEntry
                {
                    Pso = pso,
                    RootSignature = pipelineRootSignature,
                    ShaderLayout = desc.ShaderLayout,
                    ShaderBindings = shaderBindings,
                    Kind = RHIPipelineKind.Graphics,
                    Topology = desc.Topology == RHIPrimitiveTopology.LineList
                        ? D3D_PRIMITIVE_TOPOLOGY_LINELIST
                        : D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST,
                    SampleCount = desc.SampleCount,
                    Active = true
                };
            }
        }
        catch
        {
            if (pipelineRootSignature != RootSignature)
            {
                pipelineRootSignature->Release();
            }
            throw;
        }
        finally
        {
            for (int i = 0; i < elemCount; i++)
            {
                if (semanticPtrs[i] != nint.Zero)
                {
                    Marshal.FreeHGlobal(semanticPtrs[i]);
                }
            }
        }

        return new RHIPipelineHandle(id);
    }
    /// <summary>Creates a compute pipeline.</summary>
    public RHIPipelineHandle CreateComputePipeline(RHIComputePipelineDesc desc)
    {
        ShaderBindingEntry[]? shaderBindings = null;
        ID3D12RootSignature* pipelineRootSignature = RootSignature;
        if (desc.ShaderLayout is { } shaderLayout)
        {
            pipelineRootSignature = CreateShaderLayoutRootSignature(shaderLayout, graphics: false, out shaderBindings);
        }
        try
        {
            fixed (byte* csPtr = desc.ComputeShaderBytecode.Span)
            {
                var psoDesc = new D3D12_COMPUTE_PIPELINE_STATE_DESC
                {
                    pRootSignature = pipelineRootSignature,
                    CS = new D3D12_SHADER_BYTECODE { pShaderBytecode = csPtr, BytecodeLength = (nuint)desc.ComputeShaderBytecode.Length }
                };
                Guid psoGuid = typeof(ID3D12PipelineState).GUID;
                ID3D12PipelineState* pso = null;
                Marshal.ThrowExceptionForHR(_device->CreateComputePipelineState(&psoDesc, &psoGuid, (void**)&pso));
                uint id = AllocatePipelineSlot();
                _pipelines[id] = new PipelineEntry
                {
                    Pso = pso,
                    RootSignature = pipelineRootSignature,
                    ShaderLayout = desc.ShaderLayout,
                    ShaderBindings = shaderBindings,
                    Kind = RHIPipelineKind.Compute,
                    SampleCount = 1,
                    Active = true
                };
                return new RHIPipelineHandle(id);
            }
        }
        catch
        {
            if (pipelineRootSignature != RootSignature)
            {
                pipelineRootSignature->Release();
            }
            throw;
        }
    }
    /// <summary>Creates a mesh-shader pipeline.</summary>
    public RHIPipelineHandle CreateMeshPipeline(RHIMeshPipelineDesc desc)
    {
        ArgumentNullException.ThrowIfNull(desc);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(desc.ColorTargetFormats.Length, ColorAttachmentLimit, nameof(desc));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(desc.TargetBlends?.Length ?? 0, ColorAttachmentLimit, nameof(desc));
        if (_device2 == null || Capabilities.MeshShaderTier < 1)
        {
            throw new NotSupportedException("D3D12 adapter does not support mesh shader pipelines (MeshShaderTier < 1).");
        }

        ShaderBindingEntry[]? shaderBindings = null;
        ID3D12RootSignature* pipelineRootSignature = RootSignature;
        if (desc.ShaderLayout is { } shaderLayout)
        {
            pipelineRootSignature = CreateShaderLayoutRootSignature(shaderLayout, graphics: true, out shaderBindings);
        }
        byte* streamBuf = stackalloc byte[1024];
        new Span<byte>(streamBuf, 1024).Clear();

        try
        {
        fixed (byte* asPtr = desc.AmplificationShaderBytecode.Span)
        fixed (byte* msPtr = desc.MeshShaderBytecode.Span)
        fixed (byte* psPtr = desc.PixelShaderBytecode.Span)
        {
            var writer = new MeshPsoStreamWriter(streamBuf, 1024);
            nint rootSigPtr = (nint)pipelineRootSignature;
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_ROOT_SIGNATURE, in rootSigPtr, sizeof(nint));

            if (!desc.AmplificationShaderBytecode.IsEmpty)
            {
                var asCode = new D3D12_SHADER_BYTECODE { pShaderBytecode = asPtr, BytecodeLength = (nuint)desc.AmplificationShaderBytecode.Length };
                writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_AS, in asCode, sizeof(nint));
            }

            var msCode = new D3D12_SHADER_BYTECODE { pShaderBytecode = msPtr, BytecodeLength = (nuint)desc.MeshShaderBytecode.Length };
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_MS, in msCode, sizeof(nint));

            if (!desc.PixelShaderBytecode.IsEmpty)
            {
                var psCode = new D3D12_SHADER_BYTECODE { pShaderBytecode = psPtr, BytecodeLength = (nuint)desc.PixelShaderBytecode.Length };
                writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_PS, in psCode, sizeof(nint));
            }

            var blend = CreateBlendDesc(desc.TargetBlends, desc.BlendState, desc.BlendMode, desc.ColorWriteEnabled, desc.ColorTargetFormats.Length);
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_BLEND, in blend, 4);

            uint sampleMask = uint.MaxValue;
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_SAMPLE_MASK, in sampleMask, 4);

            var raster = new D3D12_RASTERIZER_DESC
            {
                FillMode = D3D12_FILL_MODE_SOLID,
                CullMode = desc.CullMode switch
                {
                    RHICullMode.None => D3D12_CULL_MODE_NONE,
                    RHICullMode.Front => D3D12_CULL_MODE_FRONT,
                    _ => D3D12_CULL_MODE_BACK
                },
                FrontCounterClockwise = BOOL.TRUE,
                DepthClipEnable = BOOL.TRUE
            };
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_RASTERIZER, in raster, 4);

            var depthStencil = CreateDepthStencilDesc(desc.DepthMode, desc.Stencil);
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_DEPTH_STENCIL, in depthStencil, 4);

            var rtvFormats = new D3D12_RT_FORMAT_ARRAY { NumRenderTargets = (uint)desc.ColorTargetFormats.Length };
            for (int i = 0; i < desc.ColorTargetFormats.Length; i++)
            {
                rtvFormats.RTFormats[i] = ToDxgiFormat(desc.ColorTargetFormats[i]);
            }
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_RENDER_TARGET_FORMATS, in rtvFormats, 4);

            DXGI_FORMAT dsvFormat = (desc.DepthMode != RHIDepthMode.Disabled || desc.Stencil.Enabled)
                ? ToDxgiFormat(desc.DepthTargetFormat)
                : DXGI_FORMAT_UNKNOWN;
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_DEPTH_STENCIL_FORMAT, in dsvFormat, 4);

            var sampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 };
            writer.Write(D3D12_PIPELINE_STATE_SUBOBJECT_TYPE.D3D12_PIPELINE_STATE_SUBOBJECT_TYPE_SAMPLE_DESC, in sampleDesc, 4);

            var streamDesc = new D3D12_PIPELINE_STATE_STREAM_DESC
            {
                SizeInBytes = writer.SizeInBytes,
                pPipelineStateSubobjectStream = streamBuf
            };

            Guid psoGuid = typeof(ID3D12PipelineState).GUID;
            ID3D12PipelineState* pso = null;
            Marshal.ThrowExceptionForHR(_device2->CreatePipelineState(&streamDesc, &psoGuid, (void**)&pso));

            uint id = AllocatePipelineSlot();
            _pipelines[id] = new PipelineEntry
            {
                Pso = pso,
                RootSignature = pipelineRootSignature,
                ShaderLayout = desc.ShaderLayout,
                ShaderBindings = shaderBindings,
                Kind = RHIPipelineKind.Mesh,
                Topology = D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST,
                SampleCount = 1,
                Active = true
            };
            return new RHIPipelineHandle(id);
        }
        }
        catch
        {
            if (pipelineRootSignature != RootSignature)
            {
                pipelineRootSignature->Release();
            }
            throw;
        }
    }
    /// <summary>Destroys a pipeline after GPU use retires.</summary>
    public void DestroyPipeline(RHIPipelineHandle handle)
    {
        if (!handle.IsValid || handle.Value >= MaxPipelines)
        {
            return;
        }

        ref var entry = ref _pipelines[handle.Value];
        if (!entry.Active)
        {
            return;
        }

        bool pipelineSlotDeferred = entry.Pso != null;
        if (entry.Pso != null)
        {
            EnqueueDeferredRelease((IUnknown*)entry.Pso, pipelineSlotToFree: handle.Value);
            entry.Pso = null;
        }
        if (entry.RootSignature != null && entry.RootSignature != RootSignature)
        {
            EnqueueDeferredRelease((IUnknown*)entry.RootSignature);
            entry.RootSignature = null;
        }
        if (!pipelineSlotDeferred && _freePipelineSlotCount < MaxPipelines)
        {
            _freePipelineSlots[_freePipelineSlotCount++] = handle.Value;
        }
        entry.Active = false;
    }
}
