using System.Numerics;

namespace Aibou.Cinematics.Animation;

/// <summary>Explicit typed capture/apply accessors for a sequence property.</summary>
public sealed class SequenceValueBinding
{
    private readonly Func<float>? _captureFloat;
    private readonly Action<float>? _applyFloat;
    private readonly Func<Vector2>? _captureVector2;
    private readonly Action<Vector2>? _applyVector2;
    private readonly Func<Vector3>? _captureVector3;
    private readonly Action<Vector3>? _applyVector3;
    private readonly Func<Vector4>? _captureVector4;
    private readonly Action<Vector4>? _applyVector4;
    private readonly Func<Quaternion>? _captureQuaternion;
    private readonly Action<Quaternion>? _applyQuaternion;

    /// <summary>Creates a scalar property binding.</summary>
    public SequenceValueBinding(string name, Func<float> capture, Action<float> apply)
    {
        Name = ValidateName(name);
        _captureFloat = capture ?? throw new ArgumentNullException(nameof(capture));
        _applyFloat = apply ?? throw new ArgumentNullException(nameof(apply));
        ValueType = SequenceTrackValueType.Float;
    }

    /// <summary>Creates a Vector2 property binding.</summary>
    public SequenceValueBinding(string name, Func<Vector2> capture, Action<Vector2> apply)
    {
        Name = ValidateName(name);
        _captureVector2 = capture ?? throw new ArgumentNullException(nameof(capture));
        _applyVector2 = apply ?? throw new ArgumentNullException(nameof(apply));
        ValueType = SequenceTrackValueType.Vector2;
    }

    /// <summary>Creates a Vector3 property binding.</summary>
    public SequenceValueBinding(string name, Func<Vector3> capture, Action<Vector3> apply)
    {
        Name = ValidateName(name);
        _captureVector3 = capture ?? throw new ArgumentNullException(nameof(capture));
        _applyVector3 = apply ?? throw new ArgumentNullException(nameof(apply));
        ValueType = SequenceTrackValueType.Vector3;
    }

    /// <summary>Creates a Vector4 property binding.</summary>
    public SequenceValueBinding(string name, Func<Vector4> capture, Action<Vector4> apply)
    {
        Name = ValidateName(name);
        _captureVector4 = capture ?? throw new ArgumentNullException(nameof(capture));
        _applyVector4 = apply ?? throw new ArgumentNullException(nameof(apply));
        ValueType = SequenceTrackValueType.Vector4;
    }

    /// <summary>Creates a quaternion property binding.</summary>
    public SequenceValueBinding(string name, Func<Quaternion> capture, Action<Quaternion> apply)
    {
        Name = ValidateName(name);
        _captureQuaternion = capture ?? throw new ArgumentNullException(nameof(capture));
        _applyQuaternion = apply ?? throw new ArgumentNullException(nameof(apply));
        ValueType = SequenceTrackValueType.Quaternion;
    }

    /// <summary>Gets the target property name.</summary>
    public string Name { get; }

    /// <summary>Gets the property's value type.</summary>
    public SequenceTrackValueType ValueType { get; }

    internal SequenceValue Capture() => ValueType switch
    {
        SequenceTrackValueType.Float => SequenceValue.From(_captureFloat!()),
        SequenceTrackValueType.Vector2 => SequenceValue.From(_captureVector2!()),
        SequenceTrackValueType.Vector3 => SequenceValue.From(_captureVector3!()),
        SequenceTrackValueType.Vector4 => SequenceValue.From(_captureVector4!()),
        SequenceTrackValueType.Quaternion => SequenceValue.From(_captureQuaternion!()),
        _ => throw new InvalidOperationException("Unknown sequence binding type.")
    };

    internal void Apply(SequenceValue value)
    {
        if (value.Type != ValueType)
        {
            throw new InvalidOperationException($"Binding '{Name}' received a value of the wrong type.");
        }

        switch (ValueType)
        {
            case SequenceTrackValueType.Float:
                _applyFloat!(value.Float);
                break;
            case SequenceTrackValueType.Vector2:
                _applyVector2!(value.Vector2);
                break;
            case SequenceTrackValueType.Vector3:
                _applyVector3!(value.Vector3);
                break;
            case SequenceTrackValueType.Vector4:
                _applyVector4!(value.Vector4);
                break;
            case SequenceTrackValueType.Quaternion:
                _applyQuaternion!(value.Quaternion);
                break;
        }
    }

    internal static SequenceValueBinding From(SequenceFloatBinding binding) =>
        new(binding.Name, binding.Capture, binding.Apply);

    private static string ValidateName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name;
    }
}
