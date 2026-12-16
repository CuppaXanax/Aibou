namespace Aibou.Cinematics.Movie;

/// <summary>Output paths and completion counts for one named camera/pass job.</summary>
public sealed record MovieOutputResult
{
    /// <summary>Creates a summary for one output job.</summary>
    public MovieOutputResult(string outputName, string cameraName, string renderPassName, IReadOnlyList<string> framePaths, long renderedFrames, long resumedFrames)
    {
        OutputName = outputName;
        CameraName = cameraName;
        RenderPassName = renderPassName;
        FramePaths = framePaths;
        RenderedFrames = renderedFrames;
        ResumedFrames = resumedFrames;
    }

    /// <summary>Name of the output job.</summary>
    public string OutputName { get; }
    /// <summary>Camera capability identifier.</summary>
    public string CameraName { get; }
    /// <summary>Render-pass capability identifier.</summary>
    public string RenderPassName { get; }
    /// <summary>Image paths produced by this job.</summary>
    public IReadOnlyList<string> FramePaths { get; }
    /// <summary>Frames rendered during this export.</summary>
    public long RenderedFrames { get; }
    /// <summary>Frames resumed from a prior manifest.</summary>
    public long ResumedFrames { get; }
}
