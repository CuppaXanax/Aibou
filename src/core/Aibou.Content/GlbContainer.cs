using System.Text;

namespace Aibou.Content;

internal static class GlbContainer
{
    internal static void Write(Stream destination, ReadOnlySpan<byte> json, ReadOnlySpan<byte> data)
    {
        int jsonPadding = -json.Length & 3;
        int dataPadding = -data.Length & 3;
        using var writer = new BinaryWriter(destination, Encoding.UTF8, leaveOpen: true);
        writer.Write(0x46546C67u);
        writer.Write(2u);
        writer.Write(checked(28u + (uint)json.Length + (uint)jsonPadding + (uint)data.Length + (uint)dataPadding));
        writer.Write((uint)json.Length + (uint)jsonPadding);
        writer.Write(0x4E4F534Au);
        writer.Write(json);
        for (int i = 0; i < jsonPadding; ++i)
        {
            writer.Write((byte)' ');
        }

        writer.Write((uint)data.Length + (uint)dataPadding);
        writer.Write(0x004E4942u);
        writer.Write(data);
        for (int i = 0; i < dataPadding; ++i)
        {
            writer.Write((byte)0);
        }
    }
}
