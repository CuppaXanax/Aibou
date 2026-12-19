namespace Aibou.Rendering.RenderGraph;

/// <summary>Specifies how often a pass executes when a frame contains screen views.</summary>
public enum RenderPassScope : byte
{
    /// <summary>Executes once for each enabled screen view.</summary>
    PerView = 0,
    /// <summary>Executes once before screen views, against shared resources.</summary>
    BeforeViews = 1,
    /// <summary>Executes once after screen views, against the real back buffer.</summary>
    AfterViews = 2
}
