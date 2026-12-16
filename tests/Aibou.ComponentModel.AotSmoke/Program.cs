using Aibou.ComponentModel;
using Aibou.ComponentModel.Generated;

namespace Aibou.ComponentModel.AotSmoke;

[Component(Name = "AotCodecProbe", Version = 1, GenerateCodec = true, GenerateEditorBindings = true)]
public struct AotCodecProbe
{
    public int Value;
    public string Label { get; set; }
}

public static class Program
{
    public static int Main()
    {
        if (!GeneratedComponentMetadataRegistry.TryGet<AotCodecProbe>(out var descriptor) ||
            descriptor?.Codec is not { } codec)
        {
            return 1;
        }

        AotCodecProbe value = descriptor.Factory();
        value.Value = 42;
        value.Label = "generated";
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            codec.Write(writer, in value);
        }

        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        AotCodecProbe decoded = codec.Read(reader);
        return decoded.Value == 42 && decoded.Label == "generated" ? 0 : 2;
    }
}
