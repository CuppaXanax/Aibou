using System.Numerics;

namespace Aibou.Rendering.Rays;

internal sealed class BvhBuilder
{
    private const int LeafSize = 4;

    private readonly RayTriangle[] _triangles;
    private readonly int[] _primitiveOrder;
    private readonly BvhNode[] _nodes;
    private readonly CentroidComparer _comparer;
    private int _nodeCount;

    private BvhBuilder(RayTriangle[] triangles)
    {
        _triangles = triangles;
        _primitiveOrder = new int[triangles.Length];
        _nodes = new BvhNode[triangles.Length == 0 ? 0 : (triangles.Length * 2) - 1];
        _comparer = new CentroidComparer(triangles);
    }

    public static void Build(
        RayTriangle[] triangles,
        out int[] primitiveOrder,
        out BvhNode[] nodes,
        out int nodeCount)
    {
        var builder = new BvhBuilder(triangles);
        if (triangles.Length > 0)
        {
            for (int i = 0; i < triangles.Length; i++)
            {
                builder._primitiveOrder[i] = i;
            }

            builder.BuildNode(0, triangles.Length);
        }

        primitiveOrder = builder._primitiveOrder;
        nodes = builder._nodes;
        nodeCount = builder._nodeCount;
    }

    private int BuildNode(int first, int count)
    {
        int nodeIndex = _nodeCount++;
        BvhBounds bounds = BvhBounds.FromTriangle(_triangles[_primitiveOrder[first]]);
        BvhBounds centroidBounds = GetCentroidBounds(first, count);

        for (int i = 1; i < count; i++)
        {
            BvhBounds primitiveBounds = BvhBounds.FromTriangle(_triangles[_primitiveOrder[first + i]]);
            bounds.Include(primitiveBounds);
        }

        if (count <= LeafSize)
        {
            _nodes[nodeIndex] = new BvhNode
            {
                Bounds = bounds,
                FirstPrimitive = first,
                PrimitiveCount = count,
                Left = -1,
                Right = -1
            };
            return nodeIndex;
        }

        int axis = WidestAxis(centroidBounds);
        _comparer.Axis = axis;
        Array.Sort(_primitiveOrder, first, count, _comparer);
        int leftCount = count / 2;
        int left = BuildNode(first, leftCount);
        int right = BuildNode(first + leftCount, count - leftCount);
        _nodes[nodeIndex] = new BvhNode
        {
            Bounds = bounds,
            Left = left,
            Right = right,
            FirstPrimitive = 0,
            PrimitiveCount = 0
        };
        return nodeIndex;
    }

    private BvhBounds GetCentroidBounds(int first, int count)
    {
        Vector3 centroid = Centroid(_triangles[_primitiveOrder[first]]);
        var bounds = new BvhBounds(centroid, centroid);
        for (int i = 1; i < count; i++)
        {
            centroid = Centroid(_triangles[_primitiveOrder[first + i]]);
            bounds.Min = System.Numerics.Vector3.Min(bounds.Min, centroid);
            bounds.Max = System.Numerics.Vector3.Max(bounds.Max, centroid);
        }

        return bounds;
    }

    private static int WidestAxis(BvhBounds bounds)
    {
        double x = (double)bounds.Max.X - bounds.Min.X;
        double y = (double)bounds.Max.Y - bounds.Min.Y;
        double z = (double)bounds.Max.Z - bounds.Min.Z;
        return x >= y && x >= z ? 0 : y >= z ? 1 : 2;
    }

    private static Vector3 Centroid(in RayTriangle triangle)
    {
        return new Vector3(
            (float)(((double)triangle.A.Position.X + triangle.B.Position.X + triangle.C.Position.X) / 3d),
            (float)(((double)triangle.A.Position.Y + triangle.B.Position.Y + triangle.C.Position.Y) / 3d),
            (float)(((double)triangle.A.Position.Z + triangle.B.Position.Z + triangle.C.Position.Z) / 3d));
    }

    private sealed class CentroidComparer : IComparer<int>
    {
        private readonly RayTriangle[] _triangles;

        public CentroidComparer(RayTriangle[] triangles) => _triangles = triangles;

        public int Axis { get; set; }

        public int Compare(int left, int right)
        {
            double leftValue = GetAxis(Centroid(_triangles[left]), Axis);
            double rightValue = GetAxis(Centroid(_triangles[right]), Axis);
            int result = leftValue.CompareTo(rightValue);
            return result != 0 ? result : left.CompareTo(right);
        }

        private static double GetAxis(Vector3 value, int axis) => axis switch
        {
            0 => value.X,
            1 => value.Y,
            _ => value.Z
        };
    }
}
