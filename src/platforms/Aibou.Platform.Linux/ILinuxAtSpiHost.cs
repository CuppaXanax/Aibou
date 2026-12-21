using Aibou.Platform;

namespace Aibou.Platform.Linux;

internal interface ILinuxAtSpiHost : IDisposable
{
    bool TryAttach(
        AccessibilityTreeSnapshot tree,
        Func<AccessibilityActionRequest, bool> actionHandler,
        Func<AccessibilityTextEditEvent, bool> textEditHandler);
    bool UpdateTree(AccessibilityTreeSnapshot tree);
    bool Announce(AccessibilityAnnouncement announcement);
    void SetTextInputSnapshot(AccessibilityTextInputSnapshot? snapshot);
    void Detach();
    void Pump();
}
