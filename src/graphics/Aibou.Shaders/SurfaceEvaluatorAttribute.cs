namespace Aibou.Shaders;

/// <summary>Marks the single static Standard surface evaluator on an entry-free shader.</summary>
/// <remarks>The method receives and returns <see cref="SurfaceValues"/>. Copy the input to retain unmodified properties.</remarks>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class SurfaceEvaluatorAttribute : Attribute;
