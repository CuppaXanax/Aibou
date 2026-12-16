namespace Aibou.ComponentModel;

/// <summary>Invokes a generated command using a span of tokenized arguments.</summary>
public delegate void GeneratedConsoleCommandInvoker(ReadOnlySpan<string> arguments);
