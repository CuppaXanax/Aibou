using System.Numerics;
using Aibou.Input;
using Aibou.Platform;
using R3;

namespace Aibou.UI;

/// <summary>
/// Manages keyboard and gamepad focus traversal, directional navigation, confirm activation, and accessible focus notifications.
/// </summary>
public sealed class UiFocusManager : IDisposable
{
    private readonly Subject<UiElement?> _focusChanged = new();
    private readonly List<UiElement> _focusables = [];
    private UiElement? _root;

    /// <summary>Gets the element that currently holds focus, or <see langword="null"/> if no element is focused.</summary>
    public UiElement? FocusedElement { get; private set; }

    /// <summary>Gets a reactive stream emitted whenever <see cref="FocusedElement"/> changes.</summary>
    public Observable<UiElement?> FocusChanged => _focusChanged;

    /// <summary>
    /// Sets focus to <paramref name="element"/> (or clears focus when <see langword="null"/>) and emits on <see cref="FocusChanged"/>.
    /// </summary>
    /// <param name="element">The focusable element to focus, or <see langword="null"/> to clear focus.</param>
    public void SetFocus(UiElement? element)
    {
        if (element is not null && (!element.Focusable || !IsEligible(element)))
        {
            return;
        }

        if (ReferenceEquals(FocusedElement, element))
        {
            return;
        }

        if (FocusedElement is not null)
        {
            FocusedElement.IsFocused = false;
        }

        FocusedElement = element;

        if (FocusedElement is not null)
        {
            FocusedElement.IsFocused = true;
        }

        _focusChanged.OnNext(FocusedElement);
    }

    /// <summary>
    /// Advances focus to the next visible focusable element in depth-first order (wrapping around).
    /// </summary>
    /// <param name="root">The root element of the UI tree.</param>
    /// <returns>The newly focused element, or <see langword="null"/> if none are focusable.</returns>
    public UiElement? FocusNext(UiElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        UseRoot(root);
        CollectFocusables(root);
        if (_focusables.Count == 0)
        {
            SetFocus(null);
            return null;
        }

        int currentIndex = FocusedElement is not null ? _focusables.IndexOf(FocusedElement) : -1;
        int nextIndex = (currentIndex + 1) % _focusables.Count;
        SetFocus(_focusables[nextIndex]);
        return FocusedElement;
    }

    /// <summary>
    /// Moves focus to the previous visible focusable element in depth-first order (wrapping around).
    /// </summary>
    /// <param name="root">The root element of the UI tree.</param>
    /// <returns>The newly focused element, or <see langword="null"/> if none are focusable.</returns>
    public UiElement? FocusPrevious(UiElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        UseRoot(root);
        CollectFocusables(root);
        if (_focusables.Count == 0)
        {
            SetFocus(null);
            return null;
        }

        int currentIndex = FocusedElement is not null ? _focusables.IndexOf(FocusedElement) : 0;
        int prevIndex = currentIndex <= 0 ? _focusables.Count - 1 : currentIndex - 1;
        SetFocus(_focusables[prevIndex]);
        return FocusedElement;
    }

