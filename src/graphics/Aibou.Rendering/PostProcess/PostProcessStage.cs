namespace Aibou.Rendering.PostProcess;

/// <summary>Specifies when a programmable post-process material runs.</summary>
public enum PostProcessStage
{
    /// <summary>Before temporal accumulation.</summary>
    BeforeTemporal = 0,
    /// <summary>Before built-in tone mapping.</summary>
    BeforeTonemapping = 1,
    /// <summary>After built-in tone mapping.</summary>
    AfterTonemapping = 2
}
