using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Animation.Spring;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Serialization;

namespace Aibou.Rendering.Anime;

/// <summary>Typed packed character reference. Uses the same URI with desktop and web providers.</summary>
public readonly record struct CharacterAsset(string Path)
{
    /// <summary>Loads a character without authoring code or a graphics device.</summary>
    public async Task<AnimeCharacter> LoadAsync(IContentProvider provider, CancellationToken cancellationToken = default)
    {
        using Stream stream = await provider.OpenReadAsync("pak://" + Path, cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        buffer.Position = 0;
        return Read(buffer);
    }

    /// <summary>Writes the raw RGBA face atlas and material rows, springs, rig and geometry.</summary>
    public static void Write(Stream stream, AnimeCharacter character)
    {
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write("AIBCHAR1"u8);
        writer.Write(MemoryMarshal.AsBytes<Vector4>([character.Landmarks]));
        writer.Write(MemoryMarshal.AsBytes<Vector3>([character.SkinShade, character.ClothShade]));
        writer.Write(character.Springs.Length);
        writer.Write(MemoryMarshal.AsBytes(character.Springs.AsSpan()));
        AibouTexture atlas = character.Atlas;
        if (atlas.MipLevels.Length != 0 || atlas.RgbaPixels.Length != checked((long)atlas.Width * atlas.Height * 4))
        {
            throw new InvalidDataException("Character atlas must contain raw RGBA8 pixels.");
        }

        writer.Write(atlas.Name);
        writer.Write(atlas.Width);
        writer.Write(atlas.Height);
        writer.Write((int)atlas.Format);
        writer.Write(atlas.IsSrgb);
        writer.Write(atlas.GenerateMips);
        writer.Write(atlas.AlphaCoverageCutoff);
        writer.Write(atlas.PreserveAlphaCoverage);
        writer.Write(atlas.RgbaPixels);
        AibouBinaryCodec.WriteSkeleton(stream, character.Skeleton);
        AibouBinaryCodec.WriteMesh(stream, character.Mesh);
    }

    /// <summary>Decodes a packed character record.</summary>
    public static AnimeCharacter Read(Stream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual("AIBCHAR1"u8))
        {
            throw new InvalidDataException("Unknown character format.");
        }

        Vector4 landmarks = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Vector3 skin = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        Vector3 cloth = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        int count = reader.ReadInt32();
        if ((uint)count > ushort.MaxValue)
        {
            throw new InvalidDataException("Invalid spring count.");
        }

        var springs = new SpringBoneJointConfig[count];
        stream.ReadExactly(MemoryMarshal.AsBytes(springs.AsSpan()));
        string name = reader.ReadString();
        uint width = reader.ReadUInt32(), height = reader.ReadUInt32();
        int length = checked((int)(width * height * 4));
        if (stream.CanSeek && stream.Length - stream.Position < length)
        {
            throw new EndOfStreamException();
        }

        var atlas = new AibouTexture
        {
            Name = name, Width = width, Height = height, Format = (AibouTextureFormat)reader.ReadInt32(),
            IsSrgb = reader.ReadBoolean(), GenerateMips = reader.ReadBoolean(),
            AlphaCoverageCutoff = reader.ReadSingle(), PreserveAlphaCoverage = reader.ReadBoolean(),
            RgbaPixels = new byte[length]
        };
        stream.ReadExactly(atlas.RgbaPixels);
        var skeleton = AibouBinaryCodec.ReadSkeleton(stream);
        return new(AibouBinaryCodec.ReadMesh(stream), skeleton, atlas, landmarks, skin, cloth) { Springs = springs };
    }
}
