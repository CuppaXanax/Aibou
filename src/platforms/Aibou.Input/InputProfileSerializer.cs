using System.Text.Json;

namespace Aibou.Input;

/// <summary>
/// Exports and imports <see cref="InputManager"/> player keybinding profiles as reflection-free, Native AOT JSON.
/// </summary>
public static class InputProfileSerializer
{
    /// <summary>Exports all registered action bindings from <paramref name="manager"/> into a serializable profile document.</summary>
    public static InputProfileDocument ExportProfile(InputManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);

        var document = new InputProfileDocument();
        int count = manager.ActionCount;
        for (int i = 0; i < count; i++)
        {
            string actionName = manager.GetActionName(i);
            List<InputBinding> bindings = manager.GetMutableBindings(i);
            var records = new List<InputBindingRecord>(bindings.Count);
            for (int b = 0; b < bindings.Count; b++)
            {
                InputBinding binding = bindings[b];
                records.Add(InputBindingRecord.FromBinding(in binding));
            }

            document.Actions[actionName] = records;
        }

        return document;
    }

    /// <summary>Applies all matching action bindings from <paramref name="document"/> onto <paramref name="manager"/>.</summary>
    public static void ImportProfile(InputManager manager, InputProfileDocument document)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(document);

        if (document.Actions is null)
        {
            return;
        }

        foreach (KeyValuePair<string, List<InputBindingRecord>> pair in document.Actions)
        {
            if (!manager.TryGetActionId(pair.Key, out InputActionId id))
            {
                continue;
            }

            manager.ClearBindings(id);
            List<InputBindingRecord>? records = pair.Value;
            if (records is null)
            {
                continue;
            }

            for (int i = 0; i < records.Count; i++)
            {
                InputBindingRecord? record = records[i];
                if (record is not null)
                {
                    manager.AddBinding(id, record.ToBinding());
                }
            }
        }
    }

    /// <summary>Exports all registered action bindings from <paramref name="manager"/> as indented JSON.</summary>
    public static string ExportProfileJson(InputManager manager)
    {
        InputProfileDocument document = ExportProfile(manager);
        return JsonSerializer.Serialize(document, InputJsonContext.Default.InputProfileDocument);
    }

    /// <summary>Deserializes a JSON profile and applies matching action bindings onto <paramref name="manager"/>.</summary>
    public static void ImportProfileJson(InputManager manager, string json)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        InputProfileDocument? document = JsonSerializer.Deserialize(json, InputJsonContext.Default.InputProfileDocument);
        if (document is null)
        {
            throw new JsonException("Input profile JSON deserialized to null.");
        }

        ImportProfile(manager, document);
    }
}
