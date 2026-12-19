using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Aibou.Content.Generator;

/// <summary>Generates typed action IDs and registers their default bindings with an input manager.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class InputMapGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor Duplicate = new(
        "AIBOUCFG002", "Duplicate input action", "{0}", "Aibou.Content", DiagnosticSeverity.Error, true);

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        Configuration.Register(context, ".aibou-input.json", Emit);

    private static void Emit(XElement root, string className, StringBuilder source)
    {
        if (className == "RegisterAll")
        {
            throw new FormatException("RegisterAll is reserved for action registration.");
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        string qualified = $"global::{root.Required("namespace")}.{className}";
        var registration = new StringBuilder();
        var checks = new StringBuilder();
        foreach (var action in root.Items("actions"))
        {
            string name = Configuration.Identifier(action.Required("name"));
            if (name == className || name == "RegisterAll")
            {
                throw new FormatException($"Reserved action name '{name}'.");
            }
            if (!names.Add(name))
            {
                throw new Configuration.Error(Duplicate, $"Action '{name}' is declared more than once in '{className}'.");
            }
            string kind = action.Required("kind") switch
            {
                "Digital" => "Button",
                "Axis1D" => "Axis1D",
                "Axis2D" => "Axis2D",
                var other => throw new FormatException($"Unknown action kind '{other}'.")
            };
            source.AppendLine($"    public static global::Aibou.Input.InputActionId {name} {{ get; private set; }} = global::Aibou.Input.InputActionId.Invalid;");
            checks.AppendLine($"        if (input.TryGetActionId(\"{name}\", out _))")
                .AppendLine("        {")
                .AppendLine($"            throw new global::System.InvalidOperationException(\"Action '{name}' is already registered.\");")
                .AppendLine("        }");
            registration.Append($"        {qualified}.{name} = map.Add{kind}(\"{name}\"");
            string key = action.Element("defaultBindings") is null ? "bindings" : "defaultBindings";
            foreach (var binding in action.Items(key, optional: true))
            {
                registration.Append(", global::Aibou.Input.InputBinding.").Append(Binding(binding));
            }
            registration.AppendLine(");");
        }
        source.AppendLine("    public static global::Aibou.Input.InputActionMap RegisterAll(global::Aibou.Input.InputManager input)")
            .AppendLine("    {")
            .AppendLine("        global::System.ArgumentNullException.ThrowIfNull(input);")
            .Append(checks)
            .AppendLine($"        var map = input.CreateActionMap(\"{className}\");")
            .Append(registration)
            .AppendLine("        input.PushContext(map.Name);")
            .AppendLine("        return map;")
            .AppendLine("    }");
    }

    private static string Binding(XElement binding)
    {
        static string Key(string name) => "global::Aibou.Platform.KeyCode." + Configuration.Identifier(name);
        if ((string?)binding.Attribute("type") == "string")
        {
            return $"FromKey({Key(binding.Text())})";
        }

        string EnumMember(string key) => Configuration.Identifier(binding.Required(key));
        string Number(string key, string fallback)
        {
            var element = binding.Element(key);
            if (element is null)
            {
                return fallback;
            }
            if (!float.TryParse(element.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                || float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new FormatException($"Invalid binding '{key}'.");
            }
            return value.ToString("R", CultureInfo.InvariantCulture) + "f";
        }

        int controller = 0;
        if (binding.Element("controllerIndex") is { } index &&
            !int.TryParse(index.Value, NumberStyles.None, CultureInfo.InvariantCulture, out controller))
        {
            throw new FormatException("Invalid binding 'controllerIndex'.");
        }
        string kind = binding.Required("kind");
        return kind switch
        {
            "Key" => $"FromKey({Key(binding.Required("key"))}, {Key(binding.Element("modifierKey")?.Text() ?? "None")})",
            "MouseButton" => $"FromMouseButton(global::Aibou.Platform.MouseButton.{EnumMember("mouseButton")})",
            "MouseDelta" or "MouseScroll" => $"From{kind}({Number("scale", "1f")})",
            "GamepadButton" => $"FromGamepadButton(global::Aibou.Platform.GamepadButtons.{EnumMember("gamepadButton")}, {controller})",
            "GamepadLeftStick" or "GamepadRightStick" => $"From{kind}({Number("deadzone", "0.15f")}, {controller})",
            "GamepadLeftTrigger" or "GamepadRightTrigger" =>
                $"FromGamepadTrigger({(kind == "GamepadLeftTrigger" ? "true" : "false")}, {Number("threshold", "0.1f")}, {controller})",
            "Composite1D" => $"FromComposite1D({Key(binding.Required("negativeKey"))}, {Key(binding.Required("positiveKey"))})",
            "Composite2D" => $"FromComposite2D({Key(binding.Required("upKey"))}, {Key(binding.Required("downKey"))}, " +
                $"{Key(binding.Required("leftKey"))}, {Key(binding.Required("rightKey"))}, {((bool?)binding.Element("normalize") == false ? "false" : "true")})",
            _ => throw new FormatException($"Unknown input binding kind '{kind}'.")
        };
    }
}
