namespace Aibou.Platform;

/// <summary>
/// Optional platform capability for exchanging retained accessibility trees and native text-edit events.
/// Platform implementations must release supplied callbacks when detached.
/// </summary>
public interface IPlatformAccessibilityTransport
{
    /// <summary>Attaches the current tree and native-to-UI callbacks. Returns false if attachment fails.</summary>
    bool Attach(
        AccessibilityTreeSnapshot tree,
        Func<AccessibilityActionRequest, bool> actionHandler,
        Func<AccessibilityTextEditEvent, bool> textEditHandler);

    /// <summary>Publishes a replacement tree. Returns false when the native host cannot accept it.</summary>
    bool UpdateTree(AccessibilityTreeSnapshot tree);

    /// <summary>Publishes an announcement. Returns false when unavailable.</summary>
    bool Announce(AccessibilityAnnouncement announcement);

    /// <summary>Starts an editable-text session. A false result must leave no active session.</summary>
    bool BeginTextInput(AccessibilityTextInputSnapshot snapshot);

    /// <summary>Updates the active editable-text session.</summary>
    bool UpdateTextInput(AccessibilityTextInputSnapshot snapshot);

    /// <summary>Ends the active editable-text session.</summary>
    void EndTextInput(Guid stableId);

    /// <summary>Detaches the transport and releases callbacks supplied to <see cref="Attach"/>.</summary>
    void Detach();
}
