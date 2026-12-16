using System.Numerics;
using System.Text.Json;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Imports the small deterministic Lottie shape-layer subset documented for this package.</summary>
public static class VectorLottieImporter
{
    /// <summary>Imports static Bézier shape layers, solid fills, transforms, and animated layer positions.</summary>
    public static VectorSymbol Import(string json, string symbolName = "lottie")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(symbolName);
        using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
        JsonElement root = document.RootElement;
        int width = RequiredInt(root, "w"), height = RequiredInt(root, "h");
        int fps = RequiredInt(root, "fr");
        float inPoint = RequiredFloat(root, "ip"), outPoint = RequiredFloat(root, "op");
        if (width <= 0 || height <= 0 || fps <= 0 || outPoint <= inPoint)
        {
            throw new FormatException("Lottie width, height, frame rate, and frame range must be positive.");
        }

        int frameCount = checked((int)MathF.Ceiling(outPoint - inPoint));
        VectorSymbol symbol = new(symbolName, width, height, fps, Math.Max(1, frameCount));
        int layerOrdinal = 0;
        foreach (JsonElement layer in root.GetProperty("layers").EnumerateArray())
        {
            if (RequiredInt(layer, "ty") != 4)
            {
                throw new FormatException("Only Lottie shape layers (ty=4) are supported.");
            }

            string layerName = layer.TryGetProperty("nm", out JsonElement nameElement)
                ? nameElement.GetString() ?? $"layer{layerOrdinal}"
                : $"layer{layerOrdinal}";
            if (layer.TryGetProperty("ddd", out JsonElement threeDimensional) && threeDimensional.GetInt32() != 0)
            {
                throw new FormatException("Lottie 3D layers are not supported.");
            }

            JsonElement transform = layer.GetProperty("ks");
            JsonElement positionProperty = transform.GetProperty("p");
            Vector2 fallbackPosition = new(width * .5f, height * .5f);
            bool animatedPosition = IsAnimated(positionProperty);
            Vector2 position = animatedPosition
                ? Vector2.Zero
                : ReadPropertyVector(positionProperty, fallbackPosition);
            if (transform.TryGetProperty("a", out JsonElement anchorProperty) &&
                ReadPropertyVector(anchorProperty, Vector2.Zero) != Vector2.Zero)
            {
                throw new FormatException("Non-zero Lottie anchor points are outside the supported subset.");
            }

            Vector2 scale = ReadPropertyVector(transform.GetProperty("s"), new Vector2(100));
            scale /= 100;
            float rotationDegrees = transform.TryGetProperty("r", out JsonElement rotationProperty)
                ? ReadScalar(rotationProperty, 0)
                : transform.TryGetProperty("rz", out JsonElement rotationZProperty)
                    ? ReadScalar(rotationZProperty, 0)
                    : 0;
            float rotation = rotationDegrees * (MathF.PI / 180);
            if ((transform.TryGetProperty("sk", out JsonElement skewProperty) && ReadScalar(skewProperty, 0) != 0) ||
                (transform.TryGetProperty("sa", out JsonElement skewAxisProperty) && ReadScalar(skewAxisProperty, 0) != 0))
            {
                throw new FormatException("Lottie transform skew is outside the supported subset.");
            }

            float opacity = Math.Clamp(ReadScalar(transform.GetProperty("o"), 100) / 100, 0, 1);
            VectorTransform2D localTransform = new(position, rotation, scale, opacity);

            JsonElement shapes = layer.GetProperty("shapes");
            JsonElement pathShape = default, fillShape = default;
            foreach (JsonElement shape in shapes.EnumerateArray())
            {
                string kind = RequiredString(shape, "ty");
                if (kind == "sh")
                {
                    if (pathShape.ValueKind != JsonValueKind.Undefined)
                    {
                        throw new FormatException($"Lottie layer '{layerName}' has multiple paths; use one path per layer.");
                    }

                    pathShape = shape;
                }
                else if (kind == "fl")
                {
                    fillShape = shape;
                }
                else
                {
                    throw new FormatException($"Lottie shape type '{kind}' is outside the supported subset.");
                }
            }

            if (pathShape.ValueKind == JsonValueKind.Undefined || fillShape.ValueKind == JsonValueKind.Undefined)
            {
                throw new FormatException($"Lottie layer '{layerName}' must contain one path and one solid fill.");
            }

            DrawingPath path = ReadPath(pathShape.GetProperty("ks"));
            DrawingColor color = ReadColor(fillShape.GetProperty("c"));
            float fillOpacity = Math.Clamp(ReadScalar(fillShape.GetProperty("o"), 100) / 100, 0, 1);
            string targetName = $"{layerName}.path";
            symbol.Add(new VectorPathElement(path, DrawingBrush.Solid(color, fillOpacity), localTransform) { Name = targetName });

            if (animatedPosition && TryReadPositionKeys(positionProperty, inPoint, fps, rotation, scale, opacity,
                    out VectorTransformKeyframe[]? keys))
            {
                symbol.Animate(new VectorTransformTrack(targetName, keys));
            }

            layerOrdinal++;
        }

