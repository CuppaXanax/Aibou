using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

public enum RenderStrategy : byte
{
    Forward = 0,
    Deferred = 1,
    Hybrid = 2
}
