namespace Aibou.Rendering.Rays;

internal struct BvhNode
{
    public BvhBounds Bounds;
    public int Left;
    public int Right;
    public int FirstPrimitive;
    public int PrimitiveCount;

    public bool IsLeaf => PrimitiveCount > 0;
}
