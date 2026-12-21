namespace Aibou.UI;

/// <summary>A snapshot of one visible node in a retained UI accessibility tree.</summary>
public sealed class UiSemanticsNode
{
    internal UiSemanticsNode(
        UiElement element,
        string id,
        UiAccessibleRole role,
        string label,
        string value,
        UiAccessibilityState states,
        UiAccessibilityAction actions,
        UiRect bounds,
        FlowDirection resolvedFlowDirection,
        int headingLevel,
        UiLivePoliteness livePoliteness,
        UiSemanticsNode[] children)
    {
        Element = element;
        Identity = element.SemanticIdentity;
        Id = id;
        Role = role;
        Label = label;
        Value = value;
        States = states;
        Actions = actions;
        Bounds = bounds;
        ResolvedFlowDirection = resolvedFlowDirection;
        HeadingLevel = headingLevel;
        LivePoliteness = livePoliteness;
        Children = Array.AsReadOnly(children);
    }

    /// <summary>Gets the retained UI element represented by this node.</summary>
    public UiElement Element { get; }

    /// <summary>Gets the stable element identity for native accessibility adapters.</summary>
    public Guid Identity { get; }

    /// <summary>Gets the application-defined element identifier, if any.</summary>
    public string Id { get; }

    /// <summary>Gets the semantic role of this node.</summary>
    public UiAccessibleRole Role { get; }

    /// <summary>Gets the heading level, or zero when no level is specified.</summary>
    public int HeadingLevel { get; }

    /// <summary>Gets the live-region announcement politeness.</summary>
    public UiLivePoliteness LivePoliteness { get; }

    /// <summary>Gets the label announced for this node.</summary>
    public string Label { get; }

    /// <summary>Gets the current accessible value.</summary>
    public string Value { get; }

    /// <summary>Gets the current states of this node.</summary>
    public UiAccessibilityState States { get; }

    /// <summary>Gets the actions supported by this node.</summary>
    public UiAccessibilityAction Actions { get; }

    /// <summary>Gets the node's resolved bounds in surface coordinates.</summary>
    public UiRect Bounds { get; }

    /// <summary>Gets the resolved direction inherited by this node during layout.</summary>
    public FlowDirection ResolvedFlowDirection { get; }

    /// <summary>Gets the ordered visible semantic children of this node.</summary>
    public IReadOnlyList<UiSemanticsNode> Children { get; }
}
