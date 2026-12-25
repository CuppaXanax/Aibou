using System;

namespace Aibou.Shaders;

/// <summary>Marks a surface function that computes updated material coverage.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class CoverageEvaluatorAttribute : Attribute;
