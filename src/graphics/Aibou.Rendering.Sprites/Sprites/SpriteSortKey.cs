namespace Aibou.Rendering.Sprites;

internal readonly struct SpriteSortKey
{
    public readonly int CommandIndex;
    public readonly uint TextureValue;
    public readonly float Depth;
    public readonly int Sequence;

    public SpriteSortKey(int commandIndex, uint textureValue, float depth, int sequence)
    {
        CommandIndex = commandIndex;
        TextureValue = textureValue;
        Depth = depth;
        Sequence = sequence;
    }
}
