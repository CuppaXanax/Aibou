using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

/// <summary>Specifies render strategy values.</summary>
public enum RenderStrategy : byte
{
    /// <summary>The forward option.</summary>
    Forward = 0,
    /// <summary>The deferred option.</summary>
    Deferred = 1,
    /// <summary>The hybrid option.</summary>
    Hybrid = 2
}
