namespace Aibou.Cinematics.Animation;

/// <summary>Explicit strongly typed scalar property accessors for sequence evaluation.</summary>
public sealed class SequenceFloatBinding
{
    /// <summary>Creates a binding with a stable unique name and explicit capture/apply accessors.</summary>
    public SequenceFloatBinding(string name, Func<float> capture, Action<float> apply)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(apply);
        Name = name;
        Capture = capture;
        Apply = apply;
    }

    /// <summary>Gets the stable identifier authored by sequence clips.</summary>
    public string Name { get; }

    internal Func<float> Capture { get; }
    internal Action<float> Apply { get; }
}
