using System.Numerics;
using Aibou.Core.Math;
using Aibou.Core.Math.Simd;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CoreMathAndSimdTests
{
    private static readonly int[] TailLengths = [0, 1, 3, 4, 5, 7, 8, 9, 15, 16, 17, 63, 257];

    [Fact]
    public void Mathf_ScalarHelpers_FloatAndDouble_AreCorrect()
    {
        Assert.Equal(1e-5f, Mathf.DefaultEpsilon);
        Assert.True(Mathf.IsNearlyZero(1e-6f));
        Assert.False(Mathf.IsNearlyZero(1e-3f));
        Assert.True(Mathf.IsNearlyZero(1e-13));
        Assert.False(Mathf.IsNearlyZero(1e-8));
        Assert.True(Mathf.NearlyEquals(1.0f, 1.0f + 5e-6f));
        Assert.True(Mathf.NearlyEquals(1.0, 1.0 + 5e-13));
        Assert.True(Mathf.NearlyEquals(180f * Mathf.Deg2Rad, MathF.PI, 1e-5f));
        Assert.True(Mathf.NearlyEquals(MathF.PI * Mathf.Rad2Deg, 180f, 1e-4f));

        Assert.Equal(3f, Mathf.MoveTowards(1f, 10f, 2f));
        Assert.Equal(10f, Mathf.MoveTowards(9f, 10f, 2f));
        Assert.Equal(1f, Mathf.MoveTowards(1f, 10f, -5f));
        Assert.Equal(3.0, Mathf.MoveTowards(1.0, 10.0, 2.0));

        Assert.Equal(0.5f, Mathf.InverseLerp(10f, 20f, 15f), 5);
        Assert.Equal(0f, Mathf.InverseLerp(10f, 20f, 5f));
        Assert.Equal(1f, Mathf.InverseLerp(10f, 20f, 25f));
        Assert.Equal(0f, Mathf.InverseLerp(5f, 5f, 5f));
        Assert.Equal(0.25, Mathf.InverseLerp(0.0, 4.0, 1.0), 10);

        Assert.Equal(50f, Mathf.Remap(5f, 0f, 10f, 0f, 100f), 5);
        Assert.Equal(10f, Mathf.Remap(5f, 5f, 5f, 10f, 20f));
        Assert.Equal(75.0, Mathf.Remap(0.75, 0.0, 1.0, 0.0, 100.0), 10);

        Assert.Equal(1f, Mathf.Repeat(7f, 3f), 5);
        Assert.Equal(2f, Mathf.Repeat(-1f, 3f), 5);
        Assert.Equal(0f, Mathf.Repeat(5f, 0f));
        Assert.Equal(1.0, Mathf.Repeat(7.0, 3.0), 10);

        Assert.Equal(2f, Mathf.PingPong(2f, 3f), 5);
        Assert.Equal(2f, Mathf.PingPong(4f, 3f), 5);
        Assert.Equal(0f, Mathf.PingPong(6f, 3f), 5);
        Assert.Equal(1.0, Mathf.PingPong(5.0, 3.0), 10);

        Assert.True(Mathf.NearlyEquals(Mathf.WrapAngleRadians(3f * MathF.PI), MathF.PI, 1e-5f));
        Assert.True(Mathf.NearlyEquals(Mathf.WrapAngleRadians(-MathF.PI), MathF.PI, 1e-5f));
        Assert.True(Mathf.NearlyEquals(Mathf.DeltaAngleRadians(MathF.PI - 0.1f, -MathF.PI + 0.1f), 0.2f, 1e-5f));
        Assert.True(Mathf.NearlyEquals(Mathf.DeltaAngleRadians(-MathF.PI + 0.1f, MathF.PI - 0.1f), -0.2f, 1e-5f));
        Assert.True(Mathf.NearlyEquals(Mathf.DeltaAngleRadians(System.Math.PI - 0.1, -System.Math.PI + 0.1), 0.2, 1e-10));

        float movedAngle = Mathf.MoveTowardsAngleRadians(MathF.PI - 0.1f, -MathF.PI + 0.1f, 0.15f);
        Assert.True(Mathf.NearlyEquals(Mathf.DeltaAngleRadians(movedAngle, -MathF.PI + 0.1f), 0.05f, 1e-5f));

        float velF = 0f;
        float posF = 0f;
        for (int i = 0; i < 120; i++)
        {
            posF = Mathf.SmoothDamp(posF, 10f, ref velF, 0.2f, float.PositiveInfinity, 1f / 60f);
        }

        Assert.InRange(posF, 9.9f, 10.001f);
        Assert.Equal(posF, Mathf.SmoothDamp(posF, 100f, ref velF, 0.2f, 10f, 0f));

        double velD = 0.0;
        double posD = 0.0;
        for (int i = 0; i < 120; i++)
        {
            posD = Mathf.SmoothDamp(posD, 10.0, ref velD, 0.2, double.PositiveInfinity, 1.0 / 60.0);
        }

        Assert.InRange(posD, 9.9, 10.001);
    }

    [Fact]
    public void VectorMathExtensions_Vector3AndVector2_HandleNormalAndDegenerateInputs()
    {
        Assert.Equal(Vector3.UnitY, Vector3.Zero.NormalizeSafe(Vector3.UnitY));
        Assert.Equal(Vector3.UnitZ, new Vector3(float.NaN, 1f, 0f).NormalizeSafe(Vector3.UnitZ));
        Assert.False(Vector3.Zero.TryNormalize(out Vector3 zeroNorm));
        Assert.Equal(Vector3.Zero, zeroNorm);
        Assert.True(new Vector3(3f, 4f, 0f).TryNormalize(out Vector3 unit3));
        Assert.True(unit3.NearlyEquals(new Vector3(0.6f, 0.8f, 0f)));

        Assert.True(new Vector3(1e-6f, -1e-6f, 0f).IsNearlyZero());
        Assert.True(new Vector3(6f, 8f, 0f).ClampMagnitude(5f).NearlyEquals(new Vector3(3f, 4f, 0f)));
        Assert.True(Vector3.Zero.MoveTowards(new Vector3(10f, 0f, 0f), 3f).NearlyEquals(new Vector3(3f, 0f, 0f)));

        Vector3 vel3 = Vector3.Zero;
        Vector3 damped3 = Vector3.Zero;
        for (int i = 0; i < 120; i++)
        {
            damped3 = damped3.SmoothDamp(new Vector3(5f, -3f, 2f), ref vel3, 0.15f, float.PositiveInfinity, 1f / 60f);
        }

        Assert.True(damped3.NearlyEquals(new Vector3(5f, -3f, 2f), 0.05f));

        Assert.True(new Vector3(3f, 4f, 5f).Project(Vector3.UnitY).NearlyEquals(new Vector3(0f, 4f, 0f)));
        Assert.Equal(Vector3.Zero, new Vector3(3f, 4f, 5f).Project(Vector3.Zero));
        Assert.True(new Vector3(3f, 4f, 5f).ProjectOnPlane(Vector3.UnitY).NearlyEquals(new Vector3(3f, 0f, 5f)));

        Assert.True(Mathf.NearlyEquals(Vector3.UnitX.AngleRadians(Vector3.UnitY), MathF.PI * 0.5f, 1e-5f));
        Assert.True(Mathf.NearlyEquals(Vector3.UnitX.SignedAngleRadians(Vector3.UnitY, Vector3.UnitZ), MathF.PI * 0.5f, 1e-5f));
        Assert.True(Mathf.NearlyEquals(Vector3.UnitX.SignedAngleRadians(Vector3.UnitY, -Vector3.UnitZ), -MathF.PI * 0.5f, 1e-5f));

        Vector3 rotStep = Vector3.UnitX.RotateTowards(Vector3.UnitY, MathF.PI * 0.25f, 0f);
        Assert.True(Mathf.NearlyEquals(rotStep.AngleRadians(Vector3.UnitX), MathF.PI * 0.25f, 1e-5f));
        Vector3 rot180 = Vector3.UnitX.RotateTowards(-Vector3.UnitX, MathF.PI * 0.5f, 0f);
        Assert.True(Mathf.NearlyEquals(rot180.AngleRadians(Vector3.UnitX), MathF.PI * 0.5f, 1e-4f));

        Vector3 slerped = Vector3.UnitX.Slerp(Vector3.UnitY * 3f, 0.5f);
        Assert.True(Mathf.NearlyEquals(slerped.Length(), 2f, 1e-4f));
        Assert.True(Mathf.NearlyEquals(slerped.AngleRadians(Vector3.UnitX), MathF.PI * 0.25f, 1e-4f));

        Vector3 n = new(0f, 5f, 0f);
        Vector3 t = new(1f, 2f, 0f);
        VectorMathExtensions.OrthoNormalize(ref n, ref t);
        Assert.True(Mathf.NearlyEquals(n.Length(), 1f, 1e-5f));
        Assert.True(Mathf.NearlyEquals(t.Length(), 1f, 1e-5f));
        Assert.True(Mathf.IsNearlyZero(Vector3.Dot(n, t), 1e-5f));

        Vector3.UnitY.FindBestAxisVectors(out Vector3 ax1, out Vector3 ax2);
        Assert.True(Mathf.IsNearlyZero(Vector3.Dot(ax1, Vector3.UnitY), 1e-5f));
        Assert.True(Mathf.IsNearlyZero(Vector3.Dot(ax2, Vector3.UnitY), 1e-5f));
        Assert.True(Mathf.IsNearlyZero(Vector3.Dot(ax1, ax2), 1e-5f));

        Assert.True(new Vector3(1f, 2f, 3f).MirrorByPlane(Vector3.UnitY).NearlyEquals(new Vector3(1f, -2f, 3f)));
        Assert.Equal(25f, new Vector3(1f, 99f, 2f).DistanceSquaredXZ(new Vector3(4f, -50f, 6f)), 5);
        Assert.True(new Vector3(3f, 99f, 4f).NormalizeXZ().NearlyEquals(new Vector3(0.6f, 0f, 0.8f)));

        // RH Y-up: -Z forward = 0, -X left = +PI/2, +X right = -PI/2, +Z back = PI
        Assert.True(Mathf.NearlyEquals((-Vector3.UnitZ).HeadingRadians(), 0f, 1e-5f));
        Assert.True(Mathf.NearlyEquals((-Vector3.UnitX).HeadingRadians(), MathF.PI * 0.5f, 1e-5f));
        Assert.True(Mathf.NearlyEquals(Vector3.UnitX.HeadingRadians(), -MathF.PI * 0.5f, 1e-5f));
        Assert.True(Mathf.NearlyEquals(MathF.Abs(Vector3.UnitZ.HeadingRadians()), MathF.PI, 1e-5f));
        Assert.True(new Vector3(1.24f, 2.76f, -0.49f).SnapToGrid(0.5f).NearlyEquals(new Vector3(1.0f, 3.0f, -0.5f)));

        // Vector2
        Assert.Equal(Vector2.UnitX, Vector2.Zero.NormalizeSafe(Vector2.UnitX));
        Assert.False(Vector2.Zero.TryNormalize(out _));
        Assert.True(new Vector2(3f, 4f).TryNormalize(out Vector2 unit2));
        Assert.True(unit2.NearlyEquals(new Vector2(0.6f, 0.8f)));
        Assert.True(new Vector2(6f, 8f).ClampMagnitude(5f).NearlyEquals(new Vector2(3f, 4f)));
        Assert.True(Vector2.Zero.MoveTowards(new Vector2(0f, 10f), 4f).NearlyEquals(new Vector2(0f, 4f)));
        Assert.True(Vector2.UnitX.Perpendicular().NearlyEquals(Vector2.UnitY));
        Assert.True(Mathf.NearlyEquals(Vector2.UnitX.AngleRadians(Vector2.UnitY), MathF.PI * 0.5f, 1e-5f));
        Assert.True(Mathf.NearlyEquals(Vector2.UnitX.SignedAngleRadians(Vector2.UnitY), MathF.PI * 0.5f, 1e-5f));
        Assert.True(Mathf.NearlyEquals(Vector2.UnitY.SignedAngleRadians(Vector2.UnitX), -MathF.PI * 0.5f, 1e-5f));
        Assert.True(Vector2.UnitX.Rotate(MathF.PI * 0.5f).NearlyEquals(Vector2.UnitY, 1e-5f));
        Assert.True(new Vector2(1.24f, -2.76f).SnapToGrid(0.5f).NearlyEquals(new Vector2(1.0f, -3.0f)));

        Vector2 vel2 = Vector2.Zero;
        Vector2 damped2 = Vector2.Zero;
        for (int i = 0; i < 120; i++)
        {
            damped2 = damped2.SmoothDamp(new Vector2(4f, -6f), ref vel2, 0.15f, float.PositiveInfinity, 1f / 60f);
        }

        Assert.True(damped2.NearlyEquals(new Vector2(4f, -6f), 0.05f));
    }

    [Fact]
    public void QuaternionMathExtensions_LookRotation_FromTo_SwingTwist_EulerYxz_AreAccurate()
    {
        // LookRotation RH Y-up (-Z forward)
        Quaternion lookFwd = QuaternionMathExtensions.LookRotation(-Vector3.UnitZ, Vector3.UnitY);
        Assert.True(Vector3.Transform(-Vector3.UnitZ, lookFwd).NearlyEquals(-Vector3.UnitZ, 1e-5f));

        Vector3 targetDir = Vector3.Normalize(new Vector3(1f, 0.5f, -2f));
        Quaternion lookTarget = QuaternionMathExtensions.LookRotation(targetDir, Vector3.UnitY);
        Assert.True(Vector3.Transform(-Vector3.UnitZ, lookTarget).NearlyEquals(targetDir, 1e-5f));

        // Degenerate LookRotation (forward parallel to up, and zero forward)
        Quaternion lookUp = QuaternionMathExtensions.LookRotation(Vector3.UnitY, Vector3.UnitY);
        Assert.True(Vector3.Transform(-Vector3.UnitZ, lookUp).NearlyEquals(Vector3.UnitY, 1e-5f));
        Assert.Equal(Quaternion.Identity, QuaternionMathExtensions.LookRotation(Vector3.Zero, Vector3.UnitY));

        // FromToRotation: normal, parallel, and anti-parallel 180 degrees
        Quaternion rotXY = QuaternionMathExtensions.FromToRotation(Vector3.UnitX, Vector3.UnitY);
        Assert.True(Vector3.Transform(Vector3.UnitX, rotXY).NearlyEquals(Vector3.UnitY, 1e-5f));
        Assert.Equal(Quaternion.Identity, QuaternionMathExtensions.FromToRotation(Vector3.UnitZ, Vector3.UnitZ));

        foreach (Vector3 axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Vector3.Normalize(new Vector3(1f, 2f, 3f)) })
        {
            Quaternion flip = QuaternionMathExtensions.FromToRotation(axis, -axis);
            Assert.True(float.IsFinite(flip.W));
            Assert.True(Vector3.Transform(axis, flip).NearlyEquals(-axis, 1e-4f));
        }

        // AngleRadians & RotateTowards
        Quaternion q90 = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f);
        Assert.True(Mathf.NearlyEquals(Quaternion.Identity.AngleRadians(q90), MathF.PI * 0.5f, 1e-5f));
        Quaternion q45 = Quaternion.Identity.RotateTowards(q90, MathF.PI * 0.25f);
        Assert.True(Mathf.NearlyEquals(Quaternion.Identity.AngleRadians(q45), MathF.PI * 0.25f, 1e-5f));

        // DecomposeSwingTwist reconstruction: swing * twist == q
        Quaternion qCombined =
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.45f) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.35f) *
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.9f);
        qCombined.DecomposeSwingTwist(Vector3.UnitY, out Quaternion swing, out Quaternion twist);
        Quaternion reconstructed = Quaternion.Normalize(swing * twist);
        Assert.True(qCombined.AngleRadians(reconstructed) < 1e-4f);
        Assert.True(Mathf.IsNearlyZero(twist.X, 1e-5f) && Mathf.IsNearlyZero(twist.Z, 1e-5f));

        // YXZ Euler round-trip including gimbal lock
        Vector3[] eulerSamples =
        [
            new(0.3f, -1.1f, 0.5f),
            new(-0.7f, 2.2f, -0.8f),
            new(MathF.PI * 0.5f, 0.6f, 0f),
            new(-MathF.PI * 0.5f, -0.9f, 0f)
        ];
        foreach (Vector3 euler in eulerSamples)
        {
            Quaternion q = QuaternionMathExtensions.FromEulerAnglesYxz(euler);
            Vector3 back = q.ToEulerAnglesYxz();
            Quaternion qBack = QuaternionMathExtensions.FromEulerAnglesYxz(back);
            Assert.True(q.AngleRadians(qBack) < 1e-4f);
        }
    }

    [Fact]
    public void MatrixMathExtensions_TransformNormal_HandlesNonUniformScaleAndTrsDecompose()
    {
        Vector3 translation = new(3f, -4f, 7f);
        Quaternion rotation = Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1f, 2f, -1f)), 0.7f);
        Vector3 nonUniformScale = new(3f, 0.5f, 2f);

        Matrix4x4 trs = new Transform(translation, rotation, nonUniformScale).ToMatrix();

        Assert.True(trs.TransformPoint(Vector3.Zero).NearlyEquals(translation, 1e-5f));
        Assert.True(trs.TransformDirection(Vector3.UnitX).NearlyEquals(
            Vector3.Transform(Vector3.UnitX * nonUniformScale.X, rotation), 1e-4f));

        // Normal transformed by inverse-transpose must remain perpendicular to transformed tangent
        Vector3 localNormal = Vector3.Normalize(new Vector3(1f, 1f, 0f));
        Vector3 localTangent = Vector3.Normalize(new Vector3(1f, -1f, 0f));
        Vector3 worldNormal = trs.TransformNormal(localNormal);
        Vector3 worldTangent = trs.TransformDirection(localTangent);
        Assert.True(Mathf.NearlyEquals(worldNormal.Length(), 1f, 1e-5f));
        Assert.True(Mathf.IsNearlyZero(Vector3.Dot(worldNormal, worldTangent), 1e-4f));

        Assert.True(trs.TryInverse(out Matrix4x4 inv));
        Assert.True((trs * inv).TransformPoint(new Vector3(1f, 2f, 3f)).NearlyEquals(new Vector3(1f, 2f, 3f), 1e-4f));

        Assert.True(trs.TryDecomposeTrs(out Vector3 decT, out Quaternion decR, out Vector3 decS));
        Assert.True(decT.NearlyEquals(translation, 1e-4f));
        Assert.True(decR.AngleRadians(rotation) < 1e-4f);
        Assert.True(decS.NearlyEquals(nonUniformScale, 1e-4f));
    }

    [Fact]
    public void GeometryMath_IntersectionsBarycentricAndOrthonormalBasis_AreAccurate()
    {
        Vector3 a = new(0f, 0f, 0f);
        Vector3 b = new(4f, 0f, 0f);
        Vector3 c = new(0f, 4f, 0f);
        Vector3 centroid = (a + b + c) / 3f;
        Vector3 bary = GeometryMath.BarycentricCoordinates(centroid, a, b, c);
        Assert.True(bary.NearlyEquals(new Vector3(1f / 3f, 1f / 3f, 1f / 3f), 1e-5f));

        Assert.True(GeometryMath.ClosestPointOnSegment(new Vector3(2f, 3f, 0f), a, b).NearlyEquals(new Vector3(2f, 0f, 0f)));
        Assert.Equal(9f, GeometryMath.DistanceSquaredToSegment(new Vector3(2f, 3f, 0f), a, b), 5);

        Assert.True(GeometryMath.TryIntersectRayPlane(
            new Vector3(0f, 5f, 0f), -Vector3.UnitY, Vector3.Zero, Vector3.UnitY, out float planeDist));
        Assert.Equal(5f, planeDist, 5);
        Assert.False(GeometryMath.TryIntersectRayPlane(
            new Vector3(0f, 5f, 0f), Vector3.UnitX, Vector3.Zero, Vector3.UnitY, out _));

        Assert.True(GeometryMath.TryIntersectRaySphere(
            new Vector3(0f, 0f, 5f), -Vector3.UnitZ, Vector3.Zero, 2f, out float sphereDist));
        Assert.Equal(3f, sphereDist, 5);
        Assert.False(GeometryMath.TryIntersectRaySphere(
            new Vector3(0f, 5f, 5f), -Vector3.UnitZ, Vector3.Zero, 2f, out _));

        BoundingBox box = new(new Vector3(-1f, -1f, -1f), new Vector3(1f, 1f, 1f));
        Assert.True(GeometryMath.TryIntersectRayBox(
            new Vector3(0f, 0f, 5f), -Vector3.UnitZ, in box, out float tMin, out float tMax));
        Assert.Equal(4f, tMin, 5);
        Assert.Equal(6f, tMax, 5);
        Assert.False(GeometryMath.TryIntersectRayBox(
            new Vector3(5f, 0f, 5f), -Vector3.UnitZ, in box, out _, out _));

        // Möller–Trumbore ray-triangle hit & miss
        Assert.True(GeometryMath.TryIntersectRayTriangle(
            new Vector3(1f, 1f, 5f), -Vector3.UnitZ, a, b, c, out float triDist, out Vector2 uv));
        Assert.Equal(5f, triDist, 5);
        Assert.True(uv.NearlyEquals(new Vector2(0.25f, 0.25f), 1e-5f));
        Assert.False(GeometryMath.TryIntersectRayTriangle(
            new Vector3(3f, 3f, 5f), -Vector3.UnitZ, a, b, c, out _, out _));

        // Duff et al. branchless orthonormal basis across all cardinal + oblique normals
        Vector3[] normals =
        [
            Vector3.UnitX, -Vector3.UnitX,
            Vector3.UnitY, -Vector3.UnitY,
            Vector3.UnitZ, -Vector3.UnitZ,
            Vector3.Normalize(new Vector3(1f, -2f, 3f))
        ];
        foreach (Vector3 normal in normals)
        {
            GeometryMath.BuildOrthonormalBasis(normal, out Vector3 tangent, out Vector3 bitangent);
            Assert.True(Mathf.NearlyEquals(tangent.Length(), 1f, 1e-5f));
            Assert.True(Mathf.NearlyEquals(bitangent.Length(), 1f, 1e-5f));
            Assert.True(Mathf.IsNearlyZero(Vector3.Dot(normal, tangent), 1e-5f));
            Assert.True(Mathf.IsNearlyZero(Vector3.Dot(normal, bitangent), 1e-5f));
            Assert.True(Mathf.IsNearlyZero(Vector3.Dot(tangent, bitangent), 1e-5f));
        }
    }

    [Fact]
    public void EasingMathAndSplineMath_EndpointsAndDerivatives_AreCorrect()
    {
        Func<float, float>[] easings =
        [
            EasingMath.Linear, EasingMath.SmoothStep, EasingMath.SmootherStep,
            EasingMath.EaseInQuad, EasingMath.EaseOutQuad, EasingMath.EaseInOutQuad,
            EasingMath.EaseInCubic, EasingMath.EaseOutCubic, EasingMath.EaseInOutCubic,
            EasingMath.EaseOutBack, EasingMath.EaseOutElastic
        ];
        foreach (Func<float, float> ease in easings)
        {
            Assert.True(Mathf.NearlyEquals(ease(0f), 0f, 1e-4f));
            Assert.True(Mathf.NearlyEquals(ease(1f), 1f, 1e-4f));
        }
        Assert.True(EasingMath.EaseOutBack(0.6f) > 1f);

        Vector3 p0 = new(0f, 0f, 0f);
        Vector3 p1 = new(1f, 3f, 0f);
        Vector3 p2 = new(2f, -1f, 1f);
        Vector3 p3 = new(3f, 2f, 2f);
        Assert.True(SplineMath.CubicBezier(p0, p1, p2, p3, 0f).NearlyEquals(p0));
        Assert.True(SplineMath.CubicBezier(p0, p1, p2, p3, 1f).NearlyEquals(p3));
        Assert.Equal(0f, SplineMath.CubicBezier(0f, 1f, 2f, 3f, 0f), 5);
        Assert.Equal(3f, SplineMath.CubicBezier(0f, 1f, 2f, 3f, 1f), 5);

        // Verify Bézier tangent against central finite difference
        const float eps = 1e-3f;
        Vector3 fd = (SplineMath.CubicBezier(p0, p1, p2, p3, 0.5f + eps) -
                      SplineMath.CubicBezier(p0, p1, p2, p3, 0.5f - eps)) / (2f * eps);
        Assert.True(SplineMath.CubicBezierTangent(p0, p1, p2, p3, 0.5f).NearlyEquals(fd, 1e-2f));

        Assert.True(SplineMath.Hermite(p0, p1, p3, p2, 0f).NearlyEquals(p0));
        Assert.True(SplineMath.Hermite(p0, p1, p3, p2, 1f).NearlyEquals(p3));
        Assert.True(SplineMath.CatmullRom(p0, p1, p2, p3, 0f).NearlyEquals(p1));
        Assert.True(SplineMath.CatmullRom(p0, p1, p2, p3, 1f).NearlyEquals(p2));
    }

    [Fact]
    public void SimdMath_AllKernels_MatchScalarAcrossOddAndTailLengths()
    {
        Assert.Contains(SimdMath.ActiveVectorFloatWidth, new[] { 1, 4, 8, 16 });

        Random rng = new(42);
        Matrix4x4 mat = new Transform(
            new Vector3(4f, -2f, 9f),
            Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1f, 1f, 1f)), 0.8f),
            new Vector3(1.5f, 0.75f, 2.25f)).ToMatrix();
        Vector3 origin = new(1.5f, -2.5f, 3.5f);
        Vector3 qMin = new(-2f, -2f, -2f);
        Vector3 qMax = new(2f, 2f, 2f);
        const float dt = 1f / 60f;
        const float lerpT = 0.37f;

        foreach (int n in TailLengths)
        {
            Vector3[] posAos = new Vector3[n];
            Vector3[] posRef = new Vector3[n];
            Vector3[] velAos = new Vector3[n];
            Vector3[] bAos = new Vector3[n];
            Vector3[] dstAos = new Vector3[n];
            float[] px = new float[n];
            float[] py = new float[n];
            float[] pz = new float[n];
            float[] vx = new float[n];
            float[] vy = new float[n];
            float[] vz = new float[n];
            float[] bx = new float[n];
            float[] by = new float[n];
            float[] bz = new float[n];
            float[] dx = new float[n];
            float[] dy = new float[n];
            float[] dz = new float[n];
            float[] resAos = new float[n];
            float[] resSoa = new float[n];
            Quaternion[] qa = new Quaternion[n];
            Quaternion[] qb = new Quaternion[n];
            Quaternion[] qDst = new Quaternion[n];
            Vector3[] aabbMin = new Vector3[n];
            Vector3[] aabbMax = new Vector3[n];
            byte[] hits = new byte[n];
            float[] qSrc = new float[n];
            uint[] qPacked = new uint[n];
            float[] qUnpacked = new float[n];

            for (int i = 0; i < n; i++)
            {
                Vector3 p = (i % 13 == 0)
                    ? Vector3.Zero
                    : new Vector3((float)(rng.NextDouble() * 10 - 5), (float)(rng.NextDouble() * 10 - 5), (float)(rng.NextDouble() * 10 - 5));
                Vector3 v = new((float)(rng.NextDouble() * 4 - 2), (float)(rng.NextDouble() * 4 - 2), (float)(rng.NextDouble() * 4 - 2));
                Vector3 b = new((float)(rng.NextDouble() * 4 - 2), (float)(rng.NextDouble() * 4 - 2), (float)(rng.NextDouble() * 4 - 2));

                posAos[i] = p;
                posRef[i] = p;
                velAos[i] = v;
                bAos[i] = b;
                px[i] = p.X;
                py[i] = p.Y;
                pz[i] = p.Z;
                vx[i] = v.X;
                vy[i] = v.Y;
                vz[i] = v.Z;
                bx[i] = b.X;
                by[i] = b.Y;
                bz[i] = b.Z;

                Quaternion q1 = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(rng.NextDouble() * MathF.Tau));
                Quaternion q2 = Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)(rng.NextDouble() * MathF.Tau));
                if (i % 2 == 0)
                {
                    q2 = -q2; // Force opposite hemisphere shortest-path flip
                }

                qa[i] = q1;
                qb[i] = q2;

                aabbMin[i] = p - new Vector3(0.5f);
                aabbMax[i] = p + new Vector3(0.5f);
                qSrc[i] = (float)(rng.NextDouble() * 120.0 - 60.0); // includes out-of-range values for [-50, 50]
            }

            // 1. Integrate (AoS + SoA)
            SimdMath.Integrate(posAos, velAos, dt);
            SimdMath.IntegrateSoA(px, py, pz, vx, vy, vz, dt);
            for (int i = 0; i < n; i++)
            {
                Vector3 expected = posRef[i] + (velAos[i] * dt);
                Assert.True(posAos[i].NearlyEquals(expected, 1e-4f));
                Assert.True(new Vector3(px[i], py[i], pz[i]).NearlyEquals(expected, 1e-4f));
            }

            // 2. DistanceSquared (AoS + SoA)
            SimdMath.DistanceSquared(posAos, origin, resAos);
            SimdMath.DistanceSquaredSoA(px, py, pz, origin, resSoa);
            for (int i = 0; i < n; i++)
            {
                float expected = Vector3.DistanceSquared(posAos[i], origin);
                Assert.True(Mathf.NearlyEquals(resAos[i], expected, 1e-3f));
                Assert.True(Mathf.NearlyEquals(resSoa[i], expected, 1e-3f));
            }

            // 3. Dot (AoS + SoA)
            SimdMath.Dot(posAos, bAos, resAos);
            SimdMath.DotSoA(px, py, pz, bx, by, bz, resSoa);
            for (int i = 0; i < n; i++)
            {
                float expected = Vector3.Dot(posAos[i], bAos[i]);
                Assert.True(Mathf.NearlyEquals(resAos[i], expected, 1e-3f));
                Assert.True(Mathf.NearlyEquals(resSoa[i], expected, 1e-3f));
            }

            // 4. NormalizeSafe (AoS + SoA)
            SimdMath.NormalizeSafe(posRef, dstAos);
            for (int i = 0; i < n; i++)
            {
                px[i] = posRef[i].X;
                py[i] = posRef[i].Y;
                pz[i] = posRef[i].Z;
            }
            SimdMath.NormalizeSafeSoA(px, py, pz, dx, dy, dz);
            for (int i = 0; i < n; i++)
            {
                Vector3 expected = posRef[i].NormalizeSafe();
                Assert.True(dstAos[i].NearlyEquals(expected, 1e-4f));
                Assert.True(new Vector3(dx[i], dy[i], dz[i]).NearlyEquals(expected, 1e-4f));
            }

            // 5. Lerp (Vector3 + float)
            SimdMath.Lerp(posRef, bAos, lerpT, dstAos);
            SimdMath.Lerp(px, bx, lerpT, resSoa);
            for (int i = 0; i < n; i++)
            {
                Vector3 expected = Vector3.Lerp(posRef[i], bAos[i], lerpT);
                Assert.True(dstAos[i].NearlyEquals(expected, 1e-4f));
                Assert.True(Mathf.NearlyEquals(resSoa[i], expected.X, 1e-4f));
            }

            // 6. TransformPoints (AoS + SoA)
            SimdMath.TransformPoints(posRef, in mat, dstAos);
            SimdMath.TransformPointsSoA(px, py, pz, in mat, dx, dy, dz);
            for (int i = 0; i < n; i++)
            {
                Vector3 expected = Vector3.Transform(posRef[i], mat);
                Assert.True(dstAos[i].NearlyEquals(expected, 1e-3f));
                Assert.True(new Vector3(dx[i], dy[i], dz[i]).NearlyEquals(expected, 1e-3f));
            }

            // 7. NlerpQuaternions
            SimdMath.NlerpQuaternions(qa, qb, lerpT, qDst);
            for (int i = 0; i < n; i++)
            {
                Quaternion expected = Quaternion.Lerp(qa[i], qb[i], lerpT);
                Assert.True(qDst[i].AngleRadians(expected) < 1e-3f);
            }

            // 8. IntersectAabb
            SimdMath.IntersectAabb(aabbMin, aabbMax, qMin, qMax, hits);
            for (int i = 0; i < n; i++)
            {
                bool expected =
                    aabbMin[i].X <= qMax.X && aabbMax[i].X >= qMin.X &&
                    aabbMin[i].Y <= qMax.Y && aabbMax[i].Y >= qMin.Y &&
                    aabbMin[i].Z <= qMax.Z && aabbMax[i].Z >= qMin.Z;
                Assert.Equal(expected ? (byte)1 : (byte)0, hits[i]);
            }

            // 9. QuantizeFloats & DequantizeFloats (16-bit and 32-bit)
            SimdMath.QuantizeFloats(qSrc, -50f, 50f, 16, qPacked);
            SimdMath.DequantizeFloats(qPacked, -50f, 50f, 16, qUnpacked);
            for (int i = 0; i < n; i++)
            {
                float clamped = System.Math.Clamp(qSrc[i], -50f, 50f);
                Assert.True(Mathf.NearlyEquals(qUnpacked[i], clamped, 100f / 65535f + 1e-4f));
            }

            // 10. ComputeBounds (AoS + SoA)
            SimdMath.ComputeBounds(posRef, out Vector3 minAos, out Vector3 maxAos);
            SimdMath.ComputeBoundsSoA(px, py, pz, out Vector3 minSoa, out Vector3 maxSoa);
            if (n == 0)
            {
                Assert.Equal(new Vector3(float.MaxValue), minAos);
                Assert.Equal(new Vector3(float.MinValue), maxAos);
                Assert.Equal(minAos, minSoa);
                Assert.Equal(maxAos, maxSoa);
            }
            else
            {
                Vector3 expMin = new(float.MaxValue);
                Vector3 expMax = new(float.MinValue);
                for (int i = 0; i < n; i++)
                {
                    expMin = Vector3.Min(expMin, posRef[i]);
                    expMax = Vector3.Max(expMax, posRef[i]);
                }
                Assert.True(minAos.NearlyEquals(expMin, 1e-5f));
                Assert.True(maxAos.NearlyEquals(expMax, 1e-5f));
                Assert.True(minSoa.NearlyEquals(expMin, 1e-5f));
                Assert.True(maxSoa.NearlyEquals(expMax, 1e-5f));
            }
        }
    }

    [Fact]
    public void SimdMath_AllKernels_ZeroSteadyStateAllocations()
    {
        const int n = 257;
        Vector3[] pos = new Vector3[n];
        Vector3[] vel = new Vector3[n];
        Vector3[] dst = new Vector3[n];
        float[] px = new float[n];
        float[] py = new float[n];
        float[] pz = new float[n];
        float[] vx = new float[n];
        float[] vy = new float[n];
        float[] vz = new float[n];
        float[] dx = new float[n];
        float[] dy = new float[n];
        float[] dz = new float[n];
        float[] res = new float[n];
        Quaternion[] qa = new Quaternion[n];
        Quaternion[] qb = new Quaternion[n];
        Quaternion[] qd = new Quaternion[n];
        byte[] hits = new byte[n];
        uint[] packed = new uint[n];

        for (int i = 0; i < n; i++)
        {
            pos[i] = new Vector3(i * 0.1f, i * 0.2f, i * 0.3f);
            vel[i] = new Vector3(1f, -0.5f, 0.25f);
            px[i] = pos[i].X;
            py[i] = pos[i].Y;
            pz[i] = pos[i].Z;
            vx[i] = vel[i].X;
            vy[i] = vel[i].Y;
            vz[i] = vel[i].Z;
            qa[i] = Quaternion.Identity;
            qb[i] = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f);
        }

        Matrix4x4 mat = Matrix4x4.CreateTranslation(1f, 2f, 3f);

        AllocationGate.AssertZeroAllocation(() =>
        {
            SimdMath.Integrate(pos, vel, 0.016f);
            SimdMath.IntegrateSoA(px, py, pz, vx, vy, vz, 0.016f);
            SimdMath.MultiplyAdd(px, vx, 0.016f, res);
            SimdMath.DistanceSquared(pos, Vector3.Zero, res);
            SimdMath.DistanceSquaredSoA(px, py, pz, Vector3.Zero, res);
            SimdMath.Dot(pos, vel, res);
            SimdMath.DotSoA(px, py, pz, vx, vy, vz, res);
            SimdMath.NormalizeSafe(pos, dst);
            SimdMath.NormalizeSafeSoA(px, py, pz, dx, dy, dz);
            SimdMath.Lerp(pos, vel, 0.5f, dst);
            SimdMath.Lerp(px, vx, 0.5f, res);
            SimdMath.TransformPoints(pos, in mat, dst);
            SimdMath.TransformPointsSoA(px, py, pz, in mat, dx, dy, dz);
            SimdMath.NlerpQuaternions(qa, qb, 0.5f, qd);
            SimdMath.IntersectAabb(pos, dst, -Vector3.One, Vector3.One, hits);
            SimdMath.QuantizeFloats(px, -100f, 100f, 16, packed);
            SimdMath.DequantizeFloats(packed, -100f, 100f, 16, res);
            SimdMath.ComputeBounds(pos, out _, out _);
            SimdMath.ComputeBoundsSoA(px, py, pz, out _, out _);
        });
    }
}
