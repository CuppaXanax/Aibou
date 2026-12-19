namespace Aibou.Core.Hosting;

/// <summary>Provides the result and an actionable correction for an invalid reserved run argument.</summary>
public sealed class AibouRunArgumentException : Exception
{
    /// <summary>Gets the argument that could not be parsed.</summary>
    public string Argument { get; }

    /// <summary>Initializes an exception for an invalid reserved run argument.</summary>
    public AibouRunArgumentException()
        : this("--aibou-*", "Invalid Aibou run argument.")
    {
    }

    /// <summary>Initializes an exception with a message for an invalid reserved run argument.</summary>
    public AibouRunArgumentException(string message)
        : this("--aibou-*", message)
    {
    }

    /// <summary>Initializes an exception with a message and inner exception.</summary>
    public AibouRunArgumentException(string message, Exception innerException)
        : base(message, innerException)
    {
        Argument = "--aibou-*";
    }

    /// <summary>Initializes an exception for an invalid reserved run argument.</summary>
    public AibouRunArgumentException(string argument, string message)
        : base(message)
    {
        Argument = argument;
    }
}
