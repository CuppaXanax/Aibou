using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>
/// Describes a compute pipeline state object to be created on an <see cref="IRhiDevice"/>.
/// </summary>
public sealed record RhiComputePipelineDesc
{
    /// <summary>Gets the linked resource contract, or null for a low-level pipeline.</summary>
    public RhiShaderLayout? ShaderLayout { get; init; }
    /// <summary>
    /// Gets the compiled compute shader bytecode or UTF-8 shader module payload.
    /// </summary>
    public required ReadOnlyMemory<byte> ComputeShaderBytecode { get; init; }

    /// <summary>
    /// Gets the compute shader entry point function name.
    /// </summary>
    public string EntryPoint { get; init; } = "CSMain";

    /// <summary>
    /// Gets the number of 32-bit root constants bound at slot 0.
    /// </summary>
    public uint RootConstant32BitCount { get; init; } = 32;

    /// <summary>
    /// Gets optional shader-derived explicit bind-group layout entries for backends with explicit pipeline layouts.
    /// </summary>
    public RhiBindGroupLayoutEntry[]? Bindings { get; init; }

    /// <summary>
    /// Gets an optional debug label for graphics diagnostics.
    /// </summary>
    public string? DebugName { get; init; }
}
