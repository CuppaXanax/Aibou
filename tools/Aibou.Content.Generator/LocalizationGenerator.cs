using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Aibou.Content.Generator;

/// <summary>Generates culture-aware, strongly typed localized string accessors.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class LocalizationGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor InvalidLocale = new(
        "AIBOUCFG005", "Invalid localization configuration", "{0}", "Aibou.Content", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor LocaleCollision = new(
        "AIBOUCFG006", "Localization API collision", "{0}", "Aibou.Content", DiagnosticSeverity.Error, true);

    private static readonly string[] PluralCategories = ["zero", "one", "two", "few", "many", "other"];
    private static readonly HashSet<string> ReservedPlaceholderNames = new(StringComparer.Ordinal)
    {
        "culture", "localization", "pattern", "category", "catalogCulture", "id", "value", "fallbackValue", "result",
        "countBuffer", "countLength", "length", "destination", "state", "output", "i",
        "charsWritten", "requiredLength"
    };

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        Configuration.Register(context, ".aibou-locale.json", Emit);

    private sealed class Message(string path, Dictionary<string, string> forms, string[] arguments)
    {
        internal string Path { get; } = path;
        internal Dictionary<string, string> Forms { get; } = forms;
        internal string[] Arguments { get; } = arguments;
        internal bool IsPlural => Forms.Keys.Any(category => category.Length != 0);
    }

    private sealed class Group(string name)
    {
        internal string Name { get; } = name;
        internal List<Group> Groups { get; } = new();
        internal List<Message> Messages { get; } = new();
    }

    private static void Emit(XElement root, string className, StringBuilder source)
    {
        try
        {
            var culturesElement = root.Element("cultures")
                ?? throw new FormatException("Missing 'cultures'.");
            string fallbackName = root.Required("fallbackCulture");
            var cultures = new Dictionary<string, Dictionary<string, Message>>(StringComparer.OrdinalIgnoreCase);
            foreach (var cultureElement in culturesElement.Elements())
            {
                string cultureName = cultureElement.Name.LocalName;
                try
                {
                    if (CultureInfo.GetCultureInfo(cultureName).Name.Length == 0)
                    {
                        throw new CultureNotFoundException();
                    }
                }
                catch (CultureNotFoundException)
                {
                    throw new FormatException($"Invalid culture name '{cultureName}'.");
                }

                if (cultures.ContainsKey(cultureName))
                {
                    throw new Configuration.Error(LocaleCollision, $"Culture '{cultureName}' is declared more than once.");
                }

                var messages = new Dictionary<string, Message>(StringComparer.Ordinal);
                foreach (var child in cultureElement.Elements())
                {
                    ReadNode(child, child.Name.LocalName, messages);
                }
                if (messages.Count == 0)
                {
                    throw new FormatException($"Culture '{cultureName}' has no strings.");
                }
                cultures.Add(cultureName, messages);
            }

            if (!cultures.TryGetValue(fallbackName, out var baseline))
            {
                throw new FormatException($"Fallback culture '{fallbackName}' is not declared in 'cultures'.");
            }
            fallbackName = cultures.Keys.First(name => string.Equals(name, fallbackName, StringComparison.OrdinalIgnoreCase));
            if (culturesElement.Elements().Count() != cultures.Count)
            {
                throw new Configuration.Error(LocaleCollision, "Culture names must be unique ignoring case.");
            }

            foreach (var culture in cultures)
            {
                foreach (var baselineEntry in baseline)
                {
                    if (!culture.Value.TryGetValue(baselineEntry.Key, out var message))
                    {
                        throw new FormatException($"Culture '{culture.Key}' is missing key '{baselineEntry.Key}'.");
                    }
                    ValidateMatch(culture.Key, baselineEntry.Value, message);
                    ValidatePluralForms(culture.Key, message);
                }
                string? extra = culture.Value.Keys.FirstOrDefault(path => !baseline.ContainsKey(path));
                if (extra is not null)
                {
                    throw new FormatException($"Culture '{culture.Key}' contains unknown key '{extra}'.");
                }
            }
            foreach (Message message in baseline.Values)
            {
                string? reserved = message.Arguments.FirstOrDefault(name => ReservedPlaceholderNames.Contains(name));
                if (reserved is not null)
                {
                    throw new Configuration.Error(LocaleCollision,
                        $"Placeholder '{reserved}' in '{message.Path}' conflicts with a generated local or parameter.");
                }
            }

            var tree = BuildTree(className, baseline.Values);
            Message[] orderedMessages = baseline.Values.OrderBy(m => m.Path, StringComparer.Ordinal).ToArray();
            var ids = orderedMessages.Select((message, id) => (message.Path, id))
                .ToDictionary(item => item.Path, item => item.id, StringComparer.Ordinal);
            EmitRuntime(source, fallbackName, cultures, orderedMessages);
            foreach (Message message in tree.Messages)
            {
                EmitAccessors(source, message, ids[message.Path], cultures);
            }
            foreach (var group in tree.Groups)
            {
                EmitGroup(source, group, ids, cultures);
            }
        }
        catch (Configuration.Error)
        {
            throw;
        }
        catch (FormatException ex)
        {
            throw new Configuration.Error(InvalidLocale, ex.Message);
        }
    }

    private static void ReadNode(XElement element, string path, Dictionary<string, Message> messages)
    {
        string name = element.Name.LocalName;
        Configuration.Identifier(name);
        if ((string?)element.Attribute("type") == "string")
        {
            string value = element.Text();
            var arguments = Placeholders(value, path);
            Add(new Message(path, new Dictionary<string, string>(StringComparer.Ordinal) { [""] = value }, arguments), messages);
            return;
        }

        var children = element.Elements().ToArray();
        if (children.Length == 0)
        {
            throw new FormatException($"'{path}' must be a non-empty string, object, or plural-form object.");
        }
        bool hasPluralName = children.Any(child => PluralCategories.Contains(child.Name.LocalName, StringComparer.Ordinal));
        if (hasPluralName)
        {
            var forms = new Dictionary<string, string>(StringComparer.Ordinal);
            string[]? arguments = null;
            foreach (var child in children)
            {
                string category = child.Name.LocalName;
                if (!PluralCategories.Contains(category, StringComparer.Ordinal))
                {
                    throw new FormatException($"Plural key '{path}' contains invalid form '{category}'.");
                }
                if ((string?)child.Attribute("type") != "string")
                {
                    throw new FormatException($"Plural form '{path}.{category}' must be a string.");
                }
                string value = child.Text();
                var currentArguments = Placeholders(value, path);
                if (!currentArguments.Contains("count", StringComparer.Ordinal))
                {
                    throw new FormatException($"Plural form '{path}.{category}' must contain '{{count}}'.");
                }
                if (arguments is not null && !arguments.SequenceEqual(currentArguments, StringComparer.Ordinal))
                {
                    throw new FormatException($"Plural forms for '{path}' use different placeholders.");
                }
                arguments ??= currentArguments;
                if (forms.ContainsKey(category))
                {
                    throw new Configuration.Error(LocaleCollision, $"Plural form '{path}.{category}' is declared more than once.");
                }
                forms.Add(category, value);
            }
            if (!forms.ContainsKey("other"))
            {
                throw new FormatException($"Plural key '{path}' is missing the 'other' form.");
            }
            Add(new Message(path, forms, arguments ?? Array.Empty<string>()), messages);
            return;
        }

        foreach (var child in children)
        {
            ReadNode(child, path + "." + child.Name.LocalName, messages);
        }
    }

    private static void Add(Message message, Dictionary<string, Message> messages)
    {
        if (messages.ContainsKey(message.Path))
        {
            throw new Configuration.Error(LocaleCollision, $"Duplicate localization key '{message.Path}'.");
        }
        messages.Add(message.Path, message);
    }

    private static string[] Placeholders(string value, string path)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '{')
            {
                if (i + 1 < value.Length && value[i + 1] == '{')
                {
                    i++;
                    continue;
                }
                int end = value.IndexOf('}', i + 1);
                if (end < 0)
                {
                    throw new FormatException($"String '{path}' has an unclosed placeholder.");
                }
                string name = value.Substring(i + 1, end - i - 1);
                Configuration.Identifier(name);
                names.Add(name);
                i = end;
            }
            else if (value[i] == '}')
            {
                if (i + 1 < value.Length && value[i + 1] == '}')
                {
                    i++;
                }
                else
                {
                    throw new FormatException($"String '{path}' has an unmatched closing brace.");
                }
            }
        }
        return names.OrderBy(name => name, StringComparer.Ordinal).ToArray();
    }

    private static void ValidateMatch(string cultureName, Message expected, Message actual)
    {
        if (expected.IsPlural != actual.IsPlural)
        {
            throw new FormatException($"Culture '{cultureName}' has an incompatible schema for key '{expected.Path}'.");
        }
        if (!expected.Arguments.SequenceEqual(actual.Arguments, StringComparer.Ordinal))
        {
            throw new FormatException($"Culture '{cultureName}' has missing or extra placeholders for key '{expected.Path}'.");
        }
    }

    private static void ValidatePluralForms(string cultureName, Message message)
    {
        if (!message.IsPlural)
        {
            return;
        }
        string[] required = RequiredPluralCategories(cultureName);
        foreach (string category in required)
        {
            if (!message.Forms.ContainsKey(category))
            {
                throw new FormatException($"Culture '{cultureName}' plural key '{message.Path}' is missing the '{category}' form.");
            }
        }
        string? extra = message.Forms.Keys.FirstOrDefault(category => !required.Contains(category, StringComparer.Ordinal));
        if (extra is not null)
        {
            throw new FormatException($"Culture '{cultureName}' plural key '{message.Path}' has unsupported '{extra}' form.");
        }
    }

    private static string[] RequiredPluralCategories(string cultureName)
    {
        string language = cultureName.Split('-')[0].ToLowerInvariant();
        return language switch
        {
            "ar" => ["zero", "one", "two", "few", "many", "other"],
            "ru" or "uk" or "be" => ["one", "few", "many", "other"],
            "pl" => ["one", "few", "many", "other"],
            "cs" or "sk" => ["one", "few", "other"],
            "sl" => ["one", "two", "few", "other"],
            "he" => ["one", "two", "other"],
            "ja" or "zh" or "ko" or "th" or "vi" or "id" or "ms" or "tr" => ["other"],
            _ => ["one", "other"]
        };
    }

    private static Group BuildTree(string className, IEnumerable<Message> messages)
    {
        var root = new Group("");
        foreach (var message in messages)
        {
            string[] parts = message.Path.Split('.');
            Group current = root;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string part = parts[i];
                if (string.Equals(part, current.Name, StringComparison.OrdinalIgnoreCase))
                {
                    throw new Configuration.Error(LocaleCollision, $"Localization group '{part}' conflicts with its containing type.");
                }
                Group? child = current.Groups.FirstOrDefault(group => string.Equals(group.Name, part, StringComparison.OrdinalIgnoreCase));
                if (child is null)
                {
                    if (string.Equals(part, className, StringComparison.OrdinalIgnoreCase)
                        || part.StartsWith("__Locale", StringComparison.Ordinal))
                    {
                        throw new Configuration.Error(LocaleCollision, $"Localization group '{part}' conflicts with a generated type.");
                    }
                    child = new Group(part);
                    current.Groups.Add(child);
                }
                else if (!string.Equals(child.Name, part, StringComparison.Ordinal))
                {
                    throw new Configuration.Error(LocaleCollision, $"Localization groups '{child.Name}' and '{part}' collide ignoring case.");
                }
                current = child;
            }
            string leafName = parts[parts.Length - 1];
            if (leafName.StartsWith("__Locale", StringComparison.Ordinal)
                || string.Equals(leafName, current.Name, StringComparison.OrdinalIgnoreCase)
                || current.Name.Length == 0 && (string.Equals(leafName, className, StringComparison.OrdinalIgnoreCase)
                    || leafName.StartsWith("__Locale", StringComparison.Ordinal)))
            {
                throw new Configuration.Error(LocaleCollision, $"Localization key '{message.Path}' conflicts with its containing type.");
            }
            current.Messages.Add(message);
        }
        return root;
    }

    private static void EmitRuntime(StringBuilder source, string fallbackName,
        Dictionary<string, Dictionary<string, Message>> cultures, Message[] messages)
    {
        source.AppendLine("    private static class __LocaleRuntime")
            .AppendLine("    {")
            .AppendLine("        internal static string CultureName(global::System.Globalization.CultureInfo culture)")
            .AppendLine("        {")
            .AppendLine("            global::System.ArgumentNullException.ThrowIfNull(culture);")
            .AppendLine("            string name = culture.Name;");
        foreach (string cultureName in cultures.Keys)
        {
            source.AppendLine($"            if (global::System.String.Equals(name, {Configuration.Literal(cultureName)}, global::System.StringComparison.OrdinalIgnoreCase))")
                .AppendLine($"                return {Configuration.Literal(cultureName)};");
        }
        foreach (string cultureName in cultures.Keys.OrderByDescending(culture => culture.Length))
        {
            source.AppendLine($"            if (name.AsSpan().StartsWith({Configuration.Literal(cultureName + "-")}, global::System.StringComparison.OrdinalIgnoreCase))")
                .AppendLine($"                return {Configuration.Literal(cultureName)};");
        }
        source.AppendLine($"            return {Configuration.Literal(fallbackName)};")
            .AppendLine("        }")
            .AppendLine("        internal static string Resolve(int id, string culture, string category = \"\") => Select(id, culture, category);")
            .AppendLine("        private static string Select(int id, string culture, string category)")
            .AppendLine("        {")
            .AppendLine("            switch (id)")
            .AppendLine("            {");
        for (int i = 0; i < messages.Length; i++)
        {
            Message message = messages[i];
            source.AppendLine($"                case {i}:");
            foreach (var culture in cultures)
            {
                source.AppendLine($"                    if (culture == {Configuration.Literal(culture.Key)})")
                    .AppendLine("                    {");
                EmitSelectForms(source, i, culture.Value[message.Path]);
                source.AppendLine("                    }");
            }
            source.AppendLine("                    break;");
        }
        source.AppendLine("            }")
            .AppendLine("            throw new global::System.InvalidOperationException(\"Invalid localization catalog.\");")
            .AppendLine("        }")
            .AppendLine("        internal static string PluralCategory(string cultureName, int count)")
            .AppendLine("        {")
            .AppendLine("            global::System.ReadOnlySpan<char> language = cultureName.AsSpan();")
            .AppendLine("            int separator = language.IndexOf('-');")
            .AppendLine("            if (separator >= 0) language = language[..separator];")
            .AppendLine("            long number = global::System.Math.Abs((long)count);")
            .AppendLine("            if (language.Equals(\"ar\", global::System.StringComparison.OrdinalIgnoreCase))")
            .AppendLine("            {")
            .AppendLine("                if (number == 0) return \"zero\";")
            .AppendLine("                if (number == 1) return \"one\";")
            .AppendLine("                if (number == 2) return \"two\";")
            .AppendLine("                long mod100 = number % 100;")
            .AppendLine("                if (mod100 is >= 3 and <= 10) return \"few\";")
            .AppendLine("                if (mod100 is >= 11 and <= 99) return \"many\";")
            .AppendLine("                return \"other\";")
            .AppendLine("            }")
            .AppendLine("            if (language.Equals(\"fr\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"pt\", global::System.StringComparison.OrdinalIgnoreCase))")
            .AppendLine("                return number <= 1 ? \"one\" : \"other\";")
            .AppendLine("            if (language.Equals(\"ru\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"uk\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"be\", global::System.StringComparison.OrdinalIgnoreCase))")
            .AppendLine("            {")
            .AppendLine("                long mod10 = number % 10, mod100 = number % 100;")
            .AppendLine("                if (mod10 == 1 && mod100 != 11) return \"one\";")
            .AppendLine("                if (mod10 is >= 2 and <= 4 && (mod100 < 12 || mod100 > 14)) return \"few\";")
            .AppendLine("                if (mod10 == 0 || mod10 is >= 5 and <= 9 || mod100 is >= 11 and <= 14) return \"many\";")
            .AppendLine("                return \"other\";")
            .AppendLine("            }")
            .AppendLine("            if (language.Equals(\"pl\", global::System.StringComparison.OrdinalIgnoreCase))")
            .AppendLine("            {")
            .AppendLine("                long mod10 = number % 10, mod100 = number % 100;")
            .AppendLine("                if (number == 1) return \"one\";")
            .AppendLine("                if (mod10 is >= 2 and <= 4 && (mod100 < 12 || mod100 > 14)) return \"few\";")
            .AppendLine("                if (number != 1 && (mod10 is 0 or 1 or >= 5 and <= 9 || mod100 is >= 12 and <= 14)) return \"many\";")
            .AppendLine("                return \"other\";")
            .AppendLine("            }")
            .AppendLine("            if (language.Equals(\"cs\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"sk\", global::System.StringComparison.OrdinalIgnoreCase))")
            .AppendLine("                return number == 1 ? \"one\" : number is >= 2 and <= 4 ? \"few\" : \"other\";")
            .AppendLine("            if (language.Equals(\"sl\", global::System.StringComparison.OrdinalIgnoreCase))")
            .AppendLine("            {")
            .AppendLine("                long mod100 = number % 100;")
            .AppendLine("                return mod100 == 1 ? \"one\" : mod100 == 2 ? \"two\" : mod100 is 3 or 4 ? \"few\" : \"other\";")
            .AppendLine("            }")
            .AppendLine("            if (language.Equals(\"he\", global::System.StringComparison.OrdinalIgnoreCase))")
            .AppendLine("                return number == 1 ? \"one\" : number == 2 ? \"two\" : \"other\";")
            .AppendLine("            if (language.Equals(\"ja\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"zh\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"ko\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"th\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"vi\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"id\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"ms\", global::System.StringComparison.OrdinalIgnoreCase) || language.Equals(\"tr\", global::System.StringComparison.OrdinalIgnoreCase))")
            .AppendLine("                return \"other\";")
            .AppendLine("            return number == 1 ? \"one\" : \"other\";")
            .AppendLine("        }")
            .AppendLine("    }");
    }

    private static void EmitSelectForms(StringBuilder source, int id, Message message)
    {
        if (!message.IsPlural)
        {
            source.AppendLine($"                        return {Configuration.Literal(message.Forms[""])};");
            return;
        }
        foreach (var form in message.Forms)
        {
            source.AppendLine($"                        if (category == {Configuration.Literal(form.Key)}) return {Configuration.Literal(form.Value)};");
        }
        source.AppendLine($"                        return {Configuration.Literal(message.Forms["other"])};");
    }

    private static void EmitGroup(StringBuilder source, Group group, Dictionary<string, int> ids,
        Dictionary<string, Dictionary<string, Message>> cultures)
    {
        source.AppendLine($"    public static class {group.Name}")
            .AppendLine("    {");
        foreach (Message message in group.Messages.OrderBy(m => m.Path, StringComparer.Ordinal))
        {
            int id = ids[message.Path];
            EmitAccessors(source, message, id, cultures);
        }
        foreach (Group child in group.Groups.OrderBy(g => g.Name, StringComparer.Ordinal))
        {
            EmitGroup(source, child, ids, cultures);
        }
        source.AppendLine("    }");
    }

    private static void EmitAccessors(StringBuilder source, Message message, int id,
        Dictionary<string, Dictionary<string, Message>> cultures)
    {
        bool plural = message.IsPlural;
        string[] arguments = message.Arguments.Where(name => !plural || name != "count")
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        string parameters = (plural ? "int count" : "")
            + (plural && arguments.Length != 0 ? ", " : "")
            + string.Join(", ", arguments.Select(name => $"string {name}"));
        string callArguments = (plural ? "count" : "")
            + (plural && arguments.Length != 0 ? ", " : "")
            + string.Join(", ", arguments);
        string key = Configuration.Literal(message.Path);
        string method = message.Path.Split('.').Last();
        string catalogCulture = "__LocaleRuntime.CultureName(culture)";
        string category = plural ? $"__LocaleRuntime.PluralCategory({catalogCulture}, count)" : "\"\"";
        string currentPattern = $"__LocaleRuntime.Resolve({id}, {catalogCulture}, {category})";
        string formatCall = message.Arguments.Length == 0
            ? "pattern"
            : $"__LocaleMemo{id}.Get(pattern, culture{(plural ? ", count" : "")}{(arguments.Length == 0 ? "" : ", " + string.Join(", ", arguments))})";

        source.AppendLine($"        public static string {method}({parameters})")
            .AppendLine("        {")
            .AppendLine("            global::System.Globalization.CultureInfo culture = global::System.Globalization.CultureInfo.CurrentCulture;")
            .AppendLine($"            string pattern = {currentPattern};")
            .AppendLine($"            return {formatCall};")
            .AppendLine("        }")
            .AppendLine($"        public static string {method}(global::System.Globalization.CultureInfo culture{(parameters.Length == 0 ? "" : ", " + parameters)})")
            .AppendLine("        {")
            .AppendLine("            global::System.ArgumentNullException.ThrowIfNull(culture);")
            .AppendLine($"            string pattern = {currentPattern};")
            .AppendLine($"            return {formatCall};")
            .AppendLine("        }")
            .AppendLine($"        public static string {method}(global::Aibou.Core.Localization.ILocalizationService localization{(parameters.Length == 0 ? "" : ", " + parameters)})")
            .AppendLine("        {")
            .AppendLine("            global::System.ArgumentNullException.ThrowIfNull(localization);")
            .AppendLine("            global::System.Globalization.CultureInfo culture = localization.CurrentCulture;");
        if (plural)
        {
            source.AppendLine($"            string catalogCulture = __LocaleRuntime.CultureName(culture);")
                .AppendLine($"            string category = __LocaleRuntime.PluralCategory(catalogCulture, count);")
                .AppendLine($"            string pattern = ResolveServicePattern{id}(localization, category, {id}, culture);")
                .AppendLine($"            return {formatCall};");
        }
        else
        {
            source.AppendLine($"            string pattern = localization.TryGet({key}, out string value) ? value : {currentPattern};")
                .AppendLine($"            return {formatCall};");
        }
        source.AppendLine("        }");

        if (message.Arguments.Length != 0)
        {
            EmitTryFormatAccessors(source, method, message, id, arguments, callArguments, plural, key);
        }

        if (plural)
        {
            source.AppendLine($"        private static string ResolveServicePattern{id}(global::Aibou.Core.Localization.ILocalizationService localization, string category, int id, global::System.Globalization.CultureInfo culture)")
                .AppendLine("        {")
                .AppendLine("            switch (category)")
                .AppendLine("            {");
            foreach (string form in PluralCategories)
            {
                if (cultures.Values.Any(locale => locale[message.Path].Forms.ContainsKey(form)))
                {
                    source.AppendLine($"                case {Configuration.Literal(form)}:")
                        .AppendLine($"                    if (localization.TryGet({Configuration.Literal(message.Path + "." + form)}, out string {form}Value)) return {form}Value;")
                        .AppendLine("                    break;");
                }
            }
            source.AppendLine("            }")
                .AppendLine($"            if (localization.TryGet({Configuration.Literal(message.Path + ".other")}, out string fallbackValue)) return fallbackValue;")
                .AppendLine("            return __LocaleRuntime.Resolve(id, __LocaleRuntime.CultureName(culture), category);")
                .AppendLine("        }");
        }

        if (message.Arguments.Length != 0)
        {
            EmitFormatter(source, message, id, plural);
            EmitMemo(source, message, id, plural);
        }
    }

    private static void EmitTryFormatAccessors(StringBuilder source, string method, Message message, int id,
        string[] arguments, string callArguments, bool plural, string key)
    {
        string pluralParameters = (plural ? "int count" : "")
            + (plural && arguments.Length != 0 ? ", " : "")
            + string.Join(", ", arguments.Select(name => $"string {name}"));
        string tryFormatCall = plural
            ? $"TryFormat{id}(destination, pattern, culture, {callArguments}, out charsWritten)"
            : $"TryFormat{id}(destination, pattern, {callArguments}, out charsWritten)";

        source.AppendLine($"        public static bool TryFormat{method}(global::System.Span<char> destination{(pluralParameters.Length == 0 ? "" : ", " + pluralParameters)}, out int charsWritten)")
            .AppendLine("        {")
            .AppendLine("            global::System.Globalization.CultureInfo culture = global::System.Globalization.CultureInfo.CurrentCulture;");
        if (plural)
        {
            source.AppendLine("            string catalogCulture = __LocaleRuntime.CultureName(culture);")
                .AppendLine("            string category = __LocaleRuntime.PluralCategory(catalogCulture, count);")
                .AppendLine($"            string pattern = __LocaleRuntime.Resolve({id}, catalogCulture, category);");
        }
        else
        {
            source.AppendLine($"            string pattern = __LocaleRuntime.Resolve({id}, __LocaleRuntime.CultureName(culture));");
        }
        source.AppendLine($"            return {tryFormatCall};")
            .AppendLine("        }")
            .AppendLine($"        public static bool TryFormat{method}(global::System.Span<char> destination, global::System.Globalization.CultureInfo culture{(pluralParameters.Length == 0 ? "" : ", " + pluralParameters)}, out int charsWritten)")
            .AppendLine("        {")
            .AppendLine("            global::System.ArgumentNullException.ThrowIfNull(culture);");
        if (plural)
        {
            source.AppendLine("            string catalogCulture = __LocaleRuntime.CultureName(culture);")
                .AppendLine("            string category = __LocaleRuntime.PluralCategory(catalogCulture, count);")
                .AppendLine($"            string pattern = __LocaleRuntime.Resolve({id}, catalogCulture, category);");
        }
        else
        {
            source.AppendLine($"            string pattern = __LocaleRuntime.Resolve({id}, __LocaleRuntime.CultureName(culture));");
        }
        source.AppendLine($"            return {tryFormatCall};")
            .AppendLine("        }")
            .AppendLine($"        public static bool TryFormat{method}(global::System.Span<char> destination, global::Aibou.Core.Localization.ILocalizationService localization{(pluralParameters.Length == 0 ? "" : ", " + pluralParameters)}, out int charsWritten)")
            .AppendLine("        {")
            .AppendLine("            global::System.ArgumentNullException.ThrowIfNull(localization);")
            .AppendLine("            global::System.Globalization.CultureInfo culture = localization.CurrentCulture;");
        if (plural)
        {
            source.AppendLine("            string catalogCulture = __LocaleRuntime.CultureName(culture);")
                .AppendLine("            string category = __LocaleRuntime.PluralCategory(catalogCulture, count);")
                .AppendLine($"            string pattern = ResolveServicePattern{id}(localization, category, {id}, culture);");
        }
        else
        {
            source.AppendLine($"            string pattern = localization.TryGet({key}, out string value) ? value : __LocaleRuntime.Resolve({id}, __LocaleRuntime.CultureName(culture));");
        }
        source.AppendLine($"            return {tryFormatCall};")
            .AppendLine("        }");
    }

    private static void EmitMemo(StringBuilder source, Message message, int id, bool plural)
    {
        string[] arguments = message.Arguments.Where(name => !plural || name != "count")
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        string parameters = (plural ? "int count" : "")
            + (plural && arguments.Length != 0 ? ", " : "")
            + string.Join(", ", arguments.Select(name => $"string {name}"));
        string formatterArgs = (plural ? "culture, pattern, count" : "pattern")
            + (arguments.Length == 0 ? "" : ", " + string.Join(", ", arguments));

        source.AppendLine($"        private static class __LocaleMemo{id}")
            .AppendLine("        {")
            .AppendLine("            private static readonly object s_gate = new();")
            .AppendLine("            private static global::System.Globalization.CultureInfo? s_culture;")
            .AppendLine("            private static string? s_pattern;")
            .AppendLine(plural ? "            private static int s_count;" : "")
            .AppendLine("            private static string? s_result;");
        for (int i = 0; i < arguments.Length; i++)
        {
            source.AppendLine($"            private static string? s_argument{i};");
        }
        source.AppendLine($"            internal static string Get(string pattern, global::System.Globalization.CultureInfo culture{(parameters.Length == 0 ? "" : ", " + parameters)})")
            .AppendLine("            {")
            .AppendLine("                if (!culture.IsReadOnly)")
            .AppendLine($"                    return Format{id}({formatterArgs});");
        foreach (string argument in arguments)
        {
            source.AppendLine($"                global::System.ArgumentNullException.ThrowIfNull({argument});");
        }
        source.AppendLine($"                lock (__LocaleMemo{id}.s_gate)")
            .AppendLine("                {")
            .AppendLine($"                    if (__LocaleMemo{id}.s_result is not null && global::System.Object.ReferenceEquals(__LocaleMemo{id}.s_culture, culture)")
            .AppendLine($"                        && global::System.String.Equals(__LocaleMemo{id}.s_pattern, pattern, global::System.StringComparison.Ordinal)");
        if (plural)
        {
            source.AppendLine($"                        && __LocaleMemo{id}.s_count == count");
        }
        for (int i = 0; i < arguments.Length; i++)
        {
            source.AppendLine($"                        && global::System.String.Equals(__LocaleMemo{id}.s_argument{i}, {arguments[i]}, global::System.StringComparison.Ordinal)");
        }
        source.AppendLine("                       )")
            .AppendLine("                    {")
            .AppendLine($"                        return __LocaleMemo{id}.s_result!;")
            .AppendLine("                    }")
            .AppendLine($"                    string result = Format{id}({formatterArgs});")
            .AppendLine($"                    __LocaleMemo{id}.s_culture = culture;")
            .AppendLine($"                    __LocaleMemo{id}.s_pattern = pattern;");
        if (plural)
        {
            source.AppendLine($"                    __LocaleMemo{id}.s_count = count;");
        }
        for (int i = 0; i < arguments.Length; i++)
        {
            source.AppendLine($"                    __LocaleMemo{id}.s_argument{i} = {arguments[i]};");
        }
        source.AppendLine($"                    __LocaleMemo{id}.s_result = result;")
            .AppendLine("                    return result;")
            .AppendLine("                }")
            .AppendLine("            }")
            .AppendLine("        }");
    }

    private static void EmitFormatter(StringBuilder source, Message message, int id, bool plural)
    {
        string[] parameters = (plural ? ["count"] : Array.Empty<string>())
            .Concat(message.Arguments.Where(name => !plural || name != "count")
                .OrderBy(name => name, StringComparer.Ordinal)).ToArray();
        string parameterDeclaration = string.Join(", ", parameters.Select(name => plural && name == "count" ? "int count" : $"string {name}"));
        string callArgs = string.Join(", ", parameters);
        string signature = plural
            ? $"private static string Format{id}(global::System.Globalization.CultureInfo culture, string pattern, {parameterDeclaration})"
            : $"private static string Format{id}(string pattern, {parameterDeclaration})";
        source.AppendLine("        " + signature)
            .AppendLine("        {");
        if (plural)
        {
            source.AppendLine("            global::System.Span<char> countBuffer = stackalloc char[32];")
                .AppendLine("            count.TryFormat(countBuffer, out int countLength, default, culture);")
                .AppendLine("            int length = 0;");
        }
        else
        {
            source.AppendLine("            int length = 0;");
        }
        foreach (string argument in parameters.Where(name => !plural || name != "count"))
        {
            source.AppendLine($"            global::System.ArgumentNullException.ThrowIfNull({argument});");
        }
        EmitFormatLengthLoop(source, parameters, plural);
        string stateArgs = plural
            ? "(pattern, count, culture" + (parameters.Length > 1 ? ", " + string.Join(", ", parameters.Skip(1)) : "") + ")"
            : "(pattern" + (parameters.Length != 0 ? ", " + callArgs : "") + ")";
        source.AppendLine($"            return global::System.String.Create(length, {stateArgs}, static (global::System.Span<char> destination, {TupleType(plural, parameters)} state) =>")
            .AppendLine("            {");
        if (plural)
        {
            source.AppendLine("                global::System.Span<char> countBuffer = stackalloc char[32];")
                .AppendLine("                state.Item2.TryFormat(countBuffer, out int countLength, default, state.Item3);");
        }
        source.AppendLine("                int output = 0;")
            .AppendLine("                string pattern = state.Item1;")
            .AppendLine("                for (int i = 0; i < pattern.Length; i++)")
            .AppendLine("                {")
            .AppendLine("                    if (pattern[i] == '{' && i + 1 < pattern.Length && pattern[i + 1] == '{')")
            .AppendLine("                    { destination[output++] = '{'; i++; continue; }")
            .AppendLine("                    if (pattern[i] == '}' && i + 1 < pattern.Length && pattern[i + 1] == '}')")
            .AppendLine("                    { destination[output++] = '}'; i++; continue; }");
        EmitFormatTokenBranches(source, parameters, plural, callback: true);
        source.AppendLine("                    destination[output++] = pattern[i];")
            .AppendLine("                }")
            .AppendLine("            });")
            .AppendLine("        }");

        string trySignature = plural
            ? $"private static bool TryFormat{id}(global::System.Span<char> destination, string pattern, global::System.Globalization.CultureInfo culture, {parameterDeclaration}, out int charsWritten)"
            : $"private static bool TryFormat{id}(global::System.Span<char> destination, string pattern, {parameterDeclaration}, out int charsWritten)";
        source.AppendLine("        " + trySignature)
            .AppendLine("        {");
        foreach (string argument in parameters.Where(name => !plural || name != "count"))
        {
            source.AppendLine($"            global::System.ArgumentNullException.ThrowIfNull({argument});");
        }
        if (plural)
        {
            source.AppendLine("            global::System.Span<char> countBuffer = stackalloc char[32];")
                .AppendLine("            count.TryFormat(countBuffer, out int countLength, default, culture);");
        }
        source.AppendLine("            int length = 0;");
        EmitFormatLengthLoop(source, parameters, plural);
        source.AppendLine("            if (destination.Length < length)")
            .AppendLine("            {")
            .AppendLine("                charsWritten = 0;")
            .AppendLine("                return false;")
            .AppendLine("            }")
            .AppendLine("            int output = 0;")
            .AppendLine("            for (int i = 0; i < pattern.Length; i++)")
            .AppendLine("            {")
            .AppendLine("                if (pattern[i] == '{' && i + 1 < pattern.Length && pattern[i + 1] == '{')")
            .AppendLine("                { destination[output++] = '{'; i++; continue; }")
            .AppendLine("                if (pattern[i] == '}' && i + 1 < pattern.Length && pattern[i + 1] == '}')")
            .AppendLine("                { destination[output++] = '}'; i++; continue; }");
        EmitFormatTokenBranches(source, parameters, plural, callback: false, spanWriter: true);
        source.AppendLine("                destination[output++] = pattern[i];")
            .AppendLine("            }")
            .AppendLine("            charsWritten = output;")
            .AppendLine("            return true;")
            .AppendLine("        }");
    }

    private static string TupleType(bool plural, string[] parameters)
    {
        var types = new List<string> { "string" };
        if (plural)
        {
            types.Add("int");
            types.Add("global::System.Globalization.CultureInfo");
            types.AddRange(parameters.Skip(1).Select(_ => "string"));
        }
        else
        {
            types.AddRange(parameters.Select(_ => "string"));
        }
        return "( " + string.Join(", ", types) + " )";
    }

    private static void EmitFormatLengthLoop(StringBuilder source, string[] parameters, bool plural)
    {
        source.AppendLine("            for (int i = 0; i < pattern.Length; i++)")
            .AppendLine("            {")
            .AppendLine("                if (pattern[i] == '{' && i + 1 < pattern.Length && pattern[i + 1] == '{')")
            .AppendLine("                { length++; i++; continue; }")
            .AppendLine("                if (pattern[i] == '}' && i + 1 < pattern.Length && pattern[i + 1] == '}')")
            .AppendLine("                { length++; i++; continue; }");
        EmitFormatTokenBranches(source, parameters, plural, callback: false);
        source.AppendLine("                length++;")
            .AppendLine("            }");
    }

    private static void EmitFormatTokenBranches(StringBuilder source, string[] parameters, bool plural,
        bool callback, bool spanWriter = false)
    {
        foreach (string name in parameters)
        {
            bool isCount = plural && name == "count";
            string value = isCount
                ? "countLength"
                : (callback ? $"state.Item{Array.IndexOf(parameters, name) + (plural ? 3 : 2)}.Length" : $"{name}.Length");
            // A plural formatter stores (pattern, count, culture, ...strings); ordinary formatters store (pattern, ...strings).
            source.AppendLine($"                if (pattern[i] == '{{' && pattern.AsSpan(i + 1).StartsWith({Configuration.Literal(name + "}")}, global::System.StringComparison.Ordinal))")
                .AppendLine("                {");
            if (!callback && !spanWriter)
            {
                source.AppendLine($"                    length += {value};")
                    .AppendLine($"                    i += {name.Length + 1};")
                    .AppendLine("                    continue;");
            }
            else if (isCount)
            {
                source.AppendLine("                    countBuffer[..countLength].CopyTo(destination[output..]);")
                    .AppendLine("                    output += countLength;")
                    .AppendLine($"                    i += {name.Length + 1};")
                    .AppendLine("                    continue;");
            }
            else if (spanWriter)
            {
                source.AppendLine($"                    {name}.AsSpan().CopyTo(destination[output..]);")
                    .AppendLine($"                    output += {name}.Length;")
                    .AppendLine($"                    i += {name.Length + 1};")
                    .AppendLine("                    continue;");
            }
            else
            {
                source.AppendLine($"                    state.Item{Array.IndexOf(parameters, name) + (plural ? 3 : 2)}.AsSpan().CopyTo(destination[output..]);")
                    .AppendLine($"                    output += state.Item{Array.IndexOf(parameters, name) + (plural ? 3 : 2)}.Length;")
                    .AppendLine($"                    i += {name.Length + 1};")
                    .AppendLine("                    continue;");
            }
            source.AppendLine("                }");
        }
    }
}
