namespace Aibou.Rendering.Sprites;

/// <summary>
/// Represents an integer pixel rectangle with an origin (<see cref="X"/>, <see cref="Y"/>) and dimensions (<see cref="Width"/>, <see cref="Height"/>).
/// </summary>
public readonly record struct IntRect(int X, int Y, int Width, int Height);
