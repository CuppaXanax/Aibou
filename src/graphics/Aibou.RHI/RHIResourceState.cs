using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Specifies RHI resource state values.</summary>
public enum RHIResourceState : uint
{
    /// <summary>The undefined option.</summary>
    Undefined = 0,
    /// <summary>The common option.</summary>
    Common = 1,
    /// <summary>The vertex and constant buffer option.</summary>
    VertexAndConstantBuffer = 2,
    /// <summary>The index buffer option.</summary>
    IndexBuffer = 3,
    /// <summary>The render target option.</summary>
    RenderTarget = 4,
    /// <summary>The unordered access option.</summary>
    UnorderedAccess = 5,
    /// <summary>The depth write option.</summary>
    DepthWrite = 6,
    /// <summary>The depth read option.</summary>
    DepthRead = 7,
    /// <summary>The shader resource option.</summary>
    ShaderResource = 8,
    /// <summary>The indirect argument option.</summary>
    IndirectArgument = 9,
    /// <summary>The copy dest option.</summary>
    CopyDest = 10,
    /// <summary>The copy source option.</summary>
    CopySource = 11,
    /// <summary>The present option.</summary>
    Present = 12,
    /// <summary>The multisampled resolve source option.</summary>
    ResolveSource = 13,
    /// <summary>The multisampled resolve destination option.</summary>
    ResolveDest = 14
}
