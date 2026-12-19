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

    /// <summary>Registers a configured <see cref="LocalInputUsers"/> singleton without updating it automatically.</summary>
    public static AibouHostBuilder AddLocalInputUsers(
        this AibouHostBuilder builder,
        Action<LocalInputUsersOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new LocalInputUsersOptions();
        configure?.Invoke(options);
        var users = new LocalInputUsers(options);
        builder.AddSingleton(users);
        return builder;
    }
}
