using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// Aims a bone or null element toward a target control with configurable local forward/up axes,
/// yaw/pitch angular limits, and blend weight at zero steady-state allocations.
/// </summary>
public sealed class AimConstraintNode : IRigNode
{
    private const float DirectionEpsilon = 1e-6f;

    /// <summary>
    /// Initializes a new <see cref="AimConstraintNode"/>.
    /// </summary>
    /// <param name="name">The node name.</param>
    /// <param name="targetElement">The bone or null element to aim.</param>
    /// <param name="aimTargetControl">The control element to aim toward.</param>
    public AimConstraintNode(string name, RigElementKey targetElement, RigElementKey aimTargetControl)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Node name must not be empty.", nameof(name));
        }

        Name = name;
        TargetElement = targetElement;
        AimTargetControl = aimTargetControl;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>Gets the element rotated to aim at <see cref="AimTargetControl"/>.</summary>
    public RigElementKey TargetElement { get; }

    /// <summary>Gets the target control element to aim toward.</summary>
    public RigElementKey AimTargetControl { get; }

    /// <summary>Gets or sets the local forward axis of <see cref="TargetElement"/> (default <c>-Z</c>).</summary>
    public Vector3 LocalForwardAxis { get; set; } = -Vector3.UnitZ;

    /// <summary>Gets or sets the local up axis of <see cref="TargetElement"/> (default <c>+Y</c>).</summary>
    public Vector3 LocalUpAxis { get; set; } = Vector3.UnitY;

    /// <summary>Gets or sets the world up reference axis (default <c>+Y</c>).</summary>
    public Vector3 WorldUpAxis { get; set; } = Vector3.UnitY;

    /// <summary>Gets or sets the maximum yaw angle in radians relative to the element's current forward orientation.</summary>
    public float MaxYawRadians { get; set; } = MathF.PI;

    /// <summary>Gets or sets the maximum pitch angle in radians relative to the element's current forward orientation.</summary>
    public float MaxPitchRadians { get; set; } = MathF.PI * 0.5f;

    /// <summary>Gets or sets the blend weight in <c>[0, 1]</c>.</summary>
    public float Weight { get; set; } = 1f;

    /// <inheritdoc />
    public void Evaluate(RigEvaluationContext context)
    {
        float weight = System.Math.Clamp(Weight, 0f, 1f);
        if (weight <= 0f || !float.IsFinite(weight))
        {
            return;
        }

        RigHierarchy hierarchy = context.Hierarchy;
        Transform elemGlobal = hierarchy.GetGlobalTransform(TargetElement);
        Transform aimGlobal = hierarchy.GetGlobalTransform(AimTargetControl);

        Vector3 toTarget = aimGlobal.Position - elemGlobal.Position;
        if (!toTarget.TryNormalize(out Vector3 worldTargetDir))
        {
            return;
        }

        Vector3 localFwd = LocalForwardAxis.NormalizeSafe(-Vector3.UnitZ);
        Vector3 localUp = LocalUpAxis.NormalizeSafe(Vector3.UnitY);
        Vector3 worldUp = WorldUpAxis.NormalizeSafe(Vector3.UnitY);

        // Compute yaw and pitch in the element's current reference frame and clamp to limits.
        Quaternion currentRot = RigTransformMath.NormalizeOrIdentity(elemGlobal.Rotation);
        Vector3 refForward = Vector3.Transform(localFwd, currentRot).NormalizeSafe(-Vector3.UnitZ);
        Vector3 refUp = Vector3.Transform(localUp, currentRot).NormalizeSafe(worldUp);
        Vector3 refRight = Vector3.Cross(refForward, refUp);
        if (!refRight.TryNormalize(out refRight))
        {
            GeometryMath.BuildOrthonormalBasis(refForward, out refRight, out refUp);
        }
        else
        {
            refUp = Vector3.Cross(refRight, refForward).NormalizeSafe(worldUp);
        }

        float fDot = Vector3.Dot(worldTargetDir, refForward);
        float rDot = Vector3.Dot(worldTargetDir, refRight);
        float uDot = Vector3.Dot(worldTargetDir, refUp);

        float yaw = MathF.Atan2(rDot, fDot);
        float horiz = MathF.Sqrt((fDot * fDot) + (rDot * rDot));
        float pitch = MathF.Atan2(uDot, horiz);

        float maxYaw = MathF.Max(0f, MaxYawRadians);
        float maxPitch = MathF.Max(0f, MaxPitchRadians);
        yaw = System.Math.Clamp(yaw, -maxYaw, maxYaw);
        pitch = System.Math.Clamp(pitch, -maxPitch, maxPitch);

        (float sinYaw, float cosYaw) = MathF.SinCos(yaw);
        (float sinPitch, float cosPitch) = MathF.SinCos(pitch);

        Vector3 clampedWorldDir =
            (refForward * (cosPitch * cosYaw)) +
            (refRight * (cosPitch * sinYaw)) +
            (refUp * sinPitch);

        if (clampedWorldDir.LengthSquared() <= DirectionEpsilon)
        {
            return;
        }

        clampedWorldDir = Vector3.Normalize(clampedWorldDir);

        // Align localFwd -> clampedWorldDir and roll localUp toward worldUp.
        Quaternion alignFwd = QuaternionMathExtensions.FromToRotation(localFwd, clampedWorldDir);
        Vector3 desiredUp = worldUp.ProjectOnPlane(clampedWorldDir);
        Quaternion targetGlobalRot = alignFwd;
        if (desiredUp.TryNormalize(out Vector3 desiredUpNorm))
        {
            Vector3 rotatedUp = Vector3.Transform(localUp, alignFwd).ProjectOnPlane(clampedWorldDir);
            if (rotatedUp.TryNormalize(out Vector3 rotatedUpNorm))
            {
                Quaternion twist = QuaternionMathExtensions.FromToRotation(rotatedUpNorm, desiredUpNorm);
                targetGlobalRot = RigTransformMath.NormalizeOrIdentity(twist * alignFwd);
            }
        }

        Quaternion finalRot = weight < 1f
            ? RigTransformMath.NormalizeOrIdentity(Quaternion.Slerp(currentRot, targetGlobalRot, weight))
            : targetGlobalRot;

        hierarchy.SetGlobalTransform(TargetElement, new Transform(elemGlobal.Position, finalRot, elemGlobal.Scale));
    }
}
