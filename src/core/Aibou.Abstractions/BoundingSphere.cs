using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Core.Math;

[StructLayout(LayoutKind.Sequential)]
public readonly struct BoundingSphere(Vector3 center, float radius)
{
    public readonly Vector3 Center = center;
    public readonly float Radius = radius;

    public BoundingSphere Transform(in Matrix4x4 worldMatrix)
    {
        Vector3 worldCenter = Vector3.Transform(Center, worldMatrix);
        float sx = new Vector3(worldMatrix.M11, worldMatrix.M12, worldMatrix.M13).Length();
        float sy = new Vector3(worldMatrix.M21, worldMatrix.M22, worldMatrix.M23).Length();
        float sz = new Vector3(worldMatrix.M31, worldMatrix.M32, worldMatrix.M33).Length();
        float maxScale = MathF.Max(sx, MathF.Max(sy, sz));
        return new BoundingSphere(worldCenter, Radius * maxScale);
    }
}
