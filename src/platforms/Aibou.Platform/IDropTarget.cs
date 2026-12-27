using System.Numerics;

namespace Aibou.Platform;

/// <summary>Receives drag-and-drop offers on a window.</summary>
public interface IDropTarget
{
    /// <summary>Called when a drag enters the target and returns the accepted operation.</summary>
    DropEffect OnDragEnter(Vector2 position, IDataOffer offer);
    /// <summary>Called while a drag is over the target and returns the accepted operation.</summary>
    DropEffect OnDragOver(Vector2 position, IDataOffer offer);
    /// <summary>Called when a drag leaves the target.</summary>
    void OnDragLeave();
    /// <summary>Called when an accepted offer is dropped.</summary>
    void OnDrop(Vector2 position, IDataOffer offer);
}
