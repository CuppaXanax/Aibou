using System.Numerics;
using System.Text;
using System.Text.Json;
using Aibou.Content.Assets;

namespace Aibou.Content.Serialization;

/// <summary>
/// AOT-safe JSON and versioned binary serialization for authored <see cref="AibouGroom"/> assets.
/// </summary>
public static class GroomCodec
{
    private const uint BinaryMagic = 0x4D524741; // "AGRM"
    private const ushort BinaryVersion = 1;

    /// <summary>Writes a versioned binary groom asset to <paramref name="stream"/>.</summary>
    public static void WriteBinary(Stream stream, AibouGroom groom)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(groom);
        groom.Validate();

        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(BinaryMagic);
        writer.Write(BinaryVersion);
        writer.Write(groom.Name ?? string.Empty);
        writer.Write((byte)groom.Representation);
        writer.Write(groom.HeadBoneIndex);
        writer.Write(groom.SelfShadowDensity);

        writer.Write(groom.Strands.Length);
        foreach (GroomStrand s in groom.Strands)
        {
            writer.Write(s.RootWidth);
            writer.Write(s.TipWidth);
            writer.Write(s.BoneIndex);
            writer.Write(s.ClumpId);
            writer.Write(s.SelfShadowOpacity);
            writer.Write(s.ControlPoints.Length);
            foreach (Vector3 p in s.ControlPoints)
            {
                WriteVector3(writer, p);
            }
        }

        writer.Write(groom.Cards.Length);
        foreach (GroomCard c in groom.Cards)
        {
            writer.Write(c.HalfWidth);
            writer.Write(c.BoneIndex);
            writer.Write(c.ClumpId);
            writer.Write(c.SelfShadowOpacity);
            writer.Write(c.CenterLine.Length);
            foreach (Vector3 p in c.CenterLine)
            {
                WriteVector3(writer, p);
            }
            writer.Write(c.Normals.Length);
            foreach (Vector3 n in c.Normals)
            {
                WriteVector3(writer, n);
            }
        }

