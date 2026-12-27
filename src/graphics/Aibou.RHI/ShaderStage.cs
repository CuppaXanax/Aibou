using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.RHI;

/// <summary>Specifies shader stage values.</summary>
public enum ShaderStage : byte
{
    /// <summary>The vertex option.</summary>
    Vertex = 0,
    /// <summary>The pixel option.</summary>
    Pixel = 1,
    /// <summary>The compute option.</summary>
    Compute = 2,
    /// <summary>The mesh option.</summary>
    Mesh = 3,
    /// <summary>The amplification option.</summary>
    Amplification = 4
}
