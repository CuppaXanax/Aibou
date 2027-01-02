using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Mutable builder for immutable <see cref="DrawingPath"/> instances.</summary>
public sealed class DrawingPathBuilder
{
    private readonly List<DrawingPathVerb> _verbs = [];
    private readonly List<Vector2> _points = [];
    private Vector2 _current;
    private Vector2 _contourStart;
    private bool _hasCurrent;
    /// <summary>Gets or sets the fill rule used for built paths.</summary>
    public DrawingFillRule FillRule { get; set; }
    /// <summary>Appends all contours without flattening curves or changing the builder's fill rule.</summary>
    public DrawingPathBuilder AddPath(DrawingPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var points = path.PointSpan;
        int i = 0;
        foreach (var verb in path.VerbSpan)
        {
            switch (verb)
            {
                case DrawingPathVerb.MoveTo:
                    MoveTo(points[i++]);
                    break;
                case DrawingPathVerb.LineTo:
                    LineTo(points[i++]);
                    break;
                case DrawingPathVerb.QuadTo:
                    QuadTo(points[i++], points[i++]);
                    break;
                case DrawingPathVerb.CubicTo:
                    CubicTo(points[i++], points[i++], points[i++]);
                    break;
                case DrawingPathVerb.Close:
                    Close();
                    break;
            }
        }
        return this;
    }
    /// <summary>Starts a contour at the specified point.</summary>
    public DrawingPathBuilder MoveTo(Vector2 point)
    {
        _verbs.Add(DrawingPathVerb.MoveTo);
        _points.Add(point);
        _current = _contourStart = point;
        _hasCurrent = true;
        return this;
    }
    /// <summary>Adds a line to the specified point.</summary>
    public DrawingPathBuilder LineTo(Vector2 point)
    {
        _verbs.Add(DrawingPathVerb.LineTo);
        _points.Add(point);
        _current = point;
        _hasCurrent = true;
        return this;
    }
    /// <summary>Adds a quadratic Bézier segment.</summary>
    public DrawingPathBuilder QuadTo(Vector2 control, Vector2 end)
    {
        _verbs.Add(DrawingPathVerb.QuadTo);
        _points.Add(control);
        _points.Add(end);
        _current = end;
        return this;
    }
    /// <summary>Adds a cubic Bézier segment.</summary>
    public DrawingPathBuilder CubicTo(Vector2 control1, Vector2 control2, Vector2 end)
    {
        _verbs.Add(DrawingPathVerb.CubicTo);
        _points.Add(control1);
        _points.Add(control2);
        _points.Add(end);
        _current = end;
        return this;
    }
    /// <summary>Adds an elliptical arc between two endpoints.</summary>
    public DrawingPathBuilder ArcTo(Vector2 end, float radiusX, float radiusY, float rotation = 0, bool largeArc = false, bool clockwise = true)
    {
        if (!_hasCurrent)
        {
            return LineTo(end);
        }

        Vector2 start = _current;
        if (Vector2.DistanceSquared(start, end) <= 1e-12f)
        {
            return this;
        }
        if (radiusX <= 0 || radiusY <= 0)
        {
            return LineTo(end);
        }

        radiusX = MathF.Abs(radiusX);
        radiusY = MathF.Abs(radiusY);
        float phi = rotation, cos = MathF.Cos(phi), sin = MathF.Sin(phi);
        float dx = (start.X - end.X) * .5f, dy = (start.Y - end.Y) * .5f;
        float xPrime = cos * dx + sin * dy, yPrime = -sin * dx + cos * dy;
        float scale = xPrime * xPrime / (radiusX * radiusX) + yPrime * yPrime / (radiusY * radiusY);
        if (scale > 1)
        {
            float factor = MathF.Sqrt(scale);
            radiusX *= factor;
            radiusY *= factor;
        }
        float rx2 = radiusX * radiusX, ry2 = radiusY * radiusY;
        float denominator = rx2 * yPrime * yPrime + ry2 * xPrime * xPrime;
        float numerator = MathF.Max(0, rx2 * ry2 - denominator);
        float sign = largeArc == clockwise ? -1 : 1;
        float coefficient = denominator <= 1e-12f ? 0 : sign * MathF.Sqrt(numerator / denominator);
        float cxPrime = coefficient * radiusX * yPrime / radiusY;
        float cyPrime = -coefficient * radiusY * xPrime / radiusX;
        Vector2 center = new(cos * cxPrime - sin * cyPrime + (start.X + end.X) * .5f, sin * cxPrime + cos * cyPrime + (start.Y + end.Y) * .5f);
        Vector2 u = new((xPrime - cxPrime) / radiusX, (yPrime - cyPrime) / radiusY);
        Vector2 v = new((-xPrime - cxPrime) / radiusX, (-yPrime - cyPrime) / radiusY);
        float startAngle = MathF.Atan2(u.Y, u.X);
        float sweepAngle = MathF.Atan2(u.X * v.Y - u.Y * v.X, Vector2.Dot(u, v));
        if (clockwise && sweepAngle < 0)
        {
            sweepAngle += MathF.Tau;
        }

        if (!clockwise && sweepAngle > 0)
        {
            sweepAngle -= MathF.Tau;
        }

        float maxRadius = MathF.Max(radiusX, radiusY);
        int steps = Math.Clamp((int)MathF.Ceiling(MathF.Abs(sweepAngle) * MathF.Sqrt(maxRadius / .25f)), 1, 256);
        steps = Math.Max(steps, (int)MathF.Ceiling(MathF.Abs(sweepAngle) / (MathF.PI / 2)));
        Vector2 PointAt(float angle) => center + new Vector2(cos * radiusX * MathF.Cos(angle) - sin * radiusY * MathF.Sin(angle), sin * radiusX * MathF.Cos(angle) + cos * radiusY * MathF.Sin(angle));
        Vector2 TangentAt(float angle) => new(-cos * radiusX * MathF.Sin(angle) - sin * radiusY * MathF.Cos(angle), -sin * radiusX * MathF.Sin(angle) + cos * radiusY * MathF.Cos(angle));
        for (int i = 1; i <= steps; i++)
        {
            float firstAngle = startAngle + sweepAngle * (i - 1) / steps, lastAngle = startAngle + sweepAngle * i / steps;
            Vector2 first = i == 1 ? start : PointAt(firstAngle), last = i == steps ? end : PointAt(lastAngle);
            float k = 4f / 3f * MathF.Tan((lastAngle - firstAngle) / 4f);
            CubicTo(first + TangentAt(firstAngle) * k, last - TangentAt(lastAngle) * k, last);
        }
        return this;
    }
    /// <summary>Adds a closed rectangle.</summary>
    public DrawingPathBuilder AddRect(DrawingRect rect) => MoveTo(new(rect.X, rect.Y)).LineTo(new(rect.X + rect.Width, rect.Y)).LineTo(new(rect.X + rect.Width, rect.Y + rect.Height)).LineTo(new(rect.X, rect.Y + rect.Height)).Close();
    /// <summary>Adds a rounded rectangle using quadratic corner curves.</summary>
    public DrawingPathBuilder AddRoundedRect(DrawingRoundedRect rounded)
    {
        DrawingRect r = rounded.Rect;
        float rx = Math.Clamp(rounded.RadiusX, 0, r.Width / 2);
        float ry = Math.Clamp(rounded.RadiusY, 0, r.Height / 2);
        return MoveTo(new(r.X + rx, r.Y)).LineTo(new(r.X + r.Width - rx, r.Y)).QuadTo(new(r.X + r.Width, r.Y), new(r.X + r.Width, r.Y + ry))
            .LineTo(new(r.X + r.Width, r.Y + r.Height - ry)).QuadTo(new(r.X + r.Width, r.Y + r.Height), new(r.X + r.Width - rx, r.Y + r.Height))
            .LineTo(new(r.X + rx, r.Y + r.Height)).QuadTo(new(r.X, r.Y + r.Height), new(r.X, r.Y + r.Height - ry))
            .LineTo(new(r.X, r.Y + ry)).QuadTo(new(r.X, r.Y), new(r.X + rx, r.Y)).Close();
    }
    /// <summary>Adds a circle.</summary>
    public DrawingPathBuilder AddCircle(Vector2 center, float radius) => AddEllipse(new(center, radius, radius));
    /// <summary>Adds an ellipse approximated by cubic Bézier segments.</summary>
    public DrawingPathBuilder AddEllipse(DrawingEllipse ellipse)
    {
        const float k = 0.55228475f;
        Vector2 c = ellipse.Center;
        float x = ellipse.RadiusX, y = ellipse.RadiusY;
        return MoveTo(new(c.X + x, c.Y)).CubicTo(new(c.X + x, c.Y + k * y), new(c.X + k * x, c.Y + y), new(c.X, c.Y + y))
            .CubicTo(new(c.X - k * x, c.Y + y), new(c.X - x, c.Y + k * y), new(c.X - x, c.Y))
            .CubicTo(new(c.X - x, c.Y - k * y), new(c.X - k * x, c.Y - y), new(c.X, c.Y - y))
            .CubicTo(new(c.X + k * x, c.Y - y), new(c.X + x, c.Y - k * y), new(c.X + x, c.Y)).Close();
    }
    /// <summary>Closes the current contour.</summary>
    public DrawingPathBuilder Close()
    {
        _verbs.Add(DrawingPathVerb.Close);
        _current = _contourStart;
        _hasCurrent = true;
        return this;
    }
    /// <summary>Creates an immutable copy of the current path.</summary>
    public DrawingPath Build() => new(_verbs.ToArray(), _points.ToArray(), FillRule);
    /// <summary>Clears all path data.</summary>
    public void Reset()
    {
        _verbs.Clear();
        _points.Clear();
        _current = _contourStart = default;
        _hasCurrent = false;
    }
}
