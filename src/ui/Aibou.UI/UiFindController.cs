namespace Aibou.UI;

internal sealed class UiFindController(UiElement root)
{
    private readonly List<UiText> _textElements = [];

    public bool IsOpen { get; private set; }
    public string Query { get; private set; } = string.Empty;
    public UiText? MatchElement { get; private set; }
    public int MatchStart { get; private set; } = -1;

    public void Open()
    {
        if (IsOpen)
        {
            return;
        }

        IsOpen = true;
        Query = string.Empty;
        MatchElement = null;
        MatchStart = -1;
        root.MarkVisualDirty();
    }

    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        IsOpen = false;
        Query = string.Empty;
        MatchElement = null;
        MatchStart = -1;
        root.MarkVisualDirty();
    }

    public void Append(string text)
    {
        string normalized = text.Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);
        if (normalized.Length == 0)
        {
            return;
        }

        Query += normalized;
        MatchElement = null;
        MatchStart = -1;
        _ = FindNext();
        root.MarkVisualDirty();
    }

    public void RemoveLastTextElement()
    {
        if (Query.Length == 0)
        {
            return;
        }

        int previous = 0;
        int cursor = 0;
        while (cursor < Query.Length)
        {
            previous = cursor;
            cursor += System.Globalization.StringInfo.GetNextTextElementLength(Query, cursor);
        }

        Query = Query[..previous];
        MatchElement = null;
        MatchStart = -1;
        _ = FindNext();
        root.MarkVisualDirty();
    }

    public bool FindNext(bool reverse = false)
    {
        if (string.IsNullOrEmpty(Query))
        {
            ClearMatch();
            return false;
        }

        _textElements.Clear();
        CollectTextElements(root, _textElements);
        if (_textElements.Count == 0)
        {
            ClearMatch();
            return false;
        }

        int currentElementIndex = MatchElement is null ? -1 : _textElements.IndexOf(MatchElement);
        int count = _textElements.Count;
        int startOffset = currentElementIndex < 0
            ? (reverse ? count - 1 : 0)
            : currentElementIndex;
        int searchSteps = count + (currentElementIndex >= 0 ? 1 : 0);
        for (int step = 0; step < searchSteps; step++)
        {
            int elementIndex = (startOffset + (reverse ? -step : step) + count) % count;
            UiText element = _textElements[elementIndex];
            int from = reverse ? element.Text.Length - 1 : 0;
            if (ReferenceEquals(element, MatchElement))
            {
                from = step == 0
                    ? (reverse ? MatchStart + Query.Length - 2 : MatchStart + Query.Length)
                    : (reverse ? element.Text.Length - 1 : 0);
            }

            int found = reverse
                ? (from < 0 || element.Text.Length == 0
                    ? -1
                    : element.Text.LastIndexOf(Query, Math.Min(from, element.Text.Length - 1), StringComparison.OrdinalIgnoreCase))
                : element.Text.IndexOf(Query, Math.Clamp(from, 0, element.Text.Length), StringComparison.OrdinalIgnoreCase);
            if (found >= 0)
            {
                MatchElement = element;
                MatchStart = found;
                root.MarkVisualDirty();
                return true;
            }
        }

        ClearMatch();
        return false;
    }

    public bool IsCurrentMatchValid(UiText text) =>
        ReferenceEquals(text, MatchElement) &&
        MatchStart >= 0 && MatchStart + Query.Length <= text.Text.Length &&
        string.Compare(text.Text, MatchStart, Query, 0, Query.Length, StringComparison.OrdinalIgnoreCase) == 0;

    private void ClearMatch()
    {
        MatchElement = null;
        MatchStart = -1;
        root.MarkVisualDirty();
    }

    private static void CollectTextElements(UiElement element, List<UiText> result)
    {
        if (!element.Visible)
        {
            return;
        }

        if (element is UiText text)
        {
            result.Add(text);
        }

        List<UiElement> children = element.InternalChildren;
        for (int i = 0; i < children.Count; i++)
        {
            CollectTextElements(children[i], result);
        }
    }
}
