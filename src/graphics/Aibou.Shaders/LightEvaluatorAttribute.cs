namespace Aibou.Shaders;

/// <summary>Marks the single static direct-light evaluator on an entry-free shader.</summary>
/// <remarks>
/// The method returns a unit-radiance response including the surface cosine. Light color, attenuation, and shadowing remain
/// renderer-owned and are applied by the renderer.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class LightEvaluatorAttribute : Attribute;
