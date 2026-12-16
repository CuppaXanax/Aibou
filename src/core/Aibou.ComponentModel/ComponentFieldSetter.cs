namespace Aibou.ComponentModel;

/// <summary>Updates a bound field in a component.</summary>
public delegate void ComponentFieldSetter<T>(ref T component, object? value);
