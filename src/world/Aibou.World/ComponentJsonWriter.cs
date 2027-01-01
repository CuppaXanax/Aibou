using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Aibou.World;

/// <summary>Writes unmanaged component values as JSON for diagnostics, by reading their fields.</summary>
internal static class ComponentJsonWriter
{
    /// <summary>Writes <paramref name="value"/>. A known <paramref name="size"/> distinguishes an empty tag from a type whose fields were trimmed.</summary>
    public static void Write(Utf8JsonWriter writer, object? value, int size = 0)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case bool boolean:
                writer.WriteBooleanValue(boolean);
                break;
            case float number:
                WriteFloat(writer, number);
                break;
            case double number when double.IsFinite(number):
                writer.WriteNumberValue(number);
                break;
            case byte or sbyte or short or ushort or int or uint or long:
                writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                break;
            case ulong number:
                writer.WriteNumberValue(number);
                break;
            case EntityId id:
                writer.WriteNumberValue(id.RawValue);
                break;
            case Vector2 vector:
                WriteArray(writer, vector.X, vector.Y);
                break;
            case Vector3 vector:
                WriteArray(writer, vector.X, vector.Y, vector.Z);
                break;
            case Vector4 vector:
                WriteArray(writer, vector.X, vector.Y, vector.Z, vector.W);
                break;
            case Quaternion rotation:
                WriteArray(writer, rotation.X, rotation.Y, rotation.Z, rotation.W);
                break;
            case Pointer:
                writer.WriteStringValue("(pointer)");
                break;
            default:
                WriteOther(writer, value, size);
                break;
        }
    }

    private static void WriteOther(Utf8JsonWriter writer, object value, int size)
    {
        Type type = value.GetType();
        bool isSystemValue = type.Namespace is { } name
            && (name == "System" || name.StartsWith("System.", StringComparison.Ordinal))
            && value is not ITuple;
        if (type.IsEnum || isSystemValue)
        {
            writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));
            return;
        }
        if (type.IsDefined(typeof(InlineArrayAttribute), inherit: false) || type.IsDefined(typeof(UnsafeValueTypeAttribute), inherit: false))
        {
            writer.WriteStringValue("(inline buffer, not shown)");
            return;
        }

        FieldInfo[] fields = GetFields(type);
        if (fields.Length == 0 && size > 1)
        {
            writer.WriteStringValue("(field information was trimmed from this build)");
            return;
        }

        writer.WriteStartObject();
        foreach (FieldInfo field in fields)
        {
            writer.WritePropertyName(DisplayName(field.Name));
            Write(writer, field.GetValue(value));
        }
        writer.WriteEndObject();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Diagnostics only. Fields a trimmed build removed are reported as trimmed.")]
    private static FieldInfo[] GetFields(Type type) =>
        type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    // The compiler stores property X in a field named <X>k__BackingField.
    private static string DisplayName(string field) =>
        field is ['<', ..] && field.IndexOf('>', StringComparison.Ordinal) is > 1 and var end ? field[1..end] : field;

    private static void WriteArray(Utf8JsonWriter writer, params ReadOnlySpan<float> values)
    {
        writer.WriteStartArray();
        foreach (float value in values)
        {
            WriteFloat(writer, value);
        }
        writer.WriteEndArray();
    }

    // JSON has no NaN or infinity, and those are exactly the values someone inspecting a broken entity needs to see.
    private static void WriteFloat(Utf8JsonWriter writer, float value)
    {
        if (float.IsFinite(value))
        {
            writer.WriteNumberValue(value);
        }
        else
        {
            writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
        }
    }
}