        return symbol;
    }

    private static DrawingPath ReadPath(JsonElement shapeProperty)
    {
        if (IsAnimated(shapeProperty))
        {
            throw new FormatException("Animated Lottie path keyframes are not supported; use static shape geometry.");
        }

        JsonElement property = shapeProperty.GetProperty("k");
        if (property.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("Animated Lottie path keyframes are not supported; use static shape geometry.");
        }

        Vector2[] vertices = ReadVectors(property.GetProperty("v"));
        Vector2[] incoming = ReadVectors(property.GetProperty("i"));
        Vector2[] outgoing = ReadVectors(property.GetProperty("o"));
        bool closed = property.TryGetProperty("c", out JsonElement closedElement) && closedElement.GetBoolean();
        if (vertices.Length == 0 || incoming.Length != vertices.Length || outgoing.Length != vertices.Length)
        {
            throw new FormatException("Lottie path vertices and tangent arrays must have matching non-zero lengths.");
        }

        DrawingPathBuilder builder = new();
        builder.MoveTo(vertices[0]);
        int segmentCount = closed ? vertices.Length : vertices.Length - 1;
        for (int i = 0; i < segmentCount; i++)
        {
            int next = (i + 1) % vertices.Length;
            Vector2 control1 = vertices[i] + outgoing[i];
            Vector2 control2 = vertices[next] + incoming[next];
            builder.CubicTo(control1, control2, vertices[next]);
        }

        if (closed)
        {
            builder.Close();
        }

        return builder.Build();
    }

    private static bool TryReadPositionKeys(JsonElement property, float inPoint, int fps, float rotation, Vector2 scale,
        float opacity, out VectorTransformKeyframe[]? result)
    {
        result = null;
        if (!property.TryGetProperty("a", out JsonElement animated) || animated.GetInt32() == 0)
        {
            return false;
        }

        JsonElement keyframes = property.GetProperty("k");
        if (keyframes.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        List<VectorTransformKeyframe> keys = [];
        foreach (JsonElement key in keyframes.EnumerateArray())
        {
            float time = Math.Max(0, (RequiredFloat(key, "t") - inPoint) / fps);
            Vector2 value = ReadVector(key.GetProperty("s"), Vector2.Zero);
            if (keys.Count > 0 && time <= keys[^1].Time)
            {
                continue;
            }

            keys.Add(new VectorTransformKeyframe(time,
                new VectorTransform2D(value, rotation, scale, opacity)));
        }

        if (keys.Count == 0)
        {
            return false;
        }

        result = keys.ToArray();
        return true;
    }

    private static DrawingColor ReadColor(JsonElement fillProperty)
    {
        JsonElement values = fillProperty.GetProperty("k");
        if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() < 3)
        {
            throw new FormatException("Lottie solid fill color must contain RGB[A] values.");
        }

        return new DrawingColor(ReadNumber(values[0]), ReadNumber(values[1]), ReadNumber(values[2]),
            values.GetArrayLength() > 3 ? ReadNumber(values[3]) : 1);
    }

    private static Vector2 ReadPropertyVector(JsonElement property, Vector2 fallback)
    {
        if (property.TryGetProperty("a", out JsonElement animated) && animated.GetInt32() != 0)
        {
            throw new FormatException("Only position may be keyframed in this Lottie subset.");
        }

        return ReadVector(property.GetProperty("k"), fallback);
    }

    private static bool IsAnimated(JsonElement property) =>
        property.TryGetProperty("a", out JsonElement animated) && animated.GetInt32() != 0;

    private static Vector2 ReadVector(JsonElement value, Vector2 fallback)
    {
        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0)
        {
            if (value[0].ValueKind == JsonValueKind.Array)
            {
                value = value[0];
            }

            if (value.GetArrayLength() >= 2)
            {
                return new Vector2(ReadNumber(value[0]), ReadNumber(value[1]));
            }
        }

        return fallback;
    }

    private static Vector2[] ReadVectors(JsonElement value)
    {
        Vector2[] result = new Vector2[value.GetArrayLength()];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = ReadVector(value[i], Vector2.Zero);
        }

        return result;
    }

    private static float ReadScalar(JsonElement property, float fallback)
    {
        if (property.TryGetProperty("a", out JsonElement animated) && animated.GetInt32() != 0)
        {
            throw new FormatException("Only position may be keyframed in this Lottie subset.");
        }

        JsonElement value = property.GetProperty("k");
        return value.ValueKind == JsonValueKind.Number ? ReadNumber(value) : fallback;
    }

    private static int RequiredInt(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.TryGetInt32(out int result)
            ? result
            : throw new FormatException($"Lottie property '{property}' must be an integer.");

    private static float RequiredFloat(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value)
            ? ReadNumber(value)
            : throw new FormatException($"Lottie property '{property}' is missing.");

    private static string RequiredString(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new FormatException($"Lottie property '{property}' must be a string.");

    private static float ReadNumber(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out float result) && float.IsFinite(result)
            ? result
            : throw new FormatException("Lottie numeric value must be finite.");
}
