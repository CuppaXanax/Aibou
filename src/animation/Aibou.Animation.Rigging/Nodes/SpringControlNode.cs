using System.Numerics;
using Aibou.Animation.Procedural;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// Applies secondary damped spring motion via <see cref="ProceduralSpringDamper"/> to any bone, control,
/// or null element (ideal for ears, tails, antennae, or bouncy toon props) at zero steady-state allocations.
/// </summary>
public sealed class SpringControlNode : IRigNode
{
    private bool _initialized;
    private Vector3 _currentPosition;
    private Vector3 _positionVelocity;
    private Vector3 _currentScale = Vector3.One;
    private Vector3 _scaleVelocity;

    /// <summary>
    /// Initializes a new <see cref="SpringControlNode"/>.
    /// </summary>
    /// <param name="name">The node name.</param>
    /// <param name="targetElement">The bone, control, or null element receiving secondary spring motion.</param>
    public SpringControlNode(string name, RigElementKey targetElement)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Node name must not be empty.", nameof(name));
        }

        Name = name;
        TargetElement = targetElement;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>Gets the element driven by this spring damper.</summary>
    public RigElementKey TargetElement { get; }

    /// <summary>Gets or sets the natural angular frequency in radians per second.</summary>
    public float AngularFrequency { get; set; } = 18f;

    /// <summary>
    /// Gets or sets the damping ratio (<c>&lt; 1</c> = underdamped bounce, <c>1</c> = critically damped, <c>&gt; 1</c> = overdamped).
    /// </summary>
    public float DampingRatio { get; set; } = 0.35f;

    /// <summary>Gets or sets the blend weight in <c>[0, 1]</c>.</summary>
    public float Weight { get; set; } = 1f;

    /// <summary>Gets or sets a value indicating whether spring damping applies to global position.</summary>
    public bool ApplyToPosition { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether spring damping applies to local scale.</summary>
    public bool ApplyToScale { get; set; }

    /// <summary>Gets the current simulated spring position.</summary>
    public Vector3 CurrentPosition => _currentPosition;

    /// <summary>Gets the current simulated spring linear velocity.</summary>
    public Vector3 PositionVelocity => _positionVelocity;

    /// <summary>Resets internal spring state so the next evaluation snaps cleanly to the target transform.</summary>
    public void Reset()
    {
        _initialized = false;
        _positionVelocity = Vector3.Zero;
        _scaleVelocity = Vector3.Zero;
    }

    /// <inheritdoc />
    public void Evaluate(RigEvaluationContext context)
    {
        float weight = System.Math.Clamp(Weight, 0f, 1f);
        if (weight <= 0f || !float.IsFinite(weight))
        {
            return;
        }

        RigHierarchy hierarchy = context.Hierarchy;
        Transform global = hierarchy.GetGlobalTransform(TargetElement);

        if (!_initialized)
        {
            _currentPosition = global.Position;
            _positionVelocity = Vector3.Zero;
            _currentScale = global.Scale;
            _scaleVelocity = Vector3.Zero;
            _initialized = true;
            return;
        }

        float dt = context.DeltaTime;
        if (dt <= 0f || !float.IsFinite(dt))
        {
            return;
        }

        Vector3 outPos = global.Position;
        Vector3 outScale = global.Scale;

        if (ApplyToPosition)
        {
            ProceduralSpringDamper.Step(
                ref _currentPosition,
                ref _positionVelocity,
                global.Position,
                AngularFrequency,
                DampingRatio,
                dt);
            outPos = weight < 1f ? Vector3.Lerp(global.Position, _currentPosition, weight) : _currentPosition;
        }

        if (ApplyToScale)
        {
            ProceduralSpringDamper.Step(
                ref _currentScale,
                ref _scaleVelocity,
                global.Scale,
                AngularFrequency,
                DampingRatio,
                dt);
            outScale = weight < 1f ? Vector3.Lerp(global.Scale, _currentScale, weight) : _currentScale;
        }

        hierarchy.SetGlobalTransform(TargetElement, new Transform(outPos, global.Rotation, outScale));
    }
}
