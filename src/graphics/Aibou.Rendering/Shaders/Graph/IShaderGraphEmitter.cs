using System.Numerics;
using System.Text;
using Aibou.Rendering.Materials;

namespace Aibou.Rendering.Shaders.Graph;

internal interface IShaderGraphEmitter
{
    void Begin(StringBuilder sb, ShaderGraph graph, bool retro);
    void EndSurface(StringBuilder sb);
    void BeginLighting(StringBuilder sb);
    void EndLighting(StringBuilder sb);
    string Literal(ShaderValueType type, Vector4 value);
    void Value(StringBuilder sb, ShaderGraph graph, in ShaderNode node, string name, string?[] names, bool lighting);
    void Texture(StringBuilder sb, in ShaderNode node, MaterialTextureSlot slot, string name, string?[] names);
    void Surface(StringBuilder sb, ShaderGraph graph, in ShaderNode node, string?[] names);
    void Lighting(StringBuilder sb, in ShaderNode node, string?[] names);
}
