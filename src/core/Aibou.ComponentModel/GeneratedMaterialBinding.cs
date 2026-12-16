namespace Aibou.ComponentModel;

/// <summary>Reads or writes a material parameter through generated, reflection-free accessors.</summary>
public sealed class GeneratedMaterialBinding
{
    /// <summary>Initializes a generated material binding.</summary>
    public GeneratedMaterialBinding(
        string parameterName,
        string declaringTypeName,
        string memberName,
        GeneratedValueGetter getter,
        GeneratedValueSetter setter)
    {
        ParameterName = parameterName ?? throw new ArgumentNullException(nameof(parameterName));
        DeclaringTypeName = declaringTypeName ?? throw new ArgumentNullException(nameof(declaringTypeName));
        MemberName = memberName ?? throw new ArgumentNullException(nameof(memberName));
        Getter = getter ?? throw new ArgumentNullException(nameof(getter));
        Setter = setter ?? throw new ArgumentNullException(nameof(setter));
    }

    /// <summary>Gets the stable material parameter name.</summary>
    public string ParameterName { get; }
    /// <summary>Gets the declaring type name.</summary>
    public string DeclaringTypeName { get; }
    /// <summary>Gets the bound member name.</summary>
    public string MemberName { get; }
    /// <summary>Reads the parameter value from an instance.</summary>
    public GeneratedValueGetter Getter { get; }
    /// <summary>Updates the parameter value on an instance.</summary>
    public GeneratedValueSetter Setter { get; }
}