        writer.Write(groom.Lods.Length);
        foreach (GroomLodLevel lod in groom.Lods)
        {
            writer.Write(lod.LodIndex);
            writer.Write(lod.MaxScreenSpaceError);
            writer.Write(lod.StrandKeepRatio);
            writer.Write(lod.WidthScale);
            writer.Write(lod.MaxSegmentsPerStrand);
            writer.Write(lod.UseCards);
        }
    }

    /// <summary>Reads and validates a versioned binary groom asset from <paramref name="stream"/>.</summary>
    public static AibouGroom ReadBinary(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != BinaryMagic)
        {
            throw new InvalidDataException("Invalid groom binary magic header.");
        }
        ushort version = reader.ReadUInt16();
        if (version != BinaryVersion)
        {
            throw new InvalidDataException($"Unsupported groom binary schema version {version}.");
        }

        string name = reader.ReadString();
        byte repByte = reader.ReadByte();
        if (repByte > (byte)GroomRepresentation.Hybrid)
        {
            throw new InvalidDataException($"Invalid groom representation {repByte}.");
        }
        var representation = (GroomRepresentation)repByte;
        int headBone = reader.ReadInt32();
        float density = reader.ReadSingle();

        int strandCount = reader.ReadInt32();
        if (strandCount < 0)
        {
            throw new InvalidDataException("Negative groom strand count.");
        }
        var strands = new GroomStrand[strandCount];
        for (int i = 0; i < strandCount; i++)
        {
            float rootWidth = reader.ReadSingle();
            float tipWidth = reader.ReadSingle();
            uint boneIndex = reader.ReadUInt32();
            int clumpId = reader.ReadInt32();
            float opacity = reader.ReadSingle();
            int ptCount = reader.ReadInt32();
            if (ptCount < 2)
            {
                throw new InvalidDataException($"Groom strand {i} has fewer than 2 points.");
            }
            var pts = new Vector3[ptCount];
            for (int p = 0; p < ptCount; p++)
            {
                pts[p] = ReadVector3(reader);
            }
            strands[i] = new GroomStrand
            {
                ControlPoints = pts,
                RootWidth = rootWidth,
                TipWidth = tipWidth,
                BoneIndex = boneIndex,
                ClumpId = clumpId,
                SelfShadowOpacity = opacity
            };
        }

        int cardCount = reader.ReadInt32();
        if (cardCount < 0)
        {
            throw new InvalidDataException("Negative groom card count.");
        }
        var cards = new GroomCard[cardCount];
        for (int i = 0; i < cardCount; i++)
        {
            float halfWidth = reader.ReadSingle();
            uint boneIndex = reader.ReadUInt32();
            int clumpId = reader.ReadInt32();
            float opacity = reader.ReadSingle();
            int ptCount = reader.ReadInt32();
            if (ptCount < 2)
            {
                throw new InvalidDataException($"Groom card {i} has fewer than 2 center-line points.");
            }
            var pts = new Vector3[ptCount];
            for (int p = 0; p < ptCount; p++)
            {
                pts[p] = ReadVector3(reader);
            }
            int normCount = reader.ReadInt32();
            if (normCount < 0)
            {
                throw new InvalidDataException($"Groom card {i} has negative normal count.");
            }
            var norms = new Vector3[normCount];
            for (int n = 0; n < normCount; n++)
            {
                norms[n] = ReadVector3(reader);
            }
            cards[i] = new GroomCard
            {
                CenterLine = pts,
                Normals = norms,
                HalfWidth = halfWidth,
                BoneIndex = boneIndex,
                ClumpId = clumpId,
                SelfShadowOpacity = opacity
            };
        }

        int lodCount = reader.ReadInt32();
        if (lodCount < 0)
        {
            throw new InvalidDataException("Negative groom LOD count.");
        }
        var lods = new GroomLodLevel[lodCount];
        for (int i = 0; i < lodCount; i++)
        {
            lods[i] = new GroomLodLevel(
                reader.ReadInt32(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadSingle(),
                reader.ReadInt32(),
                reader.ReadBoolean());
        }

        var groom = new AibouGroom
        {
            Name = name,
            Representation = representation,
            HeadBoneIndex = headBone,
            SelfShadowDensity = density,
            Strands = strands,
            Cards = cards,
            Lods = lods
        };
        groom.Validate();
        return groom;
    }

    /// <summary>Serializes an authored groom asset to UTF-8 JSON (<c>.aibougroom.json</c>).</summary>
    public static string ToJson(AibouGroom groom)
    {
        ArgumentNullException.ThrowIfNull(groom);
        groom.Validate();

        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("name", groom.Name ?? string.Empty);
            writer.WriteString("representation", groom.Representation.ToString());
            writer.WriteNumber("headBoneIndex", groom.HeadBoneIndex);
            writer.WriteNumber("selfShadowDensity", groom.SelfShadowDensity);

            writer.WriteStartArray("strands");
            foreach (GroomStrand s in groom.Strands)
            {
                writer.WriteStartObject();
                writer.WriteNumber("rootWidth", s.RootWidth);
                writer.WriteNumber("tipWidth", s.TipWidth);
                writer.WriteNumber("boneIndex", s.BoneIndex);
                writer.WriteNumber("clumpId", s.ClumpId);
                writer.WriteNumber("selfShadowOpacity", s.SelfShadowOpacity);
                writer.WriteStartArray("controlPoints");
                foreach (Vector3 p in s.ControlPoints)
                {
                    WriteJsonVector3(writer, p);
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteStartArray("cards");
            foreach (GroomCard c in groom.Cards)
            {
                writer.WriteStartObject();
                writer.WriteNumber("halfWidth", c.HalfWidth);
                writer.WriteNumber("boneIndex", c.BoneIndex);
                writer.WriteNumber("clumpId", c.ClumpId);
                writer.WriteNumber("selfShadowOpacity", c.SelfShadowOpacity);
                writer.WriteStartArray("centerLine");
                foreach (Vector3 p in c.CenterLine)
                {
                    WriteJsonVector3(writer, p);
                }
                writer.WriteEndArray();
                writer.WriteStartArray("normals");
                foreach (Vector3 n in c.Normals)
                {
                    WriteJsonVector3(writer, n);
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteStartArray("lods");
            foreach (GroomLodLevel lod in groom.Lods)
            {
                writer.WriteStartObject();
                writer.WriteNumber("lodIndex", lod.LodIndex);
                writer.WriteNumber("maxScreenSpaceError", lod.MaxScreenSpaceError);
                writer.WriteNumber("strandKeepRatio", lod.StrandKeepRatio);
                writer.WriteNumber("widthScale", lod.WidthScale);
                writer.WriteNumber("maxSegmentsPerStrand", lod.MaxSegmentsPerStrand);
                writer.WriteBoolean("useCards", lod.UseCards);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>Deserializes and validates an authored groom asset from JSON.</summary>
    public static AibouGroom FromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        string name = root.TryGetProperty("name", out JsonElement nameEl) ? nameEl.GetString() ?? string.Empty : string.Empty;
        GroomRepresentation rep = GroomRepresentation.Hybrid;
        if (root.TryGetProperty("representation", out JsonElement repEl) &&
            repEl.ValueKind == JsonValueKind.String &&
            Enum.TryParse(repEl.GetString(), ignoreCase: true, out GroomRepresentation parsedRep))
        {
            rep = parsedRep;
        }
        int headBone = root.TryGetProperty("headBoneIndex", out JsonElement hbEl) ? hbEl.GetInt32() : -1;
        float density = root.TryGetProperty("selfShadowDensity", out JsonElement sdEl) ? sdEl.GetSingle() : 0.85f;

        var strands = new List<GroomStrand>();
        if (root.TryGetProperty("strands", out JsonElement strandsEl) && strandsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement sEl in strandsEl.EnumerateArray())
            {
                strands.Add(new GroomStrand
                {
                    RootWidth = sEl.TryGetProperty("rootWidth", out JsonElement rw) ? rw.GetSingle() : 0.004f,
                    TipWidth = sEl.TryGetProperty("tipWidth", out JsonElement tw) ? tw.GetSingle() : 0.0012f,
                    BoneIndex = sEl.TryGetProperty("boneIndex", out JsonElement bi) ? bi.GetUInt32() : 0u,
                    ClumpId = sEl.TryGetProperty("clumpId", out JsonElement ci) ? ci.GetInt32() : 0,
                    SelfShadowOpacity = sEl.TryGetProperty("selfShadowOpacity", out JsonElement so) ? so.GetSingle() : 0.7f,
                    ControlPoints = ReadJsonVector3Array(sEl, "controlPoints")
                });
            }
        }

        var cards = new List<GroomCard>();
        if (root.TryGetProperty("cards", out JsonElement cardsEl) && cardsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement cEl in cardsEl.EnumerateArray())
            {
                cards.Add(new GroomCard
                {
                    HalfWidth = cEl.TryGetProperty("halfWidth", out JsonElement hw) ? hw.GetSingle() : 0.018f,
                    BoneIndex = cEl.TryGetProperty("boneIndex", out JsonElement bi) ? bi.GetUInt32() : 0u,
                    ClumpId = cEl.TryGetProperty("clumpId", out JsonElement ci) ? ci.GetInt32() : 0,
                    SelfShadowOpacity = cEl.TryGetProperty("selfShadowOpacity", out JsonElement so) ? so.GetSingle() : 0.65f,
                    CenterLine = ReadJsonVector3Array(cEl, "centerLine"),
                    Normals = ReadJsonVector3Array(cEl, "normals")
                });
            }
        }

        var lods = new List<GroomLodLevel>();
        if (root.TryGetProperty("lods", out JsonElement lodsEl) && lodsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement lEl in lodsEl.EnumerateArray())
            {
                lods.Add(new GroomLodLevel(
                    lEl.GetProperty("lodIndex").GetInt32(),
                    lEl.GetProperty("maxScreenSpaceError").GetSingle(),
                    lEl.GetProperty("strandKeepRatio").GetSingle(),
                    lEl.GetProperty("widthScale").GetSingle(),
                    lEl.GetProperty("maxSegmentsPerStrand").GetInt32(),
                    lEl.GetProperty("useCards").GetBoolean()));
            }
        }

        var groom = new AibouGroom
        {
            Name = name,
            Representation = rep,
            HeadBoneIndex = headBone,
            SelfShadowDensity = density,
            Strands = strands.ToArray(),
            Cards = cards.ToArray(),
            Lods = lods.ToArray()
        };
        groom.Validate();
        return groom;
    }

    private static void WriteVector3(BinaryWriter writer, Vector3 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
    }

    private static Vector3 ReadVector3(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static void WriteJsonVector3(Utf8JsonWriter writer, Vector3 v)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(v.X);
        writer.WriteNumberValue(v.Y);
        writer.WriteNumberValue(v.Z);
        writer.WriteEndArray();
    }

    private static Vector3[] ReadJsonVector3Array(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        var result = new List<Vector3>();
        foreach (JsonElement item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != 3)
            {
                throw new InvalidDataException($"Property '{propertyName}' entries must be 3-element arrays.");
            }
            result.Add(new Vector3(item[0].GetSingle(), item[1].GetSingle(), item[2].GetSingle()));
        }
        return result.ToArray();
    }
}
