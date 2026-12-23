namespace Aibou.Rhi.Shaders.Graph;

/// <summary>Represents an invalid or out-of-bounds graph asset definition.</summary>
public sealed class ShaderGraphAssetException : Exception
{
    /// <summary>Creates a graph asset format exception.</summary>
    public ShaderGraphAssetException()
    {
        Code = string.Empty;
    }

    /// <summary>Creates a graph asset format exception with a message.</summary>
    public ShaderGraphAssetException(string message)
        : base(message)
    {
        Code = string.Empty;
    }

    /// <summary>Creates a graph asset format exception with a message and underlying cause.</summary>
    public ShaderGraphAssetException(string message, Exception innerException)
        : base(message, innerException)
    {
        Code = string.Empty;
    }

    /// <summary>Creates a graph asset format exception.</summary>
    public ShaderGraphAssetException(string code, string message)
        : base(message) => Code = code;

    /// <summary>Creates a graph asset format exception with an underlying cause.</summary>
    public ShaderGraphAssetException(string code, string message, Exception innerException)
        : base(message, innerException) => Code = code;

    /// <summary>Gets the stable diagnostic code.</summary>
    public string Code { get; }
}
