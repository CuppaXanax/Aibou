using Aibou.Rhi;

namespace Aibou.Rendering.Shaders;

/// <summary>Describes one stage selected for a linked shader pass.</summary>
/// <param name="Stage">The selected shader stage.</param>
/// <param name="EntryPoint">The entry point selected for that stage.</param>
public readonly record struct ShaderStageRequest(ShaderStage Stage, string EntryPoint);
