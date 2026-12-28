using System.Numerics;

namespace Aibou.Rendering.Rays;

internal struct BvhBounds
{
    public Vector3 Min;
    public Vector3 Max;

    public BvhBounds(Vector3 min, Vector3 max)
    {
        Min = min;
        Max = max;
    }

    public static BvhBounds FromTriangle(in RayTriangle triangle)
    {
        Vector3 min = Vector3.Min(triangle.A.Position, Vector3.Min(triangle.B.Position, triangle.C.Position));
        Vector3 max = Vector3.Max(triangle.A.Position, Vector3.Max(triangle.B.Position, triangle.C.Position));
        return new BvhBounds(min, max);
    }

    public void Include(in BvhBounds other)
    {
        Min = Vector3.Min(Min, other.Min);
        Max = Vector3.Max(Max, other.Max);
    }

    public bool Intersects(in RaySegment ray, float maxDistance, out float nearDistance)
    {
        double near = ray.MinDistance;
        double far = System.Math.Min(ray.MaxDistance, maxDistance);

        for (int axis = 0; axis < 3; axis++)
        {
            double origin = GetComponent(ray.Origin, axis);
            double direction = GetComponent(ray.Direction, axis);
            double min = GetComponent(Min, axis);
            double max = GetComponent(Max, axis);

            if (direction == 0d)
            {
                if (origin < min || origin > max)
                {
                    nearDistance = 0f;
                    return false;
                }

                continue;
            }

            double first = (min - origin) / direction;
            double second = (max - origin) / direction;
            if (first > second)
            {
                (first, second) = (second, first);
            }

            near = System.Math.Max(near, first);
            far = System.Math.Min(far, second);
            if (near > far)
            {
                nearDistance = 0f;
                return false;
            }
        }

        nearDistance = (float)near;
        return true;
    }

    public static BvhBounds Union(in BvhBounds left, in BvhBounds right)
    {
        return new BvhBounds(Vector3.Min(left.Min, right.Min), Vector3.Max(left.Max, right.Max));
    }

    private static double GetComponent(Vector3 vector, int axis) => axis switch
    {
        0 => vector.X,
        1 => vector.Y,
        _ => vector.Z
    };
}
