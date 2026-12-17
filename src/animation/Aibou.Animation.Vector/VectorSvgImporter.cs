using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Imports the deliberately small, safe SVG path subset used by portable vector assets.</summary>
public static class VectorSvgImporter
{
    /// <summary>Imports root dimensions and filled path elements from an SVG string.</summary>
    /// <remarks>Only M/L/H/V/C/Q/Z path commands and hexadecimal or basic named fills are accepted.</remarks>
    public static VectorSymbol Import(string svg, string symbolName = "svg") => ImportCore(svg, symbolName, 0, 0);

    /// <summary>Fits an SVG to a centered, aspect-preserving cover in target pixels before flattening curves.
    /// Draw to a target of the requested size; camera offsets are in target pixels.</summary>
    public static VectorSymbol ImportCover(string svg, int width, int height, string symbolName = "svg")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        return ImportCore(svg, symbolName, width, height);
    }

    private static VectorSymbol ImportCore(string svg, string symbolName, int targetWidth, int targetHeight)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(svg);
        ArgumentException.ThrowIfNullOrWhiteSpace(symbolName);
        XmlReaderSettings settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
        using StringReader input = new(svg);
        using XmlReader reader = XmlReader.Create(input, settings);
        VectorSymbol? symbol = null;
        Matrix3x2 cover = Matrix3x2.Identity;
        int pathIndex = 0;
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.NamespaceURI.Length != 0 && reader.NamespaceURI != "http://www.w3.org/2000/svg")
            {
                throw new FormatException($"Unsupported SVG namespace '{reader.NamespaceURI}'.");
            }

            RejectUnsupportedStyling(reader);
            if (reader.LocalName == "svg")
            {
                if (symbol is not null || reader.Depth != 0)
                {
                    throw new FormatException("SVG documents must contain exactly one root <svg> element.");
                }

                float width = ReadDimension(reader.GetAttribute("width"), 100);
                float height = ReadDimension(reader.GetAttribute("height"), 100);
                if (targetWidth > 0)
                {
                    float scale = Math.Max(targetWidth / width, targetHeight / height);
                    cover = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(
                        (targetWidth - width * scale) / 2, (targetHeight - height * scale) / 2);
                    width = targetWidth;
                    height = targetHeight;
                }
                symbol = new VectorSymbol(symbolName, width, height);
            }
            else if (reader.LocalName == "path")
            {
                if (symbol is null)
                {
                    throw new FormatException("SVG path appears before the root <svg> element.");
                }

                string? data = reader.GetAttribute("d");
                if (string.IsNullOrWhiteSpace(data))
                {
                    throw new FormatException("SVG <path> elements must provide non-empty path data.");
                }

                string? fill = reader.GetAttribute("fill");
                if (fill == "none")
                {
                    continue;
                }

                DrawingPath path = ParsePath(data);
                if (!cover.IsIdentity)
                {
                    path = path.Transform(cover);
                }
                DrawingColor color = ParseColor(fill);
                float depth = ReadDimension(reader.GetAttribute("data-parallax"), 0);
                string generatedName = $"path{pathIndex++}";
                symbol.Add(new VectorPathElement(path, DrawingBrush.Solid(color), VectorTransform2D.Identity)
                {
                    Name = reader.GetAttribute("id") ?? generatedName,
                    ParallaxDepth = depth
                });
            }
            else
            {
                throw new FormatException($"Unsupported SVG element <{reader.LocalName}>; only root <svg> and filled <path> elements are supported.");
            }
        }

        return symbol ?? throw new FormatException("SVG document has no <svg> root.");
    }

    private static void RejectUnsupportedStyling(XmlReader reader)
    {
        if (reader.GetAttribute("transform") is not null)
        {
            throw new FormatException($"SVG transforms are unsupported on <{reader.LocalName}> elements.");
        }

        if (reader.GetAttribute("style") is not null)
        {
            throw new FormatException($"Inline SVG styles are unsupported on <{reader.LocalName}> elements.");
        }
    }

    /// <summary>Writes editable absolute path data for <see cref="VectorCel.Path"/> without flattening curves.</summary>
    /// <remarks>SVG path data encodes geometry only. Cels use nonzero winding; orient holes opposite their outer contour.</remarks>
    public static string FormatPath(DrawingPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Verbs.IsEmpty || path.Verbs.Span[0] != DrawingPathVerb.MoveTo)
        {
            throw new ArgumentException("A drawing must start with a move. Use a blank cel for empty geometry.", nameof(path));
        }

        var data = new StringBuilder();
        int index = 0;
        foreach (var verb in path.Verbs.Span)
        {
            var (command, count) = verb switch
            {
                DrawingPathVerb.MoveTo => ('M', 1),
                DrawingPathVerb.LineTo => ('L', 1),
                DrawingPathVerb.QuadTo => ('Q', 2),
                DrawingPathVerb.CubicTo => ('C', 3),
                DrawingPathVerb.Close => ('Z', 0),
                _ => throw new ArgumentException("Unsupported path command.", nameof(path))
            };
            data.Append(command);
            for (int i = 0; i < count; i++)
            {
                Vector2 point = path.Points.Span[index++];
                if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
                {
                    throw new ArgumentException("Path coordinates must be finite.", nameof(path));
                }
                if (i != 0)
                {
                    data.Append(' ');
                }
                data.Append(CultureInfo.InvariantCulture, $"{point.X:R} {point.Y:R}");
            }
        }
        return data.ToString();
    }

    /// <summary>Parses supported SVG path commands into an immutable drawing path.</summary>
    public static DrawingPath ParsePath(string data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(data);
        SvgScanner scanner = new(data);
        DrawingPathBuilder builder = new();
        Vector2 current = default, start = default;
        char command = '\0';
        while (true)
        {
            if (!scanner.TryReadCommandOrNumber(ref command))
            {
                break;
            }

            bool relative = char.IsLower(command);
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    {
                        Vector2 point = scanner.ReadPoint();
                        if (relative)
                        {
                            point += current;
                        }

                        builder.MoveTo(point);
                        current = start = point;
                        command = relative ? 'l' : 'L';
                        break;
                    }
                case 'L':
                    {
                        Vector2 point = scanner.ReadPoint();
                        if (relative)
                        {
                            point += current;
                        }

                        builder.LineTo(point);
                        current = point;
                        break;
                    }
                case 'H':
                    {
                        float x = scanner.ReadNumber() + (relative ? current.X : 0);
                        current = new Vector2(x, current.Y);
                        builder.LineTo(current);
                        break;
                    }
                case 'V':
                    {
                        float y = scanner.ReadNumber() + (relative ? current.Y : 0);
                        current = new Vector2(current.X, y);
                        builder.LineTo(current);
                        break;
                    }
                case 'C':
                    {
                        Vector2 c1 = scanner.ReadPoint(), c2 = scanner.ReadPoint(), end = scanner.ReadPoint();
                        if (relative)
                        {
                            c1 += current;
                            c2 += current;
                            end += current;
                        }
                        builder.CubicTo(c1, c2, end);
                        current = end;
                        break;
                    }
                case 'Q':
                    {
                        Vector2 control = scanner.ReadPoint(), end = scanner.ReadPoint();
                        if (relative)
                        {
                            control += current;
                            end += current;
                        }
                        builder.QuadTo(control, end);
                        current = end;
                        break;
                    }
                case 'Z':
                    builder.Close();
                    current = start;
                    command = '\0';
                    break;
                default:
                    throw new FormatException($"Unsupported SVG path command '{command}'.");
            }
        }

        return builder.Build();
    }

    private static float ReadDimension(string? value, float fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        string numeric = value.TrimEnd('p', 'x', ' ');
        if (float.TryParse(numeric, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) && float.IsFinite(parsed) && parsed > 0)
        {
            return parsed;
        }

        throw new FormatException($"Invalid SVG dimension '{value}'.");
    }

    private static DrawingColor ParseColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "black")
        {
            return DrawingColor.Black;
        }

        if (value == "white")
        {
            return DrawingColor.White;
        }

        if (value == "red")
        {
            return DrawingColor.Red;
        }

        if (value == "green")
        {
            return new DrawingColor(0, DrawingColor.SrgbToLinear(128 / 255f), 0);
        }

        if (value == "blue")
        {
            return DrawingColor.Blue;
        }

        if (value[0] != '#')
        {
            throw new FormatException($"Unsupported SVG fill '{value}'.");
        }

        string hex = value[1..];
        if (hex.Length == 3)
        {
            return new DrawingColor(Convert.ToInt32(new string(hex[0], 2), 16) / 255f,
                Convert.ToInt32(new string(hex[1], 2), 16) / 255f,
                Convert.ToInt32(new string(hex[2], 2), 16) / 255f).SrgbToLinear();
        }

        if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            return new DrawingColor(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f,
                (rgb & 255) / 255f).SrgbToLinear();
        }

        throw new FormatException($"Unsupported SVG fill '{value}'.");
    }

    private ref struct SvgScanner(string source)
    {
        private readonly ReadOnlySpan<char> _source = source.AsSpan();
        private int _position;

        public bool TryReadCommandOrNumber(ref char command)
        {
            SkipSeparators();
            if (_position >= _source.Length)
            {
                return false;
            }

            if (char.IsLetter(_source[_position]))
            {
                command = _source[_position++];
                return true;
            }
            if (command == '\0')
            {
                throw new FormatException("SVG path data must begin with a command.");
            }

            return true;
        }

        public float ReadNumber()
        {
            SkipSeparators();
            int start = _position;
            if (_position < _source.Length && (_source[_position] == '-' || _source[_position] == '+'))
            {
                _position++;
            }

            while (_position < _source.Length && char.IsDigit(_source[_position]))
            {
                _position++;
            }

            if (_position < _source.Length && _source[_position] == '.')
            {
                _position++;
                while (_position < _source.Length && char.IsDigit(_source[_position]))
                {
                    _position++;
                }
            }
            if (_position < _source.Length && (_source[_position] == 'e' || _source[_position] == 'E'))
            {
                _position++;
                if (_position < _source.Length && (_source[_position] == '-' || _source[_position] == '+'))
                {
                    _position++;
                }

                while (_position < _source.Length && char.IsDigit(_source[_position]))
                {
                    _position++;
                }
            }
            if (start == _position || !float.TryParse(_source[start.._position], NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value))
            {
                throw new FormatException("Invalid numeric value in SVG path data.");
            }

            return value;
        }

        public Vector2 ReadPoint() => new(ReadNumber(), ReadNumber());
        private void SkipSeparators()
        {
            while (_position < _source.Length && (char.IsWhiteSpace(_source[_position]) || _source[_position] == ','))
            {
                _position++;
            }
        }
    }
}
