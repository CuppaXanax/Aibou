using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

/// <summary>Specifies render strategy values.</summary>
public enum RenderStrategy : byte
{
    /// <summary>Forward lighting without screen-space reflections, ray-traced lighting or dynamic path transport.</summary>
    Forward = 0,
    /// <summary>Deferred opaque PBR sunlight with forward specialty materials and transparency. Requires seven single-sample HLSL render targets.</summary>
    Deferred = 1,
    /// <summary>Forward geometry with optional screen-space, ray-traced and dynamic lighting passes.</summary>
    Hybrid = 2
}