    /// <summary>
    /// Moves focus to the nearest focusable element in the specified 2D direction based on layout rectangle centers.
    /// </summary>
    /// <param name="root">The root element of the UI tree.</param>
    /// <param name="dx">Horizontal direction component (positive right).</param>
    /// <param name="dy">Vertical direction component (positive down).</param>
    /// <returns>The newly focused element, or the current focused element if no candidate exists in that direction.</returns>
    public UiElement? FocusDirection(UiElement root, float dx, float dy)
    {
        ArgumentNullException.ThrowIfNull(root);
        UseRoot(root);
        float lenSq = (dx * dx) + (dy * dy);
        if (lenSq < 1e-6f)
        {
            return FocusedElement;
        }

        CollectFocusables(root);
        if (_focusables.Count == 0)
        {
            SetFocus(null);
            return null;
        }

        if (FocusedElement is null || !_focusables.Contains(FocusedElement))
        {
            SetFocus(_focusables[0]);
            return FocusedElement;
        }

        float invLen = 1f / MathF.Sqrt(lenSq);
        float dirX = dx * invLen;
        float dirY = dy * invLen;

        UiRect currentRect = FocusedElement.LayoutRect;
        float originX = currentRect.X + (currentRect.Width * 0.5f);
        float originY = currentRect.Y + (currentRect.Height * 0.5f);

        UiElement? best = null;
        float bestScore = float.PositiveInfinity;

        for (int i = 0; i < _focusables.Count; i++)
        {
            UiElement candidate = _focusables[i];
            if (ReferenceEquals(candidate, FocusedElement))
            {
                continue;
            }

            UiRect rect = candidate.LayoutRect;
            float cx = rect.X + (rect.Width * 0.5f);
            float cy = rect.Y + (rect.Height * 0.5f);
            float vx = cx - originX;
            float vy = cy - originY;
            float forward = (vx * dirX) + (vy * dirY);
            if (forward <= 0.5f)
            {
                continue;
            }

            float perp = MathF.Abs((vx * -dirY) + (vy * dirX));
            float score = forward + (perp * 2f);
            if (score < bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        if (best is not null)
        {
            SetFocus(best);
        }

        return FocusedElement;
    }

    /// <summary>
    /// Activates the currently focused element (for example, invoking <see cref="UiButton.Click"/>).
    /// </summary>
    /// <returns><see langword="true"/> if an element was activated; otherwise <see langword="false"/>.</returns>
    public bool ActivateFocused()
    {
        if (FocusedElement is not null && !IsEligible(FocusedElement))
        {
            SetFocus(null);
            return false;
        }

        if (FocusedElement is UiButton button)
        {
            button.Click();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Processes raw keyboard navigation (Tab, Shift+Tab, arrow keys) and confirmation (Enter/Space) from <paramref name="input"/>.
    /// </summary>
    /// <param name="root">The root element of the UI tree.</param>
    /// <param name="input">The per-frame platform input state.</param>
    public void ProcessInput(UiElement root, IInputState input)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(input);
        UseRoot(root);

        if (input.WasKeyPressed(KeyCode.Tab))
        {
            if (input.IsKeyDown(KeyCode.Shift))
            {
                FocusPrevious(root);
            }
            else
            {
                FocusNext(root);
            }
        }
        else if (input.WasKeyPressed(KeyCode.Right))
        {
            FocusDirection(root, 1f, 0f);
        }
        else if (input.WasKeyPressed(KeyCode.Left))
        {
            FocusDirection(root, -1f, 0f);
        }
        else if (input.WasKeyPressed(KeyCode.Down))
        {
            FocusDirection(root, 0f, 1f);
        }
        else if (input.WasKeyPressed(KeyCode.Up))
        {
            FocusDirection(root, 0f, -1f);
        }

        if (input.WasKeyPressed(KeyCode.Enter) || input.WasKeyPressed(KeyCode.Space))
        {
            ActivateFocused();
        }
    }

    /// <summary>
    /// Processes high-level <see cref="IInputManager"/> navigation and confirm actions (supporting keyboard and gamepad bindings).
    /// </summary>
    /// <param name="root">The root element of the UI tree.</param>
    /// <param name="inputManager">The active input manager.</param>
    /// <param name="confirmAction">Optional confirm/submit button action.</param>
    /// <param name="nextAction">Optional focus-next button action.</param>
    /// <param name="previousAction">Optional focus-previous button action.</param>
    /// <param name="navigateAction">Optional 2D directional navigation axis action.</param>
    public void ProcessActions(
        UiElement root,
        IInputManager inputManager,
        InputActionId? confirmAction = null,
        InputActionId? nextAction = null,
        InputActionId? previousAction = null,
        InputActionId? navigateAction = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(inputManager);
        UseRoot(root);

        if (nextAction is { IsValid: true } next && inputManager.WasPressed(next))
        {
            FocusNext(root);
        }
        else if (previousAction is { IsValid: true } prev && inputManager.WasPressed(prev))
        {
            FocusPrevious(root);
        }
        else if (navigateAction is { IsValid: true } nav)
        {
            Vector2 dir = inputManager.GetAxis2D(nav);
            if (dir.LengthSquared() >= 0.25f)
            {
                FocusDirection(root, dir.X, dir.Y);
            }
        }

        if (confirmAction is { IsValid: true } confirm && inputManager.WasPressed(confirm))
        {
            ActivateFocused();
        }
    }

    /// <summary>
    /// Disposes the underlying focus-changed reactive subject.
    /// </summary>
    public void Dispose() => _focusChanged.Dispose();

    internal void ReconcileFocus(UiElement root)
    {
        UseRoot(root);
        if (FocusedElement is null)
        {
            return;
        }

        CollectFocusables(root);
        if (!_focusables.Contains(FocusedElement))
        {
            SetFocus(null);
        }
    }

    internal void SetRoot(UiElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        UseRoot(root);
    }

    private void UseRoot(UiElement root)
    {
        if (!ReferenceEquals(_root, root))
        {
            _root = root;
        }

        if (FocusedElement is not null && !IsEligible(FocusedElement))
        {
            SetFocus(null);
        }
    }

    private void CollectFocusables(UiElement root)
    {
        _focusables.Clear();
        CollectRecursive(root);
    }

    private void CollectRecursive(UiElement element)
    {
        if (!element.Visible || !element.Enabled)
        {
            return;
        }

        if (element.Focusable && element.Enabled)
        {
            _focusables.Add(element);
        }

        List<UiElement> children = element.InternalChildren;
        for (int i = 0; i < children.Count; i++)
        {
            CollectRecursive(children[i]);
        }
    }

    private bool IsEligible(UiElement element)
    {
        UiElement? current = element;
        while (current is not null)
        {
            if (!current.Visible || !current.Enabled)
            {
                return false;
            }

            if (ReferenceEquals(current, _root))
            {
                return true;
            }

            current = current.Parent;
        }

        return _root is null;
    }
}
