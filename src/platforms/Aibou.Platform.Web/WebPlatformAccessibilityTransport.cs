using System.Globalization;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Text.Json;
using Aibou.Platform;

namespace Aibou.Platform.Web;

internal sealed class WebPlatformAccessibilityTransport : IPlatformAccessibilityTransport
{
    private readonly string _canvasElementId;
    private Func<AccessibilityActionRequest, bool>? _actionHandler;
    private Func<AccessibilityTextEditEvent, bool>? _textEditHandler;
    private Guid _activeTextInputId;
    private bool _isAttached;

    internal WebPlatformAccessibilityTransport(string canvasElementId) =>
        _canvasElementId = canvasElementId;

    public bool Attach(
        AccessibilityTreeSnapshot tree,
        Func<AccessibilityActionRequest, bool> actionHandler,
        Func<AccessibilityTextEditEvent, bool> textEditHandler)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(actionHandler);
        ArgumentNullException.ThrowIfNull(textEditHandler);
        if (_isAttached || !OperatingSystem.IsBrowser() ||
            !WebPlatformInterop.TryRegisterAccessibilityTransport(this))
        {
            return false;
        }

        _actionHandler = actionHandler;
        _textEditHandler = textEditHandler;
        try
        {
            _isAttached = WebPlatformInterop.AttachAccessibility(_canvasElementId, SerializeTree(tree));
            if (!_isAttached || !OperatingSystem.IsBrowser())
            {
                ClearCallbacks();
                WebPlatformInterop.UnregisterAccessibilityTransport(this);
            }

            return _isAttached;
        }
        catch (Exception exception) when (IsBrowserInteropFailure(exception))
        {
            ClearCallbacks();
            WebPlatformInterop.UnregisterAccessibilityTransport(this);
            return false;
        }
    }

    public bool UpdateTree(AccessibilityTreeSnapshot tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (!_isAttached || !OperatingSystem.IsBrowser())
        {
            return false;
        }

        try
        {
            return WebPlatformInterop.UpdateAccessibilityTree(_canvasElementId, SerializeTree(tree));
        }
        catch (Exception exception) when (IsBrowserInteropFailure(exception))
        {
            return false;
        }
    }

    public bool Announce(AccessibilityAnnouncement announcement)
    {
        if (!_isAttached || !OperatingSystem.IsBrowser())
        {
            return false;
        }

        try
        {
            return WebPlatformInterop.AnnounceAccessibility(
                _canvasElementId,
                SerializeAnnouncement(announcement));
        }
        catch (Exception exception) when (IsBrowserInteropFailure(exception))
        {
            return false;
        }
    }

    public bool BeginTextInput(AccessibilityTextInputSnapshot snapshot)
    {
        if (!_isAttached || !OperatingSystem.IsBrowser() || _activeTextInputId != Guid.Empty)
        {
            return false;
        }

        try
        {
            if (!WebPlatformInterop.BeginAccessibilityTextInput(
                    _canvasElementId,
                    SerializeTextInput(snapshot)))
            {
                return false;
            }

            _activeTextInputId = snapshot.StableId;
            return true;
        }
        catch (Exception exception) when (IsBrowserInteropFailure(exception))
        {
            return false;
        }
    }

    public bool UpdateTextInput(AccessibilityTextInputSnapshot snapshot)
    {
        if (!_isAttached || !OperatingSystem.IsBrowser() || snapshot.StableId != _activeTextInputId)
        {
            return false;
        }

        try
        {
            return WebPlatformInterop.UpdateAccessibilityTextInput(
                _canvasElementId,
                SerializeTextInput(snapshot));
        }
        catch (Exception exception) when (IsBrowserInteropFailure(exception))
        {
            return false;
        }
    }

    public void EndTextInput(Guid stableId)
    {
        if (_activeTextInputId != stableId)
        {
            return;
        }

        _activeTextInputId = Guid.Empty;
        if (_isAttached && OperatingSystem.IsBrowser())
        {
            try
            {
                WebPlatformInterop.EndAccessibilityTextInput(_canvasElementId, stableId.ToString());
            }
            catch (Exception exception) when (IsBrowserInteropFailure(exception))
            {
                System.Diagnostics.Debug.WriteLine($"Accessibility text-input teardown failed: {exception.Message}");
            }
        }
    }

    public void Detach()
    {
        if (!_isAttached && _actionHandler is null && _textEditHandler is null)
        {
            return;
        }

        _isAttached = false;
        _activeTextInputId = Guid.Empty;
        ClearCallbacks();
        if (!OperatingSystem.IsBrowser())
        {
            return;
        }

        WebPlatformInterop.UnregisterAccessibilityTransport(this);
        try
        {
            WebPlatformInterop.DetachAccessibility(_canvasElementId);
        }
        catch (Exception exception) when (IsBrowserInteropFailure(exception))
        {
            System.Diagnostics.Debug.WriteLine($"Accessibility DOM teardown failed: {exception.Message}");
        }
    }

    internal bool HandleAction(string json)
    {
        Func<AccessibilityActionRequest, bool>? handler = _actionHandler;
        if (!_isAttached || handler is null)
        {
            return false;
        }

        return TryParseActionRequest(json, out AccessibilityActionRequest request) && handler(request);
    }

    internal bool HandleTextEdit(string json)
    {
        Func<AccessibilityTextEditEvent, bool>? handler = _textEditHandler;
        if (!_isAttached || handler is null)
        {
            return false;
        }

        return TryParseTextEditEvent(json, out AccessibilityTextEditEvent edit) && handler(edit);
    }

    internal static bool TryParseActionRequest(string json, out AccessibilityActionRequest request)
    {
        request = default;
        if (json is null)
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !TryReadVersion(root, out ulong version) ||
                !TryReadGuid(root, "stableId", out Guid stableId) ||
                !TryReadInt32(root, "action", out int action))
            {
                return false;
            }

            string? value = null;
            if (root.TryGetProperty("value", out JsonElement valueElement))
            {
                if (valueElement.ValueKind == JsonValueKind.String)
                {
                    value = valueElement.GetString();
                }
                else if (valueElement.ValueKind != JsonValueKind.Null)
                {
                    return false;
                }
            }

            request = new AccessibilityActionRequest(version, stableId, (PlatformAccessibilityAction)action, value);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static bool TryParseTextEditEvent(string json, out AccessibilityTextEditEvent edit)
    {
        edit = default;
        if (json is null)
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !TryReadVersion(root, out ulong version) ||
                !TryReadGuid(root, "stableId", out Guid stableId) ||
                !TryReadString(root, "text", out string text) ||
                !TryReadInt32(root, "selectionStart", out int selectionStart) ||
                !TryReadInt32(root, "selectionLength", out int selectionLength) ||
                !TryReadString(root, "compositionText", out string compositionText) ||
                !TryReadInt32(root, "compositionStart", out int compositionStart) ||
                !TryReadInt32(root, "compositionLength", out int compositionLength) ||
                !TryReadInt32(root, "kind", out int kind))
            {
                return false;
            }

            edit = new AccessibilityTextEditEvent(
                version,
                stableId,
                text,
                selectionStart,
                selectionLength,
                compositionText,
                compositionStart,
                compositionLength,
                (AccessibilityTextEditKind)kind);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static string SerializeTree(AccessibilityTreeSnapshot tree)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("version", FormatVersion(tree.Version));
            writer.WritePropertyName("root");
            if (tree.Root is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                WriteNode(writer, tree.Root);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteNode(Utf8JsonWriter writer, AccessibilityNodeSnapshot node)
    {
        writer.WriteStartObject();
        writer.WriteString("stableId", node.StableId);
        writer.WriteString("id", node.Id);
        writer.WriteNumber("role", (int)node.Role);
        writer.WriteString("label", node.Label);
        writer.WriteString("value", node.Value);
        writer.WriteNumber("states", (int)node.States);
        writer.WriteNumber("actions", (int)node.Actions);
        writer.WritePropertyName("bounds");
        writer.WriteStartObject();
        writer.WriteNumber("x", node.Bounds.X);
        writer.WriteNumber("y", node.Bounds.Y);
        writer.WriteNumber("width", node.Bounds.Width);
        writer.WriteNumber("height", node.Bounds.Height);
        writer.WriteEndObject();
        writer.WriteNumber("headingLevel", node.HeadingLevel);
        writer.WriteNumber("politeness", (int)node.Politeness);
        writer.WriteNumber("flowDirection", (int)node.FlowDirection);
        writer.WritePropertyName("children");
        writer.WriteStartArray();
        for (int i = 0; i < node.Children.Count; i++)
        {
            WriteNode(writer, node.Children[i]);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static string SerializeAnnouncement(AccessibilityAnnouncement announcement)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("text", announcement.Text);
            writer.WriteNumber("politeness", (int)announcement.Politeness);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string SerializeTextInput(AccessibilityTextInputSnapshot snapshot)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("treeVersion", FormatVersion(snapshot.TreeVersion));
            writer.WriteString("stableId", snapshot.StableId);
            writer.WriteString("text", snapshot.Text);
            writer.WriteNumber("selectionStart", snapshot.SelectionStart);
            writer.WriteNumber("selectionLength", snapshot.SelectionLength);
            writer.WriteString("compositionText", snapshot.CompositionText);
            writer.WriteNumber("compositionStart", snapshot.CompositionStart);
            writer.WriteNumber("compositionLength", snapshot.CompositionLength);
            writer.WritePropertyName("caretBounds");
            writer.WriteStartObject();
            writer.WriteNumber("x", snapshot.CaretBounds.X);
            writer.WriteNumber("y", snapshot.CaretBounds.Y);
            writer.WriteNumber("width", snapshot.CaretBounds.Width);
            writer.WriteNumber("height", snapshot.CaretBounds.Height);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string FormatVersion(ulong version) => version.ToString(CultureInfo.InvariantCulture);

    private static bool TryReadVersion(JsonElement root, out ulong version)
    {
        version = 0;
        return root.TryGetProperty("treeVersion", out JsonElement versionElement) &&
            versionElement.ValueKind == JsonValueKind.String &&
            ulong.TryParse(versionElement.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out version);
    }

    private static bool TryReadGuid(JsonElement root, string name, out Guid value)
    {
        value = Guid.Empty;
        return root.TryGetProperty(name, out JsonElement element) &&
            element.ValueKind == JsonValueKind.String &&
            Guid.TryParse(element.GetString(), out value);
    }

    private static bool TryReadInt32(JsonElement root, string name, out int value)
    {
        value = 0;
        return root.TryGetProperty(name, out JsonElement element) &&
            element.ValueKind == JsonValueKind.Number &&
            element.TryGetInt32(out value);
    }

    private static bool TryReadString(JsonElement root, string name, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(name, out JsonElement element) ||
            element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString() ?? string.Empty;
        return true;
    }

    private void ClearCallbacks()
    {
        _actionHandler = null;
        _textEditHandler = null;
    }

    private static bool IsBrowserInteropFailure(Exception exception) =>
        exception is JSException or InvalidOperationException or PlatformNotSupportedException;
}
