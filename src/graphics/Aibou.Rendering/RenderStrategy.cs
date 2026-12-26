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
    /// <summary>Requests deferred lighting. Currently falls back to Hybrid, reported by the quality selection.</summary>
    Deferred = 1,
    /// <summary>Forward geometry with optional screen-space, ray-traced and dynamic lighting passes.</summary>
    Hybrid = 2
}
