namespace Aibou.Platform;

/// <summary>Provides optional drag-and-drop support without coupling the input-state contract to data transfer.</summary>
public interface IDropTargetHost
{
    /// <summary>Gets or sets the drop target attached to this host.</summary>
    IDropTarget? DropTarget { get; set; }
}
