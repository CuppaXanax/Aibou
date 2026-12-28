using Aibou.Platform;

namespace Aibou.Platform.Web;

internal static class PlatformCursorCss
{
    internal static string ToCssValue(PlatformCursor cursor) => cursor switch
    {
        PlatformCursor.Pointer => "pointer",
        PlatformCursor.Text => "text",
        PlatformCursor.Grab => "grab",
        PlatformCursor.Grabbing => "grabbing",
        PlatformCursor.Crosshair => "crosshair",
        PlatformCursor.Wait => "wait",
        PlatformCursor.None => "none",
        _ => "default"
    };
}
