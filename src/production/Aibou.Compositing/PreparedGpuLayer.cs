using Aibou.Drawing.Gpu;

namespace Aibou.Compositing;

/// <summary>A reusable uploaded GPU layer that snapshots filtered pixels and transform metadata.</summary>
public sealed class PreparedGpuLayer : IDisposable
{
    private readonly object _gate = new();
    private readonly GpuDrawingDevice _owner;
    private readonly GpuDrawingImage _image;
    private int _activeUses;
    private bool _disposeRequested;
    private bool _released;

    internal PreparedGpuLayer(
        GpuDrawingDevice owner,
        GpuDrawingImage image,
        int width,
        int height,
        System.Numerics.Matrix3x2 transform,
        CompositingBlendMode blendMode)
    {
        _owner = owner;
        _image = image;
        Width = width;
        Height = height;
        Transform = transform;
        BlendMode = blendMode;
    }

    /// <summary>Source width in pixels.</summary>
    public int Width { get; }
    /// <summary>Source height in pixels.</summary>
    public int Height { get; }
    /// <summary>Source-to-output transform.</summary>
    public System.Numerics.Matrix3x2 Transform { get; }
    /// <summary>Prepared blend operation.</summary>
    public CompositingBlendMode BlendMode { get; }

    internal GpuDrawingDevice Owner => _owner;
    internal GpuDrawingImage Image => _image;

    internal void AcquireUse()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposeRequested || _released, this);
            _activeUses++;
        }
    }

    internal void ReleaseUse()
    {
        bool release = false;
        lock (_gate)
        {
            _activeUses--;
            if (_activeUses == 0 && _disposeRequested && !_released)
            {
                _released = true;
                release = true;
            }
        }

        if (release)
        {
            _image.Dispose();
        }
    }

    /// <summary>Releases the image through the owning RHI; destruction is deferred by the RHI through its last-use fence.</summary>
    public void Dispose()
    {
        bool release = false;
        lock (_gate)
        {
            if (_disposeRequested)
            {
                return;
            }

            _disposeRequested = true;
            if (_activeUses == 0)
            {
                _released = true;
                release = true;
            }
        }

        if (release)
        {
            _image.Dispose();
        }
    }
}
