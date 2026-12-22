using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Aibou.Shaders.Generator
{
    internal static class ShaderStableIds
    {
        public static string ForSymbol(ISymbol symbol, string logicalName, TranslationContext context)
        {
            AttributeData? attribute = TranslationContext.GetAttribute(symbol, "ShaderAssetIdAttribute");
            if (attribute is null)
            {
                return Derive(logicalName);
            }

            if (attribute.ConstructorArguments.Length > 0 &&
                attribute.ConstructorArguments[0].Value is string explicitId &&
                Guid.TryParseExact(explicitId, "D", out Guid parsed) &&
                string.Equals(parsed.ToString("D"), explicitId, StringComparison.Ordinal))
            {
                return parsed.ToString("D");
            }

            context.Report(
                "AIBOU090",
                "[ShaderAssetId] on '" + symbol.Name + "' must contain a canonical lowercase GUID in D format",
                attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? symbol.Locations.FirstOrDefault());
            return Derive(logicalName);
        }

        public static string ForAttribute(AttributeData attribute, string name, string logicalName, TranslationContext context)
        {
            string? explicitId = null;
            foreach (KeyValuePair<string, TypedConstant> named in attribute.NamedArguments)
            {
                if (named.Key == "AssetId" && named.Value.Value is string value)
                {
                    explicitId = value;
                    break;
                }
            }

            if (explicitId is null)
            {
                return Derive(logicalName);
            }

            if (Guid.TryParseExact(explicitId, "D", out Guid parsed) &&
                string.Equals(parsed.ToString("D"), explicitId, StringComparison.Ordinal))
            {
                return parsed.ToString("D");
            }

            context.Report(
                "AIBOU090",
                "[Shader" + name + "] AssetId must contain a canonical lowercase GUID in D format",
                attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation());
            return Derive(logicalName);
        }

        public static string Derive(string logicalName)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes("Aibou.ShaderContract:" + logicalName));
                return new Guid(hash).ToString("D");
            }
        }

        public static string IdentifierKey(string value)
        {
            var safe = new StringBuilder(value.Length + 1);
            for (int i = 0; i < value.Length; i++)
            {
                char character = value[i];
                bool valid = character == '_' || char.IsLetter(character) || (i > 0 && char.IsDigit(character));
                safe.Append(valid ? character : '_');
            }

            if (safe.Length == 0 || char.IsDigit(safe[0]))
            {
                safe.Insert(0, '_');
            }

            return safe.ToString();
        }

        public static string EscapeIdentifier(string value)
        {
            string identifier = IdentifierKey(value);
            return ReservedIdentifiers.Contains(identifier) ? "@" + identifier : identifier;
        }

        private static readonly HashSet<string> ReservedIdentifiers = new(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
            "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
            "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
            "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
            "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof",
            "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint",
            "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
        };
    }
}
