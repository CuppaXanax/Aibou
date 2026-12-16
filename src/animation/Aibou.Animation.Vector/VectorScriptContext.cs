using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;


/// <summary>Context passed to authored C# frame scripts.</summary>
public readonly record struct VectorScriptContext(VectorSymbol Symbol, int Frame, float TimeSeconds, object? UserState);

