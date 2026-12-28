using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Rendering.Sprites;

internal readonly record struct QuadVertex(Vector2 Position, Vector2 TexCoord, Color4 Color);
