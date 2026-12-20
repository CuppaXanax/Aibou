namespace Aibou.UI;

/// <summary>A snapshot of one visible node in a retained UI accessibility tree.</summary>
public sealed class UiSemanticNode
{
    internal UiSemanticNode(
        UiElement element,
        string id,
        UiAccessibleRole role,
        string label,
        string value,
        UiAccessibleState states,
        UiAccessibleAction actions,
        UiRect bounds,
        UiSemanticNode[] children)
    {
        Element = element;
        Id = id;
        Role = role;
        Label = label;
        Value = value;
        States = states;
        Actions = actions;
        Bounds = bounds;
        Children = Array.AsReadOnly(children);
    }

    /// <summary>Gets the retained UI element represented by this node.</summary>
    public UiElement Element { get; }

    /// <summary>Gets the application-defined element identifier, if any.</summary>
    public string Id { get; }

    /// <summary>Gets the semantic role of this node.</summary>
    public UiAccessibleRole Role { get; }

    /// <summary>Gets the label announced for this node.</summary>
    public string Label { get; }

    /// <summary>Gets the current accessible value.</summary>
    public string Value { get; }

    /// <summary>Gets the current states of this node.</summary>
    public UiAccessibleState States { get; }

    /// <summary>Gets the actions supported by this node.</summary>
    public UiAccessibleAction Actions { get; }

    /// <summary>Gets the node's resolved bounds in surface coordinates.</summary>
    public UiRect Bounds { get; }

    /// <summary>Gets the ordered visible semantic children of this node.</summary>
    public IReadOnlyList<UiSemanticNode> Children { get; }
}
