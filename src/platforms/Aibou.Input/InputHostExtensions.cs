using Aibou.Core.Hosting;

namespace Aibou.Input;

/// <summary>
/// Provides host builder registration helpers for the platform-neutral input action subsystem.
/// </summary>
public static class InputHostExtensions
{
    /// <summary>
    /// Registers an <see cref="InputManager"/> instance as both <see cref="IInputManager"/> and <see cref="InputManager"/> services.
    /// </summary>
    public static AibouHostBuilder AddInput(this AibouHostBuilder builder, Action<InputManager>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var manager = new InputManager();
        configure?.Invoke(manager);
        builder.AddSingleton<IInputManager>(manager);
        builder.AddSingleton(manager);
        return builder;
    }
}
