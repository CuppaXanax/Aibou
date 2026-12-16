namespace Aibou.Rendering;

/// <summary>Controls whether meshes missing from the GPU cache upload immediately during drawing.</summary>
public enum MeshFirstUsePolicy
{
    /// <summary>Upload a mesh on its first draw if it is not already resident.</summary>
    Immediate,

    /// <summary>Draw only after the renderer's queued content-upload drain has uploaded the mesh.</summary>
    QueuedOnly
}
