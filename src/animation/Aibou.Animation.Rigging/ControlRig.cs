using Aibou.Animation.Rigging.Modules;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging;

/// <summary>
/// Modular control rig holding a <see cref="RigHierarchy"/>, an ordered forward-solve node graph,
/// and optional backward-solve bindings for control baking, operating at zero steady-state allocations.
/// </summary>
public sealed class ControlRig
{
    private readonly List<IRigNode> _nodes = [];
    private readonly List<RigBackwardBinding> _backwardBindings = [];
    private readonly RigEvaluationContext _context;

    /// <summary>
    /// Initializes a new <see cref="ControlRig"/> bound to <paramref name="skeleton"/>.
    /// </summary>
    /// <param name="skeleton">The target skeleton asset.</param>
    public ControlRig(AibouSkeleton skeleton)
    {
        Hierarchy = new RigHierarchy(skeleton);
        _context = new RigEvaluationContext(Hierarchy);
    }

    /// <summary>Gets the rig hierarchy containing bones, controls, nulls, and curves.</summary>
    public RigHierarchy Hierarchy { get; }

    /// <summary>Gets the ordered forward-solve execution graph.</summary>
    public IReadOnlyList<IRigNode> Nodes => _nodes;

    /// <summary>Gets the registered backward-solve bindings used by <see cref="EvaluateBackwards"/>.</summary>
    public IReadOnlyList<RigBackwardBinding> BackwardBindings => _backwardBindings;

    /// <summary>Gets the accumulated evaluation time in seconds.</summary>
    public float ElapsedTime => _context.ElapsedTime;

    /// <summary>Appends a node to the forward-solve execution graph.</summary>
    /// <param name="node">The rig node to append.</param>
    public void AddNode(IRigNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        _nodes.Add(node);
    }

    /// <summary>Applies a composable <see cref="IRigModule"/> to populate controls, nodes, and backward bindings.</summary>
    /// <param name="module">The rig module to build.</param>
    public void AddModule(IRigModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        module.Build(this);
    }

    /// <summary>Registers a backward-solve binding for <see cref="EvaluateBackwards"/>.</summary>
    /// <param name="binding">The control-to-bone binding.</param>
    public void AddBackwardBinding(RigBackwardBinding binding) => _backwardBindings.Add(binding);

    /// <summary>Sets the local transform of the named control.</summary>
    /// <param name="controlName">The control name.</param>
    /// <param name="localTransform">The new local transform.</param>
    public void SetControlTransform(string controlName, Transform localTransform) =>
        Hierarchy.SetLocalTransform(RigElementKey.Control(controlName), localTransform);

    /// <summary>Sets the model-space global transform of the named control.</summary>
    /// <param name="controlName">The control name.</param>
    /// <param name="globalTransform">The new global transform.</param>
    public void SetControlGlobalTransform(string controlName, Transform globalTransform) =>
        Hierarchy.SetGlobalTransform(RigElementKey.Control(controlName), globalTransform);

    /// <summary>Sets the scalar value of a float control.</summary>
    /// <param name="controlName">The control name.</param>
    /// <param name="value">The desired float value.</param>
    public void SetControlFloat(string controlName, float value) =>
        Hierarchy.SetControlFloat(controlName, value);

    /// <summary>Sets the boolean value of a bool control.</summary>
    /// <param name="controlName">The control name.</param>
    /// <param name="value">The desired boolean value.</param>
    public void SetControlBool(string controlName, bool value) =>
        Hierarchy.SetControlBool(controlName, value);

    /// <summary>
    /// Executes all enabled forward-solve nodes in order without allocating managed memory.
    /// </summary>
    /// <param name="deltaTime">Frame delta time in seconds.</param>
    public void Evaluate(float deltaTime)
    {
        float safeDt = deltaTime > 0f && float.IsFinite(deltaTime) ? deltaTime : 0f;
        _context.DeltaTime = safeDt;
        _context.ElapsedTime += safeDt;

        int count = _nodes.Count;
        for (int i = 0; i < count; i++)
        {
            IRigNode node = _nodes[i];
            if (node.Enabled)
            {
                node.Evaluate(_context);
            }
        }
    }

    /// <summary>
    /// Executes backward-solve bindings to snap registered controls to the current bone transforms for clip baking.
    /// </summary>
    public void EvaluateBackwards()
    {
        int count = _backwardBindings.Count;
        for (int i = 0; i < count; i++)
        {
            RigBackwardBinding binding = _backwardBindings[i];
            if (!binding.ControlKey.IsValid || (uint)binding.BoneIndex >= (uint)Hierarchy.BoneCount)
            {
                continue;
            }

            Transform boneGlobal = Hierarchy.GetBoneGlobalTransform(binding.BoneIndex);
            Transform controlGlobal = RigTransformMath.Compose(boneGlobal, binding.Offset);
            Hierarchy.SetGlobalTransform(binding.ControlKey, controlGlobal);
        }
    }
}
