using Avalonia;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Aibou.Plugin.Avalonia;

/// <summary>
/// Minimal headless Avalonia application configured with Fluent styling for offscreen surface rasterization.
/// </summary>
internal sealed class AvaloniaHeadlessApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }
}
