namespace Aibou.ComponentModel;

/// <summary>Invokes a generated console command with already-tokenized arguments.</summary>
public sealed class GeneratedConsoleCommand
{
    private readonly GeneratedConsoleCommandInvoker _invoke;

    /// <summary>Initializes a generated console command.</summary>
    public GeneratedConsoleCommand(string name, string declaringTypeName, string methodName, int parameterCount, GeneratedConsoleCommandInvoker invoke)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        DeclaringTypeName = declaringTypeName ?? throw new ArgumentNullException(nameof(declaringTypeName));
        MethodName = methodName ?? throw new ArgumentNullException(nameof(methodName));
        ArgumentNullException.ThrowIfNull(invoke);
        ArgumentOutOfRangeException.ThrowIfNegative(parameterCount);
        ParameterCount = parameterCount;
        _invoke = invoke;
    }

    /// <summary>Gets the command name.</summary>
    public string Name { get; }
    /// <summary>Gets the declaring type name.</summary>
    public string DeclaringTypeName { get; }
    /// <summary>Gets the source method name.</summary>
    public string MethodName { get; }
    /// <summary>Gets the required argument count.</summary>
    public int ParameterCount { get; }
    /// <summary>Invokes the command, validating its argument count before dispatch.</summary>
    public void Invoke(ReadOnlySpan<string> arguments)
    {
        if (arguments.Length != ParameterCount)
        {
            throw new ArgumentException($"Command '{Name}' expects {ParameterCount} arguments, received {arguments.Length}.", nameof(arguments));
        }

        _invoke(arguments);
    }
}
