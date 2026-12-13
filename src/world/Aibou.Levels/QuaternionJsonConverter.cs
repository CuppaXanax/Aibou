using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aibou.Levels;

internal sealed class QuaternionJsonConverter : JsonConverter<Quaternion>
{
    public override Quaternion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException("Expected JSON array [x, y, z, w] for Quaternion.");
        }

        float x = ReadFloat(ref reader);
        float y = ReadFloat(ref reader);
        float z = ReadFloat(ref reader);
        float w = ReadFloat(ref reader);

        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
        {
            throw new JsonException("Expected end of JSON array for Quaternion.");
        }

        return new Quaternion(x, y, z, w);
    }

    public override void Write(Utf8JsonWriter writer, Quaternion value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteNumberValue(value.Z);
        writer.WriteNumberValue(value.W);
        writer.WriteEndArray();
    }

    private static float ReadFloat(ref Utf8JsonReader reader)
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.Number)
        {
            throw new JsonException("Expected numeric component in Quaternion JSON array.");
        }

        return reader.GetSingle();
    }
}
