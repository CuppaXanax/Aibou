using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering;

internal struct GpuMeshRecord
{
    public RhiBufferHandle VertexBuffer;
    public RhiBufferHandle IndexBuffer;
    public RhiBufferHandle MorphDeltaBuffer;
    public RhiBufferHandle SmoothedNormalBuffer;
    public RhiBufferHandle SkinInfluenceBuffer;
    public uint MorphTargetCount;
    public uint MorphVertexCount;
    public uint VertexCount;
    public uint IndexCount;
    public uint Version;
    public bool Uploaded;
    public long ResidentBytes;
    public long VertexBytes;
    public long IndexBytes;
    public long MorphDeltaBytes;
    public long SmoothedNormalBytes;
    public long SkinInfluenceBytes;
}
