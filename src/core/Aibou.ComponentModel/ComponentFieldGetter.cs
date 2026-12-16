namespace Aibou.ComponentModel;

/// <summary>Reads a bound field from a component.</summary>
public delegate object? ComponentFieldGetter<T>(in T component);
