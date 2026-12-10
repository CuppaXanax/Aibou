using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

public sealed class RendererOptions
{
    public RenderStrategy Strategy { get; set; } = RenderStrategy.Hybrid;
    public uint Width { get; set; } = 1280;
    public uint Height { get; set; } = 720;
    public uint ShadowMapSize { get; set; } = 1024;
    public bool EnableTemporalJitter { get; set; } = true;
    public bool UseDefault3DPasses { get; set; } = true;
    public int MaxDrawsPerFrame { get; set; } = 4096;
    public int MaxSceneInstances { get; set; } = 8192;
}
