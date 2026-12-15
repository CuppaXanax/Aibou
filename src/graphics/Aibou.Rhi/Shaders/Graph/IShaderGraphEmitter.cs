using System.Numerics;
using System.Text;
using Aibou.Rhi.Materials;

namespace Aibou.Rhi.Shaders.Graph;

/// <summary>
/// Emits a validated shader graph in one backend's shading language.
/// </summary>
public interface IShaderGraphEmitter
{
    /// <summary>Gets the target shading language.</summary>
    ShaderTargetLanguage Language { get; }
    /// <summary>Begins a surface function for the graph.</summary>
    void Begin(StringBuilder sb, ShaderGraph graph, bool retro);
    /// <summary>Ends the surface function.</summary>
    void EndSurface(StringBuilder sb);
    /// <summary>Ends a full-screen post-process graph.</summary>
    void EndPostProcess(StringBuilder sb) => sb.Append("}\n");
    /// <summary>Begins the optional custom lighting function.</summary>
    void BeginLighting(StringBuilder sb);
    /// <summary>Ends the custom lighting function.</summary>
    void EndLighting(StringBuilder sb);
    /// <summary>Formats a constant literal in the target language.</summary>
    string Literal(ShaderValueType type, Vector4 value);
    /// <summary>Emits an expression node.</summary>
    void Value(StringBuilder sb, ShaderGraph graph, in ShaderNode node, string name, string?[] names, bool lighting);
    /// <summary>Emits a texture sampling node.</summary>
    void Texture(StringBuilder sb, in ShaderNode node, MaterialTextureSlot slot, string name, string?[] names);
    /// <summary>Emits the surface output node.</summary>
    void Surface(StringBuilder sb, ShaderGraph graph, in ShaderNode node, string?[] names);
    /// <summary>Emits the post-process color output node.</summary>
    void OutputColor(StringBuilder sb, in ShaderNode node, string?[] names) =>
        throw new NotSupportedException("This emitter does not support PostProcess graphs.");
    /// <summary>Emits the custom lighting output node.</summary>
    void Lighting(StringBuilder sb, in ShaderNode node, string?[] names);
}
