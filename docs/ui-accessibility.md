# UI accessibility transport

`Aibou.Platform` defines the optional `IPlatformAccessibilityTransport` capability independently of
`IPlatformSubsystem`. Native or embedding hosts can implement the transport without taking a dependency
on `Aibou.UI`. No platform backend has to implement it; hosts that do not provide one continue to use
the managed UI accessibility APIs.

Connect a host to a transport with `UiSurfaceHost.ConnectAccessibilityTransport(transport)`. The UI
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

The transport is an integration boundary, not a platform accessibility implementation: each native
host remains responsible for mapping snapshots and requests to its screen-reader, accessibility-tree,
or text-input APIs.
