# UI accessibility transport

`Aibou.Platform` defines the optional `IPlatformAccessibilityTransport` capability independently of
`IPlatformSubsystem`. Native or embedding hosts can implement the transport without taking a dependency
on `Aibou.UI`. No platform backend has to implement it; hosts that do not provide one continue to use
the managed UI accessibility APIs.

Call `uiHost.BindPlatform(platform, accessibilitySettings)` with an `IPlatformSubsystem` and
the `Aibou.Core.Accessibility.AccessibilitySettings` used by your app. This connects the platform
clipboard and available transport, applies text scaling and high contrast, and updates motion and
color preferences. Multiply nonessential animation deltas by `accessibilitySettings.EffectiveMotionScale`.
Call `UnbindPlatform()` to disconnect. For a custom transport without platform preferences, use
`UiSurfaceHost.ConnectAccessibilityTransport(transport)`. The UI
adapter publishes a versioned retained hierarchy (`AccessibilityTreeSnapshot`) with stable node
identities, bounds, resolved flow direction, states, actions, and live-region announcements. Action requests carry the version
they came from and are rejected if the node or tree is stale, unavailable, or no longer supports that
action. The bridge is detached automatically when replaced or when its `UiSurfaceHost` is disposed.

`UiTextBox` provides editable text, focus and set-value actions, UTF-16 selection offsets, composition
state, and caret bounds. When a text box receives focus, the transport starts a text-input session;
changes made by native text services are sent to the supplied text-edit callback and reflected back
through subsequent tree and session snapshots. Read-only text boxes do not start a session. `Update`
and `Commit` events carry replacement text; `Selection` and `CancelComposition` events preserve the
current text. Selection and composition ranges are clamped to valid UTF-16 scalar boundaries. The
transport must release both callbacks on `Detach`.
`PlatformAccessibilityBridge.Announce` is also available for explicit messages.

`UiTextInput` builds on `UiTextBox` for keyboard and committed surface-text editing; `UiSelectableText`
supports read-only selection. `UiSurfaceHost` routes pointer capture, key, and text events to the
focused control, paints selection, caret, and IME preedit feedback, and ignores local edits while a
native text-input session is active. Set `UiSurfaceHost.Clipboard` to an `IClipboard` to enable
asynchronous Ctrl+C/Ctrl+X/Ctrl+V; paste and cut results are discarded if focus or text changed while
the clipboard request was pending. A custom `TextShaper` and per-element `FontFace`/`FontSize` retain
glyph-run caret, selection, and hit-test geometry for proportional text. The default software
`GlyphRunRasterizer` paints the retained glyph outlines and applies selection foreground clips from
that same run; it also mirrors run geometry for right-to-left flow. Hosts can supply another
`IUiGlyphRunRasterizer` without adding a UI backend dependency. The scaled bitmap font remains the
fallback when shaping or glyph outlines are unavailable.

Ctrl+F opens the in-surface find bar. Type a query through surface text input, use Enter/Shift+Enter
or Down/Up to move between highlighted matches, and Escape to close it.

The transport is an integration boundary, not a platform accessibility implementation: each native
host remains responsible for mapping snapshots and requests to its screen-reader, accessibility-tree,
or text-input APIs.
