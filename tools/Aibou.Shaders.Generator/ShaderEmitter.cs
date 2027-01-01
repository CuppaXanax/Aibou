using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Shaders.Generator
{
    internal enum GlobalKind
    {
        ConstantBuffer,
        Resource,
        Constant,
        Private,
    }

    /// <summary>
    /// How a shader emitter treats references to <c>[ShaderModule]</c> source modules.
    /// </summary>
    internal enum EmitMode
    {
        /// <summary>A self-contained shader: every referenced member is copied into the output.</summary>
        Flatten,

        /// <summary>A preprocessor template: source module members are included, and defines become <c>#ifdef</c> blocks.</summary>
        Template,

        /// <summary>A source module include file: every member is emitted, and other source modules are included.</summary>
        Module,
    }

    internal sealed class GlobalInfo
    {
        public GlobalInfo(GlobalKind kind, string name, ShaderType type)
        {
            Kind = kind;
            Name = name;
            Type = type;
        }

        public GlobalKind Kind { get; }

        public string Name { get; }

        public ShaderType Type { get; }

        /// <summary>HLSL flattened member names of a constant buffer.</summary>
        public Dictionary<IFieldSymbol, string> Members { get; } = new(SymbolEqualityComparer.Default);
    }

    /// <summary>
    /// The resolved interface semantics of one IO struct field.
    /// </summary>
    internal sealed class IoField
    {
        public string HlslSemantic { get; set; } = string.Empty;

        public string WgslAttribute { get; set; } = string.Empty;

        public bool Flat { get; set; }

        public bool NoPerspective { get; set; }
    }

    /// <summary>
    /// Emits one shader module (structs, globals and functions) for one target language.
    /// </summary>
    internal sealed class ShaderEmitter
    {
        private readonly SourceWriter _structs = new();
        private readonly SourceWriter _globals = new();
        private readonly SourceWriter _functions = new();
        private readonly Dictionary<ITypeSymbol, string> _structNames = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> _structsInProgress = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<IFieldSymbol, GlobalInfo> _globalMap = new(SymbolEqualityComparer.Default);
        private readonly HashSet<IFieldSymbol> _globalsInProgress = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<IMethodSymbol, string> _functionNames = new(SymbolEqualityComparer.Default);
        private readonly HashSet<IMethodSymbol> _functionsInProgress = new(SymbolEqualityComparer.Default);
        private readonly HashSet<string> _moduleNames = new(StringComparer.Ordinal);
        private readonly HashSet<ITypeSymbol> _ioStructs = new(SymbolEqualityComparer.Default);
        private readonly HashSet<IMethodSymbol> _entries = new(SymbolEqualityComparer.Default);
        private readonly List<DiagnosticInfo> _diagnostics = new();
        private readonly HashSet<string> _diagnosticKeys = new(StringComparer.Ordinal);
        private readonly List<string> _includes = new();
        private readonly Dictionary<(int Group, int Binding), BindingInfo> _bindings = new();
        private readonly HashSet<string> _texDimsHelpers = new(StringComparer.Ordinal);
        private readonly Dictionary<(string ElementType, int Space), string> _bindlessTables = new();
        private readonly Dictionary<(int Register, int Space), string> _hlslSamplers = new();
        private readonly Dictionary<(int Group, int Slot), string> _wgslResourceNames = new();

        public ShaderEmitter(TranslationContext context, ShaderLanguage language, HashSet<IFieldSymbol> atomicFields, EmitMode mode = EmitMode.Flatten, string? ownPath = null)
        {
            Context = context;
            Language = language;
            AtomicFields = atomicFields;
            Mode = mode;
            OwnPath = ownPath;
            if (mode != EmitMode.Flatten)
            {
                _moduleNames.UnionWith(context.SourceModuleNames(language));
            }
        }

        public TranslationContext Context { get; }

        public ShaderLanguage Language { get; }

        public EmitMode Mode { get; }

        /// <summary>The logical path of the generated file, used to compute relative include paths.</summary>
        public string? OwnPath { get; }

        /// <summary>Whether the output is completed by the Aibou shader preprocessor, so <c>#ifdef</c> and <c>#include</c> are available in WGSL too.</summary>
        public bool Preprocessed => Mode != EmitMode.Flatten;

        /// <summary>Whether conditional compilation is emitted as <c>#ifdef</c> blocks for the current language.</summary>
        public bool UsesIfdef => IsHlsl || Preprocessed;

        public bool IsHlsl => Language == ShaderLanguage.Hlsl;

        public bool IsWgsl => Language == ShaderLanguage.Wgsl;

        public HashSet<IFieldSymbol> AtomicFields { get; }

        public HashSet<IFieldSymbol> DiscoveredAtomicFields { get; } = new(SymbolEqualityComparer.Default);

        public bool UsesInt64 { get; set; }

        public bool UsesRayTracing { get; set; }

        public bool UsesBindlessResources { get; set; }

        public bool UsesMeshShaders { get; set; }

        public bool UsesWaveOperations { get; set; }

        public IReadOnlyList<DiagnosticInfo> Diagnostics => _diagnostics;

        public IReadOnlyList<BindingInfo> Bindings => _bindings.Values
            .OrderBy(static b => b.Group)
            .ThenBy(static b => b.Binding)
            .ToList();

        public void Report(string id, string message, Location? location)
        {
            DiagnosticInfo info = DiagnosticInfo.Create(id, message, location);
            if (_diagnosticKeys.Add(info.Key))
            {
                _diagnostics.Add(info);
            }
        }

        public void Unsupported(string message, Location? location) => Report("AIBOU001", message, location);

        public void WgslUnsupported(string message, Location? location) => Report("AIBOU010", message, location);

        public string Emit(
            IReadOnlyList<IMethodSymbol> entries,
            IMethodSymbol? evaluator = null,
            IReadOnlyList<IMethodSymbol>? surfaceFunctions = null,
            IMethodSymbol? vertexModifier = null)
        {
            if (evaluator is not null)
            {
                RequestFunction(evaluator, evaluator.Locations.FirstOrDefault());
            }

            if (surfaceFunctions is not null)
            {
                foreach (IMethodSymbol method in surfaceFunctions)
                {
                    RequestFunction(method, method.Locations.FirstOrDefault());
                }
            }

            foreach (IMethodSymbol entry in entries)
            {
                _entries.Add(entry);
                foreach (IParameterSymbol parameter in entry.Parameters)
                {
                    if (Context.Classify(parameter.Type).Kind == ShaderTypeKind.Struct)
                    {
                        _ioStructs.Add(parameter.Type);
                    }
                }

                if (Context.Classify(entry.ReturnType).Kind == ShaderTypeKind.Struct)
                {
                    _ioStructs.Add(entry.ReturnType);
                }

                _moduleNames.Add(entry.Name);
            }

            foreach (IMethodSymbol entry in entries)
            {
                EmitEntry(entry);
            }

            if (vertexModifier is not null)
            {
                EmitVertexModifierAdapter(vertexModifier);
            }

            return Compose();
        }

        private void EmitVertexModifierAdapter(IMethodSymbol modifier)
        {
            if (!_functionNames.TryGetValue(modifier.OriginalDefinition, out string? modifierName))
            {
                return;
            }

            string[] parameterNames =
            {
                "restPosition", "position", "normal", "texCoord", "time",
                "custom0", "custom1", "custom2", "custom3",
            };
            string returnType = TypeName(Context.Classify(modifier.ReturnType), modifier.Locations.FirstOrDefault());
            var parameterTypes = new string[parameterNames.Length];
            for (int i = 0; i < modifier.Parameters.Length; i++)
            {
                parameterTypes[i] = TypeName(Context.Classify(modifier.Parameters[i].Type), modifier.Parameters[i].Locations.FirstOrDefault());
            }

            string customTypeName = IsHlsl ? "float4" : "vec4<f32>";
            for (int i = modifier.Parameters.Length; i < parameterTypes.Length; i++)
            {
                parameterTypes[i] = customTypeName;
            }

            if (IsHlsl)
            {
                string parameters = string.Join(", ", parameterNames.Select((name, index) => parameterTypes[index] + " " + name));
                string arguments = string.Join(", ", parameterNames.Take(modifier.Parameters.Length));
                _functions.Raw(returnType + " AibouDisplace(" + parameters + ")\n{\n    return " + modifierName + "(" + arguments + ");\n}");
                return;
            }

            string wgslParameters = string.Join(", ", parameterNames.Select((name, index) => name + ": " + parameterTypes[index]));
            string wgslArguments = string.Join(", ", parameterNames.Take(modifier.Parameters.Length));
            _functions.Raw("fn AibouDisplace(" + wgslParameters + ") -> " + returnType + " {\n    return " + modifierName + "(" + wgslArguments + ");\n}");
        }

        /// <summary>
        /// Emits every structure, static field, and method of the source module being translated, in declaration order.
        /// </summary>
        public string EmitModule()
        {
            INamedTypeSymbol module = Context.ShaderClass;
            var constantBufferTypes = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
            foreach (IFieldSymbol field in module.GetMembers().OfType<IFieldSymbol>())
            {
                if (IsConstantBufferField(field))
                {
                    constantBufferTypes.Add(field.Type);
                }
            }

            foreach (ISymbol member in module.GetMembers())
            {
                Location? location = member.Locations.FirstOrDefault();
                switch (member)
                {
                    case INamedTypeSymbol nested when nested.TypeKind == TypeKind.Struct && !nested.IsGenericType:
                        // HLSL flattens constant buffer structures into cbuffer members, so the structure itself is not declared.
                        if (!(IsHlsl && constantBufferTypes.Contains(nested)))
                        {
                            RequestStruct(nested, location);
                        }

                        break;
                    case IFieldSymbol { IsStatic: true, IsImplicitlyDeclared: false } field when IsAvailable(field):
                        RequestGlobal(field, location);
                        break;
                    case IMethodSymbol { MethodKind: MethodKind.Ordinary, IsStatic: true } method
                        when !TranslationContext.HasAttribute(method, "ShaderExternAttribute") && !TranslationContext.HasAttribute(method, "ShaderEntryAttribute"):
                        RequestFunction(method, location);
                        break;
                }
            }

            return Compose();
        }

        private bool IsAvailable(IFieldSymbol field)
        {
            ShaderType type = Context.Classify(field.Type);
            if (IsConstantBufferField(field) || type.IsResource)
            {
                return TranslationContext.HasAttribute(field, "ShaderBindingAttribute");
            }

            return true;
        }

        private static bool IsConstantBufferField(IFieldSymbol field) =>
            TranslationContext.HasAttribute(field, "ConstantBufferAttribute") || TranslationContext.HasAttribute(field.Type, "ConstantBufferAttribute");

        private readonly SortedDictionary<string, string> _referencedModules = new(StringComparer.Ordinal);
        private readonly List<ShaderSourceReference> _sourceReferences = new();

        public IReadOnlyList<ShaderSourceReference> SourceReferences => _sourceReferences;

        private string Compose()
        {
            var output = new SourceWriter();
            output.Raw("// Generated by Aibou.Shaders.Generator from " + Context.ShaderClass.ToDisplayString() + ". Do not edit.");
            if (Mode == EmitMode.Module)
            {
                output.Raw("#pragma once");
            }

            if (IsHlsl)
            {
                foreach (AttributeData attribute in Context.ShaderClass.GetAttributes())
                {
                    if (attribute.AttributeClass is { Name: "ShaderDefineAttribute" } define && TranslationContext.IsInShadersNamespace(define)
                        && attribute.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Value is string { Length: > 0 } symbol)
                    {
                        output.Raw("#ifndef " + symbol);
                        output.Raw("#define " + symbol + " 1");
                        output.Raw("#endif");
                    }
                }
            }

            var leadingDirectives = new List<string>();
            var trailingDirectives = new List<string>();
            foreach (AttributeData attribute in Context.ShaderClass.GetAttributes())
            {
                if (attribute.AttributeClass is { Name: "ShaderIncludeAttribute" } cls && TranslationContext.IsInShadersNamespace(cls)
                    && attribute.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Value is string path)
                {
                    if (Mode != EmitMode.Template)
                    {
                        Report("AIBOU001", "[ShaderInclude] can only be applied to shader templates ([AibouShader(Template = true)])", Context.ShaderClass.Locations.FirstOrDefault());
                        continue;
                    }

                    bool isSystem = attribute.NamedArguments.Any(a => a.Key == "IsSystem" && a.Value.Value is true);
                    string directive = isSystem ? "#include <" + path + ">" : "#include \"" + path + "\"";
                    if (isSystem && string.Equals(path, "AibouSurfaceModule", StringComparison.Ordinal))
                    {
                        if (!leadingDirectives.Contains(directive))
                        {
                            leadingDirectives.Add(directive);
                        }
                    }
                    else if (!trailingDirectives.Contains(directive))
                    {
                        trailingDirectives.Add(directive);
                    }
                }
            }

            var directives = new List<string>();
            bool includesSurfaceModule = leadingDirectives.Contains("#include <AibouSurfaceModule>", StringComparer.Ordinal);
            if (includesSurfaceModule)
            {
                directives.AddRange(_includes.Where(IsBindingsInclude));
            }

            directives.AddRange(leadingDirectives);
            directives.AddRange(_includes.Where(directive =>
                !leadingDirectives.Contains(directive) &&
                (!includesSurfaceModule || !IsBindingsInclude(directive))));
            directives.AddRange(trailingDirectives.Where(directive =>
                !leadingDirectives.Contains(directive) && !_includes.Contains(directive)));
            foreach (string directive in directives)
            {
                output.Raw(directive);
            }

            foreach (string module in _referencedModules.Values)
            {
                output.Raw(module);
            }

            if (!_structs.IsEmpty)
            {
                output.Raw(string.Empty);
                output.Append(_structs);
            }

            if (!_globals.IsEmpty)
            {
                output.Raw(string.Empty);
                output.Append(_globals);
            }

            if (!_functions.IsEmpty && directives.Count > 0 && _structs.IsEmpty && _globals.IsEmpty)
            {
                output.Raw(string.Empty);
            }

            output.Append(_functions);
            return output.ToString().Replace("\r\n", "\n");
        }

        private bool IsBindingsInclude(string directive) =>
            directive.EndsWith(
                IsHlsl ? "Aibou/Bindings.hlsli\"" : "Aibou/Bindings.wgsli\"",
                StringComparison.Ordinal);

        /// <summary>
        /// Returns the include path of the source module that declares a member, or <see langword="null"/> when the member is
        /// emitted into the current output.
        /// </summary>
        private string? ExternalPath(INamedTypeSymbol? owner)
        {
            if (!Preprocessed || owner is null || SymbolEqualityComparer.Default.Equals(owner, Context.ShaderClass))
            {
                return null;
            }

            return TranslationContext.SourceModulePath(owner, Language);
        }

        private bool IsSourceModuleMember(ISymbol symbol) =>
            Preprocessed && TranslationContext.SourceModulePath(symbol.ContainingType, Language) is not null;

        /// <summary>
        /// Returns the emitted name of a declaration: source module members keep their (mangled) C# names so that other files can
        /// reference them, and every other declaration receives a unique name.
        /// </summary>
        private string MemberName(ISymbol owner, string baseName) =>
            IsSourceModuleMember(owner) ? ReservedNames.Mangle(baseName, Language) : UniqueModuleName(baseName);

        private void Include(string targetPath)
        {
            string directive = "#include \"" + RelativePath(OwnPath ?? string.Empty, targetPath) + "\"";
            if (!_includes.Contains(directive))
            {
                _includes.Add(directive);
            }
        }

        private static string RelativePath(string from, string to)
        {
            string[] source = from.Replace('\\', '/').Split('/');
            string[] target = to.Replace('\\', '/').Split('/');
            int directories = source.Length - 1;
            int common = 0;
            while (common < directories && common < target.Length - 1 && string.Equals(source[common], target[common], StringComparison.OrdinalIgnoreCase))
            {
                common++;
            }

            var parts = new List<string>();
            for (int i = common; i < directories; i++)
            {
                parts.Add("..");
            }

            for (int i = common; i < target.Length; i++)
            {
                parts.Add(target[i]);
            }

            return string.Join("/", parts);
        }

        public bool IsEntry(IMethodSymbol method) => _entries.Contains(method.OriginalDefinition);

        public string UniqueModuleName(string baseName)
        {
            string name = ReservedNames.Mangle(baseName, Language);
            string candidate = name;
            int suffix = 1;
            while (!_moduleNames.Add(candidate))
            {
                candidate = name + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }

            return candidate;
        }

        public bool UniqueModuleNameTaken(string name) => _moduleNames.Contains(name);

        public static string Ifdef(ISymbol symbol)
        {
            AttributeData? attribute = TranslationContext.GetAttribute(symbol, "IfDefinedAttribute");
            return attribute?.ConstructorArguments.Length > 0 ? attribute.ConstructorArguments[0].Value as string ?? string.Empty : string.Empty;
        }

        // ---------------------------------------------------------------- types

        public string TypeName(ShaderType type, Location? location)
        {
            switch (type.Kind)
            {
                case ShaderTypeKind.Void:
                    return "void";
                case ShaderTypeKind.Bool:
                    return "bool";
                case ShaderTypeKind.Float:
                    return IsHlsl ? "float" : "f32";
                case ShaderTypeKind.Int:
                    return IsHlsl ? "int" : "i32";
                case ShaderTypeKind.UInt:
                    return IsHlsl ? "uint" : "u32";
                case ShaderTypeKind.ULong:
                    UsesInt64 = true;
                    if (IsWgsl)
                    {
                        WgslUnsupported("64-bit integers (ulong) are not supported in WGSL", location);
                        return "u32";
                    }

                    return "uint64_t";
                case ShaderTypeKind.Vector:
                    return IsHlsl
                        ? ScalarName(type.Scalar) + type.Size.ToString(CultureInfo.InvariantCulture)
                        : "vec" + type.Size.ToString(CultureInfo.InvariantCulture) + "<" + ScalarName(type.Scalar) + ">";
                case ShaderTypeKind.Matrix:
                    string n = type.Size.ToString(CultureInfo.InvariantCulture);
                    return IsHlsl ? "float" + n + "x" + n : "mat" + n + "x" + n + "<f32>";
                case ShaderTypeKind.Struct:
                    return RequestStruct(type.Symbol, location);
                case ShaderTypeKind.Texture2D:
                    if (IsHlsl)
                    {
                        return "Texture2D<" + TypeName(type.Element!, location) + ">";
                    }

                    return "texture_2d<" + ScalarName(type.Scalar) + ">";
                case ShaderTypeKind.DepthTexture2D:
                    return IsHlsl ? "Texture2D<float>" : "texture_depth_2d";
                case ShaderTypeKind.RwTexture2D:
                    return IsHlsl ? "RWTexture2D<" + TypeName(type.Element!, location) + ">" : "texture_storage_2d<rgba16float, read_write>";
                case ShaderTypeKind.AccelerationStructure:
                    UsesRayTracing = true;
                    return IsHlsl ? "RaytracingAccelerationStructure" : "u32";
                case ShaderTypeKind.Sampler:
                    return IsHlsl ? "SamplerState" : "sampler";
                case ShaderTypeKind.ComparisonSampler:
                    return IsHlsl ? "SamplerComparisonState" : "sampler_comparison";
                case ShaderTypeKind.StructuredBuffer:
                    return IsHlsl ? "StructuredBuffer<" + TypeName(type.Element!, location) + ">" : "array<" + TypeName(type.Element!, location) + ">";
                case ShaderTypeKind.RwStructuredBuffer:
                    return IsHlsl ? "RWStructuredBuffer<" + TypeName(type.Element!, location) + ">" : "array<" + TypeName(type.Element!, location) + ">";
                case ShaderTypeKind.Bindless:
                    UsesBindlessResources = true;
                    if (IsWgsl)
                    {
                        WgslUnsupported("Bindless resource arrays are not supported in WGSL; use [ShaderBinding(..., BindlessIndexField = ...)] on a resource field instead", location);
                    }

                    return TypeName(type.Element!, location);
                default:
                    Unsupported("The type '" + type.Symbol.ToDisplayString() + "' cannot be used in shader code (only blittable shader math types, user structs and Aibou.Shaders resources are supported)", location);
                    return "error";
            }
        }

        public string ScalarName(ShaderTypeKind scalar)
        {
            switch (scalar)
            {
                case ShaderTypeKind.Float: return IsHlsl ? "float" : "f32";
                case ShaderTypeKind.Int: return IsHlsl ? "int" : "i32";
                case ShaderTypeKind.UInt: return IsHlsl ? "uint" : "u32";
                case ShaderTypeKind.ULong: return IsHlsl ? "uint64_t" : "u32";
                case ShaderTypeKind.Bool: return "bool";
                default: return "error";
            }
        }

        // ---------------------------------------------------------------- structs

        public string RequestStruct(ITypeSymbol type, Location? location)
        {
            if (_structNames.TryGetValue(type, out string? existing))
            {
                return existing;
            }

            if (ExternalPath(type.ContainingType) is { } externalPath)
            {
                Include(externalPath);
                string externalName = ReservedNames.Mangle(type.Name, Language);
                _structNames[type] = externalName;
                return externalName;
            }

            string name = MemberName(type, type.Name);
            _structNames[type] = name;
            if (!_structsInProgress.Add(type))
            {
                return name;
            }

            string symbol = Ifdef(type);
            if (symbol.Length > 0 && !UsesIfdef)
            {
                WgslUnsupported("The struct '" + type.Name + "' is only defined when '" + symbol + "' is defined, and WGSL treats every define as undefined", location);
            }

            List<IFieldSymbol> fields = InstanceFields(type);
            bool isIo = _ioStructs.Contains(type) || fields.Any(f => TranslationContext.HasAttribute(f, "VertexInputAttribute")
                || TranslationContext.HasAttribute(f, "SvPositionAttribute") || TranslationContext.HasAttribute(f, "SvTargetAttribute"));
            Dictionary<IFieldSymbol, IoField>? io = isIo ? ComputeIo(fields) : null;
            var lines = new List<string>();
            foreach (IFieldSymbol field in fields)
            {
                Location? fieldLocation = field.Locations.FirstOrDefault() ?? location;
                ShaderType fieldType = Context.Classify(field.Type);
                if (!fieldType.IsValue && fieldType.Kind != ShaderTypeKind.FixedArray)
                {
                    Unsupported("The field '" + type.Name + "." + field.Name + "' has a type that cannot be stored in a shader struct", fieldLocation);
                    continue;
                }

                string fieldName = ReservedNames.Mangle(field.Name, Language);
                IoField? ioField = io is not null && io.TryGetValue(field, out IoField? f) ? f : null;
                string targetGuard = TranslationContext.HasAttribute(field, "SvTargetAttribute") ? Ifdef(field) : string.Empty;
                if (targetGuard.Length > 0)
                {
                    if (!UsesIfdef)
                    {
                        continue;
                    }
                    lines.Add("#ifdef " + targetGuard);
                }
                if (IsHlsl)
                {
                    string prefix = ioField?.Flat == true
                        ? "nointerpolation "
                        : ioField?.NoPerspective == true
                            ? "noperspective "
                            : string.Empty;
                    string semantic = ioField is null ? string.Empty : " : " + ioField.HlslSemantic;
                    lines.Add(prefix + FieldDeclaration(field, fieldType, fieldName, fieldLocation) + semantic + ";");
                }
                else
                {
                    string interp = ioField?.Flat == true
                        ? " @interpolate(flat)"
                        : ioField?.NoPerspective == true
                            ? " @interpolate(linear)"
                            : string.Empty;
                    string attribute = ioField is null ? string.Empty : ioField.WgslAttribute + interp + " ";
                    lines.Add(attribute + FieldDeclaration(field, fieldType, fieldName, fieldLocation) + ",");
                }
                if (targetGuard.Length > 0)
                {
                    lines.Add("#endif");
                }
            }

            if (lines.Count == 0)
            {
                Unsupported("The struct '" + type.Name + "' has no fields that can be translated", location);
            }

            if (UsesIfdef && symbol.Length > 0)
            {
                _structs.Raw("#ifdef " + symbol);
            }

            _structs.Line("struct " + name);
            _structs.Line("{");
            _structs.Indent++;
            foreach (string line in lines)
            {
                _structs.Line(line);
            }

            _structs.Indent--;
            _structs.Line(IsHlsl ? "};" : "}");
            if (UsesIfdef && symbol.Length > 0)
            {
                _structs.Raw("#endif");
            }

            _structs.Line(string.Empty);
            return name;
        }

        /// <summary>
        /// Returns the declaration of a structure or constant buffer member without the trailing separator: HLSL <c>T name</c> or
        /// <c>T name[n]</c>, WGSL <c>name : T</c> or <c>name : array&lt;T, n&gt;</c>.
        /// </summary>
        public string FieldDeclaration(IFieldSymbol field, ShaderType type, string name, Location? location)
        {
            if (type.Kind != ShaderTypeKind.FixedArray)
            {
                string typeName = TypeName(type, location);
                return IsHlsl ? typeName + " " + name : name + " : " + typeName;
            }

            int length = ArrayLength(field);
            if (length <= 0)
            {
                Unsupported("The GpuArray<T> field '" + field.Name + "' requires [ArrayLength(n)] with a positive length", location);
                length = 1;
            }

            ShaderType element = type.Element!;
            if (!element.IsValue)
            {
                Unsupported("GpuArray<T> elements must be shader value types", location);
            }

            string elementName = TypeName(element, location);
            string count = length.ToString(CultureInfo.InvariantCulture);
            return IsHlsl ? elementName + " " + name + "[" + count + "]" : name + " : array<" + elementName + ", " + count + ">";
        }

        public static int ArrayLength(IFieldSymbol field)
        {
            AttributeData? attribute = TranslationContext.GetAttribute(field, "ArrayLengthAttribute");
            return attribute?.ConstructorArguments.Length > 0 && attribute.ConstructorArguments[0].Value is int length ? length : 0;
        }

        public static List<IFieldSymbol> InstanceFields(ITypeSymbol type) =>
            type.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic && !f.IsConst && !f.IsImplicitlyDeclared).ToList();

        public string FieldName(IFieldSymbol field) => ReservedNames.Mangle(field.Name, Language);

        private Dictionary<IFieldSymbol, IoField> ComputeIo(List<IFieldSymbol> fields)
        {
            var result = new Dictionary<IFieldSymbol, IoField>(SymbolEqualityComparer.Default);
            int varying = 0;
            int vertexInput = 0;
            foreach (IFieldSymbol field in fields)
            {
                var io = new IoField();
                ShaderType type = Context.Classify(field.Type);
                if (TranslationContext.GetAttribute(field, "VertexInputAttribute") is { } vertexInputAttribute)
                {
                    string semantic = vertexInputAttribute.ConstructorArguments[0].Value as string ?? "TEXCOORD";
                    int index = vertexInputAttribute.ConstructorArguments.Length > 1 && vertexInputAttribute.ConstructorArguments[1].Value is int i ? i : 0;
                    int location = vertexInput;
                    foreach (KeyValuePair<string, TypedConstant> named in vertexInputAttribute.NamedArguments)
                    {
                        if (named.Key == "Location" && named.Value.Value is int explicitLocation && explicitLocation >= 0)
                        {
                            location = explicitLocation;
                        }
                    }

                    vertexInput++;
                    io.HlslSemantic = semantic + index.ToString(CultureInfo.InvariantCulture);
                    io.WgslAttribute = "@location(" + location.ToString(CultureInfo.InvariantCulture) + ")";
                }
                else if (TranslationContext.HasAttribute(field, "SvPositionAttribute"))
                {
                    io.HlslSemantic = "SV_POSITION";
                    io.WgslAttribute = "@builtin(position)";
                }
                else if (TranslationContext.GetAttribute(field, "SvTargetAttribute") is { } targetAttribute)
                {
                    int index = targetAttribute.ConstructorArguments.Length > 0 && targetAttribute.ConstructorArguments[0].Value is int i ? i : 0;
                    io.HlslSemantic = "SV_TARGET" + index.ToString(CultureInfo.InvariantCulture);
                    io.WgslAttribute = "@location(" + index.ToString(CultureInfo.InvariantCulture) + ")";
                }
                else
                {
                    io.HlslSemantic = "TEXCOORD" + varying.ToString(CultureInfo.InvariantCulture);
                    io.WgslAttribute = "@location(" + varying.ToString(CultureInfo.InvariantCulture) + ")";
                    io.Flat = type.IsInteger || TranslationContext.HasAttribute(field, "NoInterpolationAttribute");
                    io.NoPerspective = !io.Flat && TranslationContext.HasAttribute(field, "NoPerspectiveAttribute");
                    varying++;
                }

                result[field] = io;
            }

            return result;
        }

        // ---------------------------------------------------------------- globals

        public GlobalInfo? RequestGlobal(IFieldSymbol field, Location? location)
        {
            field = field.OriginalDefinition;
            if (_globalMap.TryGetValue(field, out GlobalInfo? existing))
            {
                return existing;
            }

            if (!Context.IsShaderCodeContainer(field.ContainingType))
            {
                Unsupported("The static field '" + field.ToDisplayString() + "' is not declared in the shader class or a [ShaderModule] class", location);
                return null;
            }

            if (ExternalPath(field.ContainingType) is { } externalPath)
            {
                GlobalInfo external = ExternalGlobal(field, location);
                Include(externalPath);
                _globalMap[field] = external;
                return external;
            }

            if (!_globalsInProgress.Add(field))
            {
                Unsupported("The static field '" + field.Name + "' has a recursive initializer", location);
                return null;
            }

            ShaderType type = Context.Classify(field.Type);
            Location? declaration = field.Locations.FirstOrDefault() ?? location;
            string symbol = Ifdef(field);
            if (symbol.Length > 0 && !UsesIfdef)
            {
                WgslUnsupported("The field '" + field.Name + "' is only defined when '" + symbol + "' is defined, and WGSL treats every define as undefined", location);
            }

            bool isConstantBuffer = TranslationContext.HasAttribute(field, "ConstantBufferAttribute")
                || TranslationContext.HasAttribute(field.Type, "ConstantBufferAttribute");
            GlobalInfo info;
            var writer = new SourceWriter();
            if (isConstantBuffer)
            {
                info = EmitConstantBuffer(field, type, declaration, writer);
            }
            else if (type.IsResource)
            {
                info = EmitResource(field, type, declaration, writer);
            }
            else if (field.IsConst || (field.IsReadOnly && FieldInitializer(field) is not null))
            {
                info = EmitConstant(field, type, declaration, writer, GlobalKind.Constant);
            }
            else if (type.IsValue)
            {
                info = EmitConstant(field, type, declaration, writer, GlobalKind.Private);
            }
            else
            {
                Unsupported("The static field '" + field.Name + "' has a type that cannot be used in shader code", declaration);
                info = new GlobalInfo(GlobalKind.Private, ReservedNames.Mangle(field.Name, Language), type);
            }

            _globalMap[field] = info;
            if (UsesIfdef && symbol.Length > 0)
            {
                _globals.Raw("#ifdef " + symbol);
            }

            _globals.Append(writer);
            if (UsesIfdef && symbol.Length > 0)
            {
                _globals.Raw("#endif");
            }

            return info;
        }

        /// <summary>
        /// Describes a static field declared by another source module, which the current output includes instead of emitting.
        /// </summary>
        private GlobalInfo ExternalGlobal(IFieldSymbol field, Location? location)
        {
            ShaderType type = Context.Classify(field.Type);
            string name = ReservedNames.Mangle(field.Name, Language);
            bool hasBinding = TryGetShaderBinding(field, out ShaderBindingSpec spec);
            if (IsConstantBufferField(field))
            {
                if (!hasBinding)
                {
                    Unsupported("The constant buffer '" + field.Name + "' has no [ShaderBinding] attribute", location);
                }

                var info = new GlobalInfo(GlobalKind.ConstantBuffer, name, type);
                if (type.Kind == ShaderTypeKind.Struct)
                {
                    if (IsWgsl)
                    {
                        RequestStruct(type.Symbol, location);
                        RecordWgslBinding(field, kind: 0, sampleType: 0);
                    }

                    foreach (IFieldSymbol member in InstanceFields(type.Symbol))
                    {
                        info.Members[member.OriginalDefinition] = ReservedNames.Mangle(member.Name, Language);
                    }
                }

                return info;
            }

            if (type.IsResource)
            {
                if (!hasBinding)
                {
                    Unsupported("The resource '" + field.Name + "' has no [ShaderBinding] attribute", location);
                }
                else if (IsHlsl && !string.IsNullOrEmpty(spec.BindlessIndexField))
                {
                    string tableName = BindlessTableName(type, spec.Space, location, out _, out _);
                    string hlslIndex = ResolveBindlessIndexExpression(field, spec.BindlessIndexField!, location, requestCbuffers: false);
                    return new GlobalInfo(GlobalKind.Resource, tableName + "[NonUniformResourceIndex(" + hlslIndex + ")]", type);
                }
                else if (IsHlsl && type.Kind == ShaderTypeKind.Bindless)
                {
                    return new GlobalInfo(GlobalKind.Resource, BindlessTableName(type.Element!, spec.Space, location, out _, out _), type);
                }
                else if (IsHlsl && type.Kind is ShaderTypeKind.Sampler or ShaderTypeKind.ComparisonSampler)
                {
                    string canonical = CanonicalExternalHlslSamplerName(field, spec);
                    return new GlobalInfo(GlobalKind.Resource, canonical, type);
                }
                else if (IsWgsl)
                {
                    RecordResourceWgslBinding(field, type);
                }

                return new GlobalInfo(GlobalKind.Resource, name, type);
            }

            bool constant = field.IsConst || (field.IsReadOnly && FieldInitializer(field) is not null);
            return new GlobalInfo(constant ? GlobalKind.Constant : GlobalKind.Private, name, type);
        }

        private string CanonicalExternalHlslSamplerName(IFieldSymbol field, ShaderBindingSpec spec)
        {
            int reg = spec.Register >= 0 ? spec.Register : spec.Slot;
            if (field.ContainingType is { } owner)
            {
                foreach (ISymbol member in owner.GetMembers())
                {
                    if (member is not IFieldSymbol { IsStatic: true, IsImplicitlyDeclared: false } candidate)
                    {
                        continue;
                    }

                    ShaderType candidateType = Context.Classify(candidate.Type);
                    if (candidateType.Kind is not (ShaderTypeKind.Sampler or ShaderTypeKind.ComparisonSampler))
                    {
                        continue;
                    }

                    if (!TryGetShaderBinding(candidate, out ShaderBindingSpec candidateSpec))
                    {
                        continue;
                    }

                    int candidateReg = candidateSpec.Register >= 0 ? candidateSpec.Register : candidateSpec.Slot;
                    if (candidateReg == reg && candidateSpec.Space == spec.Space)
                    {
                        return ReservedNames.Mangle(candidate.Name, Language);
                    }
                }
            }

            return ReservedNames.Mangle(field.Name, Language);
        }

        private GlobalInfo EmitConstantBuffer(IFieldSymbol field, ShaderType type, Location? location, SourceWriter writer)
        {
            var info = new GlobalInfo(GlobalKind.ConstantBuffer, MemberName(field, field.Name), type);
            if (type.Kind != ShaderTypeKind.Struct)
            {
                Unsupported("A [ConstantBuffer] field must have a struct type", location);
                return info;
            }

            LayoutChecker.Check(this, type.Symbol, location);
            if (IsHlsl)
            {
                string register = HlslRegister(field, "b");
                AttributeData? privateWhen = TranslationContext.GetAttribute(field, "PrivateWhenDefinedAttribute");
                string privateSymbol = privateWhen?.ConstructorArguments.Length > 0
                    ? privateWhen.ConstructorArguments[0].Value as string ?? string.Empty : string.Empty;
                var privateMembers = new SourceWriter();
                if (privateSymbol.Length > 0)
                {
                    writer.Raw("#ifndef " + privateSymbol);
                }

                writer.Line("cbuffer " + MemberName(field, type.Symbol.Name) + register);
                writer.Line("{");
                writer.Indent++;
                foreach (IFieldSymbol member in InstanceFields(type.Symbol))
                {
                    Location? memberLocation = member.Locations.FirstOrDefault() ?? location;
                    string memberName = MemberName(field, member.Name);
                    info.Members[member.OriginalDefinition] = memberName;
                    string declaration = FieldDeclaration(member, Context.Classify(member.Type), memberName, memberLocation) + ";";
                    writer.Line(declaration);
                    privateMembers.Line("static " + declaration);
                }

                writer.Indent--;
                writer.Line("};");
                if (privateSymbol.Length > 0)
                {
                    writer.Raw("#else");
                    writer.Append(privateMembers);
                    writer.Raw("#endif");
                }

                writer.Line(string.Empty);
            }
            else
            {
                string structName = RequestStruct(type.Symbol, location);
                writer.Line(WgslBinding(field, location) + "var<uniform> " + info.Name + " : " + structName + ";");
                RecordWgslBinding(field, kind: 0, sampleType: 0);
            }

            foreach (IFieldSymbol member in InstanceFields(type.Symbol))
            {
                if (TranslationContext.HasAttribute(member, "IfDefinedAttribute"))
                {
                    Context.Report("AIBOU020", "The constant buffer field '" + type.Symbol.Name + "." + member.Name + "' cannot be conditionally compiled with [IfDefined]; constant buffer layouts must not depend on defines", member.Locations.FirstOrDefault() ?? location);
                }
            }

            return info;
        }

        private GlobalInfo EmitResource(IFieldSymbol field, ShaderType type, Location? location, SourceWriter writer)
        {
            var info = new GlobalInfo(GlobalKind.Resource, MemberName(field, field.Name), type);
            ShaderType resource = type.Kind == ShaderTypeKind.Bindless ? type.Element! : type;
            if (type.Kind == ShaderTypeKind.Bindless && !resource.IsResource)
            {
                Unsupported("GpuBindlessArray<T> requires a resource element type", location);
                return info;
            }

            if (resource.Kind is ShaderTypeKind.StructuredBuffer or ShaderTypeKind.RwStructuredBuffer)
            {
                ShaderType element = resource.Element!;
                if (!element.IsValue)
                {
                    Unsupported("Structured buffer elements must be shader value types", location);
                }
            }

            bool hasBinding = TryGetShaderBinding(field, out ShaderBindingSpec spec);
            if (IsHlsl)
            {
                if (hasBinding && type.Kind == ShaderTypeKind.Bindless)
                {
                    return new GlobalInfo(GlobalKind.Resource, EnsureBindlessTable(resource, spec.Space, location), type);
                }

                if (hasBinding && !string.IsNullOrEmpty(spec.BindlessIndexField))
                {
                    string tableName = EnsureBindlessTable(resource, spec.Space, location);
                    string hlslIndex = ResolveBindlessIndexExpression(field, spec.BindlessIndexField!, location, requestCbuffers: true);
                    return new GlobalInfo(GlobalKind.Resource, tableName + "[NonUniformResourceIndex(" + hlslIndex + ")]", type);
                }

                if (hasBinding && resource.Kind is ShaderTypeKind.Sampler or ShaderTypeKind.ComparisonSampler)
                {
                    int reg = spec.Register >= 0 ? spec.Register : spec.Slot;
                    if (_hlslSamplers.TryGetValue((reg, spec.Space), out string? existingSampler))
                    {
                        return new GlobalInfo(GlobalKind.Resource, existingSampler, type);
                    }

                    _hlslSamplers[(reg, spec.Space)] = info.Name;
                }

                string registerClass = resource.Kind switch
                {
                    ShaderTypeKind.Sampler or ShaderTypeKind.ComparisonSampler => "s",
                    ShaderTypeKind.RwStructuredBuffer or ShaderTypeKind.RwTexture2D => "u",
                    _ => "t",
                };
                string suffix = type.Kind == ShaderTypeKind.Bindless ? "[]" : string.Empty;
                writer.Line(TypeName(type, location) + " " + info.Name + suffix + HlslRegister(field, registerClass) + ";");
                return info;
            }

            if (type.Kind == ShaderTypeKind.Bindless)
            {
                TypeName(type, location);
                return info;
            }

            if (resource.Kind == ShaderTypeKind.AccelerationStructure)
            {
                return new GlobalInfo(GlobalKind.Resource, "0u", type);
            }

            if (hasBinding && _wgslResourceNames.TryGetValue((spec.Group, spec.Slot), out string? existingResource))
            {
                return new GlobalInfo(GlobalKind.Resource, existingResource, type);
            }

            string binding = WgslBinding(field, location);
            if (hasBinding)
            {
                _wgslResourceNames[(spec.Group, spec.Slot)] = info.Name;
            }

            RecordResourceWgslBinding(field, resource);
            switch (resource.Kind)
            {
                case ShaderTypeKind.StructuredBuffer:
                    writer.Line(binding + "var<storage, read> " + info.Name + " : " + TypeName(type, location) + ";");
                    break;
                case ShaderTypeKind.RwStructuredBuffer:
                    string elementType = TypeName(type.Element!, location);
                    if (AtomicFields.Contains(field.OriginalDefinition))
                    {
                        elementType = "atomic<" + elementType + ">";
                    }

                    writer.Line(binding + "var<storage, read_write> " + info.Name + " : array<" + elementType + ">;");
                    break;
                default:
                    writer.Line(binding + "var " + info.Name + " : " + TypeName(type, location) + ";");
                    break;
            }

            return info;
        }

        private GlobalInfo EmitConstant(IFieldSymbol field, ShaderType type, Location? location, SourceWriter writer, GlobalKind kind)
        {
            var info = new GlobalInfo(kind, MemberName(field, field.Name), type);
            if (!type.IsValue)
            {
                Unsupported("The static field '" + field.Name + "' must have a shader value type", location);
                return info;
            }

            string typeName = TypeName(type, location);
            string? initializer = null;
            if (field.IsConst && field.HasConstantValue)
            {
                initializer = FunctionEmitter.FormatConstant(this, field.ConstantValue, type, location);
            }
            else if (FieldInitializer(field) is { } operation)
            {
                var emitter = new FunctionEmitter(this, null, Context.GetModel(operation.Syntax.SyntaxTree));
                initializer = emitter.TranslateInitializer(operation);
            }

            if (kind == GlobalKind.Constant)
            {
                writer.Line(IsHlsl
                    ? "static const " + typeName + " " + info.Name + " = " + initializer + ";"
                    : "const " + info.Name + " : " + typeName + " = " + initializer + ";");
            }
            else
            {
                string init = initializer is null ? string.Empty : " = " + initializer;
                if (TranslationContext.HasAttribute(field, "GroupSharedAttribute"))
                {
                    if (initializer is not null)
                    {
                        Unsupported("A [GroupShared] field cannot have an initializer", location);
                    }

                    writer.Line(IsHlsl ? "groupshared " + typeName + " " + info.Name + ";" : "var<workgroup> " + info.Name + " : " + typeName + ";");
                    return info;
                }

                writer.Line(IsHlsl ? "static " + typeName + " " + info.Name + init + ";" : "var<private> " + info.Name + " : " + typeName + init + ";");
            }

            return info;
        }

        private IOperation? FieldInitializer(IFieldSymbol field)
        {
            foreach (SyntaxReference reference in field.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax() is VariableDeclaratorSyntax { Initializer: { } initializer })
                {
                    SemanticModel model = Context.GetModel(initializer.SyntaxTree);
                    if (model.GetOperation(initializer) is IFieldInitializerOperation fieldInitializer)
                    {
                        return fieldInitializer.Value;
                    }
                }
            }

            return null;
        }

        public string RequestTextureDimensionsHelper(ShaderType texture, Location? location)
        {
            string elemType = texture.Element is not null ? TypeName(texture.Element, location) : "float4";
            string suffix = elemType.Replace("<", "_").Replace(">", "_").Replace(" ", "_");
            string name = "__aibou_tex_dims_" + suffix;
            if (_texDimsHelpers.Add(name))
            {
                _globals.Line("uint2 " + name + "(Texture2D<" + elemType + "> tex, uint mip)");
                _globals.Line("{");
                _globals.Indent++;
                _globals.Line("uint w, h, levels;");
                _globals.Line("tex.GetDimensions(mip, w, h, levels);");
                _globals.Line("return uint2(w, h);");
                _globals.Indent--;
                _globals.Line("}");
                _globals.Line(string.Empty);
            }

            return name;
        }

        public string RequestTextureMipCountHelper(ShaderType texture, Location? location)
        {
            string elemType = texture.Element is not null ? TypeName(texture.Element, location) : "float4";
            string suffix = elemType.Replace("<", "_").Replace(">", "_").Replace(" ", "_");
            string name = "__aibou_tex_mip_count_" + suffix;
            if (_texDimsHelpers.Add(name))
            {
                _globals.Line("uint " + name + "(Texture2D<" + elemType + "> tex)");
                _globals.Line("{");
                _globals.Indent++;
                _globals.Line("uint w, h, levels;");
                _globals.Line("tex.GetDimensions(0u, w, h, levels);");
                _globals.Line("return levels;");
                _globals.Indent--;
                _globals.Line("}");
                _globals.Line(string.Empty);
            }

            return name;
        }

        public string RequestTraceShadowRayHelper()
        {
            UsesRayTracing = true;
            const string name = "aibou_trace_shadow_ray";
            if (_texDimsHelpers.Add(name))
            {
                if (IsHlsl)
                {
                    _globals.Line("bool " + name + "(RaytracingAccelerationStructure tlas, float3 origin, float3 direction, float tMin, float tMax)");
                    _globals.Line("{");
                    _globals.Indent++;
                    _globals.Line("RayQuery<RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH | RAY_FLAG_SKIP_CLOSEST_HIT_SHADER> q;");
                    _globals.Line("RayDesc ray;");
                    _globals.Line("ray.Origin = origin;");
                    _globals.Line("ray.Direction = direction;");
                    _globals.Line("ray.TMin = tMin;");
                    _globals.Line("ray.TMax = tMax;");
                    _globals.Line("q.TraceRayInline(tlas, RAY_FLAG_NONE, 0xFFu, ray);");
                    _globals.Line("while (q.Proceed()) { }");
                    _globals.Line("return q.CommittedStatus() == COMMITTED_TRIANGLE_HIT;");
                    _globals.Indent--;
                    _globals.Line("}");
                    _globals.Line(string.Empty);
                }
                else
                {
                    _globals.Line("fn " + name + "(tlas : u32, origin : vec3<f32>, direction : vec3<f32>, tMin : f32, tMax : f32) -> bool");
                    _globals.Line("{");
                    _globals.Indent++;
                    _globals.Line("return false;");
                    _globals.Indent--;
                    _globals.Line("}");
                    _globals.Line(string.Empty);
                }
            }

            return name;
        }

        public string RequestTraceClosestHitRayHelper(ITypeSymbol hitType, Location? location)
        {
            UsesRayTracing = true;
            string hitStructName = RequestStruct(hitType, location);
            const string name = "aibou_trace_closest_hit_ray";
            if (_texDimsHelpers.Add(name))
            {
                if (IsHlsl)
                {
                    _globals.Line(hitStructName + " " + name + "(RaytracingAccelerationStructure tlas, float3 origin, float3 direction, float tMin, float tMax)");
                    _globals.Line("{");
                    _globals.Indent++;
                    _globals.Line("RayQuery<RAY_FLAG_NONE> q;");
                    _globals.Line("RayDesc ray;");
                    _globals.Line("ray.Origin = origin;");
                    _globals.Line("ray.Direction = direction;");
                    _globals.Line("ray.TMin = tMin;");
                    _globals.Line("ray.TMax = tMax;");
                    _globals.Line("q.TraceRayInline(tlas, RAY_FLAG_NONE, 0xFFu, ray);");
                    _globals.Line("while (q.Proceed()) { }");
                    _globals.Line(hitStructName + " hit = (" + hitStructName + ")0;");
                    _globals.Line("if (q.CommittedStatus() == COMMITTED_TRIANGLE_HIT)");
                    _globals.Line("{");
                    _globals.Indent++;
                    _globals.Line("hit.Hit = true;");
                    _globals.Line("hit.Distance = q.CommittedRayT();");
                    _globals.Line("hit.InstanceId = q.CommittedInstanceID();");
                    _globals.Line("hit.PrimitiveIndex = q.CommittedPrimitiveIndex();");
                    _globals.Line("hit.Barycentrics = q.CommittedTriangleBarycentrics();");
                    _globals.Indent--;
                    _globals.Line("}");
                    _globals.Line("return hit;");
                    _globals.Indent--;
                    _globals.Line("}");
                    _globals.Line(string.Empty);
                }
                else
                {
                    _globals.Line("fn " + name + "(tlas : u32, origin : vec3<f32>, direction : vec3<f32>, tMin : f32, tMax : f32) -> " + hitStructName);
                    _globals.Line("{");
                    _globals.Indent++;
                    _globals.Line("var hit : " + hitStructName + ";");
                    _globals.Line("return hit;");
                    _globals.Indent--;
                    _globals.Line("}");
                    _globals.Line(string.Empty);
                }
            }

            return name;
        }

        private readonly struct ShaderBindingSpec
        {
            public ShaderBindingSpec(int group, int slot, int register, int space, bool dynamicOffset, int sampleType, int samplerType, string? bindlessIndexField)
            {
                Group = group;
                Slot = slot;
                Register = register;
                Space = space;
                DynamicOffset = dynamicOffset;
                SampleType = sampleType;
                SamplerType = samplerType;
                BindlessIndexField = bindlessIndexField;
            }

            public int Group { get; }

            public int Slot { get; }

            public int Register { get; }

            public int Space { get; }

            public bool DynamicOffset { get; }

            public int SampleType { get; }

            public int SamplerType { get; }

            public string? BindlessIndexField { get; }
        }

        private static bool TryGetShaderBinding(IFieldSymbol field, out ShaderBindingSpec spec)
        {
            AttributeData? attribute = TranslationContext.GetAttribute(field, "ShaderBindingAttribute");
            if (attribute is null || attribute.ConstructorArguments.Length < 2)
            {
                spec = default;
                return false;
            }

            int group = attribute.ConstructorArguments[0].Value is int g ? g : 0;
            int slot = attribute.ConstructorArguments[1].Value is int s ? s : 0;
            int register = -1;
            int space = 0;
            bool dynamicOffset = false;
            int sampleType = 0;
            int samplerType = 0;
            string? bindlessIndexField = null;

            foreach (KeyValuePair<string, TypedConstant> named in attribute.NamedArguments)
            {
                switch (named.Key)
                {
                    case "Register" when named.Value.Value is int r:
                        register = r;
                        break;
                    case "Space" when named.Value.Value is int sp:
                        space = sp;
                        break;
                    case "DynamicOffset" when named.Value.Value is bool dyn:
                        dynamicOffset = dyn;
                        break;
                    case "SampleType" when named.Value.Value is int st:
                        sampleType = st;
                        break;
                    case "SamplerType" when named.Value.Value is int smt:
                        samplerType = smt;
                        break;
                    case "BindlessIndexField" when named.Value.Value is string bif && bif.Length > 0:
                        bindlessIndexField = bif;
                        break;
                }
            }

            spec = new ShaderBindingSpec(group, slot, register, space, dynamicOffset, sampleType, samplerType, bindlessIndexField);
            return true;
        }

        private string BindlessTableName(ShaderType resource, int specSpace, Location? location, out string hlslElementType, out int bindlessSpace)
        {
            bindlessSpace = specSpace > 0 ? specSpace : 1;
            if (resource.Kind == ShaderTypeKind.DepthTexture2D)
            {
                hlslElementType = "Texture2D<float4>";
                return bindlessSpace == 1 ? "BindlessTextures" : "BindlessTextures_space" + bindlessSpace.ToString(CultureInfo.InvariantCulture);
            }

            if (resource.Kind == ShaderTypeKind.Texture2D)
            {
                string inner = TypeName(resource.Element!, location);
                hlslElementType = "Texture2D<" + inner + ">";
                if (inner == "float4")
                {
                    return bindlessSpace == 1 ? "BindlessTextures" : "BindlessTextures_space" + bindlessSpace.ToString(CultureInfo.InvariantCulture);
                }

                return "BindlessTextures_" + inner + (bindlessSpace == 1 ? string.Empty : "_space" + bindlessSpace.ToString(CultureInfo.InvariantCulture));
            }

            if (resource.Kind == ShaderTypeKind.StructuredBuffer)
            {
                string inner = TypeName(resource.Element!, location);
                hlslElementType = "StructuredBuffer<" + inner + ">";
                return "BindlessBuffers_" + inner + (bindlessSpace == 1 ? string.Empty : "_space" + bindlessSpace.ToString(CultureInfo.InvariantCulture));
            }

            if (resource.Kind == ShaderTypeKind.AccelerationStructure)
            {
                hlslElementType = "RaytracingAccelerationStructure";
                return "BindlessAccel_space" + bindlessSpace.ToString(CultureInfo.InvariantCulture);
            }

            if (resource.Kind == ShaderTypeKind.RwTexture2D)
            {
                string inner = TypeName(resource.Element!, location);
                hlslElementType = "RWTexture2D<" + inner + ">";
                return "BindlessRwTextures_" + inner + "_space" + bindlessSpace.ToString(CultureInfo.InvariantCulture);
            }

            hlslElementType = TypeName(resource, location);
            return "BindlessResources_space" + bindlessSpace.ToString(CultureInfo.InvariantCulture);
        }

        private string EnsureBindlessTable(ShaderType resource, int specSpace, Location? location)
        {
            string tableName = BindlessTableName(resource, specSpace, location, out string hlslElementType, out int bindlessSpace);
            if (_bindlessTables.TryGetValue((hlslElementType, bindlessSpace), out string? existing))
            {
                return existing;
            }

            _bindlessTables[(hlslElementType, bindlessSpace)] = tableName;
            string registerPrefix = resource.Kind is ShaderTypeKind.RwStructuredBuffer or ShaderTypeKind.RwTexture2D ? "u" : "t";
            // Included modules can declare the same table, so the declaration is guarded.
            string guard = "AIBOU_TABLE_" + tableName;
            _globals.Raw("#ifndef " + guard);
            _globals.Raw("#define " + guard);
            _globals.Line(hlslElementType + " " + tableName + "[] : register(" + registerPrefix + "0, space" + bindlessSpace.ToString(CultureInfo.InvariantCulture) + ");");
            _globals.Raw("#endif");
            return tableName;
        }

        private string ResolveBindlessIndexExpression(IFieldSymbol resourceField, string expr, Location? location, bool requestCbuffers)
        {
            string result = expr;
            INamedTypeSymbol? owner = resourceField.ContainingType;
            if (owner is null)
            {
                return result;
            }

            foreach (IFieldSymbol candidate in owner.GetMembers().OfType<IFieldSymbol>())
            {
                if (!candidate.IsStatic || !IsConstantBufferField(candidate))
                {
                    continue;
                }

                string prefix = candidate.Name + ".";
                if (result.IndexOf(prefix, StringComparison.Ordinal) < 0)
                {
                    continue;
                }

                GlobalInfo? cbInfo = requestCbuffers ? RequestGlobal(candidate, location) : null;
                result = ReplaceCbufferAccess(result, candidate, cbInfo);
            }

            return result;
        }

        private static string ReplaceCbufferAccess(string text, IFieldSymbol cbField, GlobalInfo? cbInfo)
        {
            string prefix = cbField.Name + ".";
            List<IFieldSymbol> members = InstanceFields(cbField.Type);
            var sb = new System.Text.StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                int idx = text.IndexOf(prefix, i, StringComparison.Ordinal);
                if (idx < 0)
                {
                    sb.Append(text, i, text.Length - i);
                    break;
                }

                bool validBoundary = idx == 0 || !(char.IsLetterOrDigit(text[idx - 1]) || text[idx - 1] == '_');
                if (!validBoundary)
                {
                    sb.Append(text, i, idx - i + 1);
                    i = idx + 1;
                    continue;
                }

                sb.Append(text, i, idx - i);
                int memberStart = idx + prefix.Length;
                int memberEnd = memberStart;
                while (memberEnd < text.Length && (char.IsLetterOrDigit(text[memberEnd]) || text[memberEnd] == '_'))
                {
                    memberEnd++;
                }

                string memberName = text.Substring(memberStart, memberEnd - memberStart);
                string replacement = ReservedNames.Mangle(memberName, ShaderLanguage.Hlsl);
                foreach (IFieldSymbol member in members)
                {
                    if (member.Name == memberName)
                    {
                        if (cbInfo is not null && cbInfo.Members.TryGetValue(member.OriginalDefinition, out string? mapped))
                        {
                            replacement = mapped;
                        }

                        break;
                    }
                }

                sb.Append(replacement);
                i = memberEnd;
            }

            return sb.ToString();
        }

        private string HlslRegister(IFieldSymbol field, string registerClass)
        {
            if (!TryGetShaderBinding(field, out ShaderBindingSpec spec))
            {
                return string.Empty;
            }

            int register = spec.Register >= 0 ? spec.Register : spec.Slot;
            return " : register(" + registerClass + register.ToString(CultureInfo.InvariantCulture) + ", space" + spec.Space.ToString(CultureInfo.InvariantCulture) + ")";
        }

        private string WgslBinding(IFieldSymbol field, Location? location)
        {
            if (!TryGetShaderBinding(field, out ShaderBindingSpec spec))
            {
                WgslUnsupported("The resource '" + field.Name + "' is used in WGSL but has no [ShaderBinding(group, slot)]", location);
                return string.Empty;
            }

            return "@group(" + spec.Group.ToString(CultureInfo.InvariantCulture) + ") @binding(" + spec.Slot.ToString(CultureInfo.InvariantCulture) + ") ";
        }

        private void RecordResourceWgslBinding(IFieldSymbol field, ShaderType resource)
        {
            if (resource.Kind == ShaderTypeKind.Bindless && resource.Element is not null)
            {
                resource = resource.Element;
            }

            int kind;
            int sampleType = 0;
            int samplerType = 0;
            switch (resource.Kind)
            {
                case ShaderTypeKind.StructuredBuffer:
                    kind = 1;
                    break;
                case ShaderTypeKind.RwStructuredBuffer:
                    kind = 2;
                    break;
                case ShaderTypeKind.Texture2D:
                    kind = 3;
                    sampleType = resource.Scalar switch
                    {
                        ShaderTypeKind.Int => 4,
                        ShaderTypeKind.UInt => 5,
                        _ => 1,
                    };
                    break;
                case ShaderTypeKind.DepthTexture2D:
                    kind = 4;
                    sampleType = 3;
                    break;
                case ShaderTypeKind.Sampler:
                    kind = 5;
                    samplerType = 1;
                    break;
                case ShaderTypeKind.ComparisonSampler:
                    kind = 6;
                    samplerType = 3;
                    break;
                default:
                    return;
            }

            RecordWgslBinding(field, kind, sampleType, samplerType);
        }

        private void RecordWgslBinding(IFieldSymbol field, int kind, int sampleType, int samplerType = 0)
        {
            if (!TryGetShaderBinding(field, out ShaderBindingSpec spec))
            {
                return;
            }

            if (spec.SampleType != 0)
            {
                sampleType = spec.SampleType;
            }

            if (spec.SamplerType != 0)
            {
                samplerType = spec.SamplerType;
            }

            _bindings[(spec.Group, spec.Slot)] = new BindingInfo(spec.Group, spec.Slot, kind, sampleType, samplerType, Visibility: 3, spec.DynamicOffset);
        }

        // ---------------------------------------------------------------- functions

        public string RequestFunction(IMethodSymbol method, Location? location)
        {
            method = method.OriginalDefinition;
            if (_functionNames.TryGetValue(method, out string? existing))
            {
                if (_functionsInProgress.Contains(method))
                {
                    Unsupported("Recursive call to '" + method.Name + "'; shader functions cannot be recursive", location);
                }

                return existing;
            }

            if (IsEntry(method))
            {
                Unsupported("The entry point '" + method.Name + "' cannot be called from shader code", location);
                return method.Name;
            }

            if (!method.IsStatic || !Context.IsShaderCodeContainer(method.ContainingType) || method.IsGenericMethod)
            {
                Unsupported("The method '" + method.ToDisplayString() + "' cannot be called from shader code; only static methods of the shader class, [ShaderModule] classes, ShaderMath and resource types are supported", location);
                return "error";
            }

            // Referenced assemblies expose generated source properties, not Roslyn method bodies.
            if (method.DeclaringSyntaxReferences.Length == 0)
            {
                string sourcePropertyName = IsHlsl ? "Hlsl" : "Wgsl";
                if (TranslationContext.SourceModulePath(method.ContainingType, Language) is not { } path)
                {
                    Unsupported("Referenced shader module must publish self-contained source for this target", location);
                    return "error";
                }

                IFieldSymbol? sourceField = method.ContainingType.GetMembers(sourcePropertyName)
                    .OfType<IFieldSymbol>()
                    .FirstOrDefault();
                if (sourceField?.ConstantValue is string { Length: > 0 } source)
                {
                    if (source.IndexOf("#include", StringComparison.Ordinal) >= 0)
                    {
                        Unsupported("Referenced shader module must publish self-contained source for this target", location);
                        return "error";
                    }

                    _referencedModules[path] = source.Replace("#pragma once", string.Empty);
                }
                else
                {
                    IPropertySymbol? sourceProperty = method.ContainingType.GetMembers(sourcePropertyName)
                        .OfType<IPropertySymbol>()
                        .FirstOrDefault(property =>
                            property.IsStatic &&
                            property.GetMethod is { DeclaredAccessibility: Accessibility.Public });
                    if (sourceProperty is null)
                    {
                        Unsupported("Referenced shader module must publish self-contained source for this target", location);
                        return "error";
                    }

                    if (!_referencedModules.ContainsKey(path))
                    {
                        string marker = "__AIBOU_SHADER_MODULE_SOURCE_" + _sourceReferences.Count.ToString(CultureInfo.InvariantCulture) + "__";
                        _referencedModules[path] = marker;
                        _sourceReferences.Add(new ShaderSourceReference(
                            marker,
                            method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                            sourcePropertyName));
                    }
                }

                return _functionNames[method] = ReservedNames.Mangle(method.Name, Language);
            }

            if (ExternalPath(method.ContainingType) is { } externalPath)
            {
                Include(externalPath);
                string externalName = ReservedNames.Mangle(method.Name, Language);
                _functionNames[method] = externalName;
                return externalName;
            }

            string symbol = Ifdef(method);
            if (symbol.Length > 0 && !UsesIfdef)
            {
                WgslUnsupported("The method '" + method.Name + "' is only defined when '" + symbol + "' is defined, and WGSL treats every define as undefined", location);
            }

            string name = MemberName(method, method.Name);
            _functionNames[method] = name;
            _functionsInProgress.Add(method);
            SourceWriter? body = EmitMethod(method, name, isEntry: false);
            _functionsInProgress.Remove(method);
            if (body is not null)
            {
                string? evaluatorDefine = TranslationContext.HasAttribute(method, "SurfaceEvaluatorAttribute")
                    ? "AIBOU_SURFACE_EVALUATOR"
                    : TranslationContext.HasAttribute(method, "LightEvaluatorAttribute")
                        ? "AIBOU_LIGHT_EVALUATOR"
                        : TranslationContext.HasAttribute(method, "SurfaceLightingAttribute")
                            ? "AIBOU_SURFACE_LIGHTING"
                            : null;
                if (evaluatorDefine is not null)
                {
                    _functions.Raw("#ifdef " + evaluatorDefine);
                }

                if (UsesIfdef && symbol.Length > 0)
                {
                    _functions.Raw("#ifdef " + symbol);
                }

                _functions.Append(body);
                if (UsesIfdef && symbol.Length > 0)
                {
                    _functions.Raw("#endif");
                }

                if (evaluatorDefine is not null)
                {
                    _functions.Raw("#endif");
                }
            }

            return name;
        }

        private void EmitEntry(IMethodSymbol entry)
        {
            _functionNames[entry] = entry.Name;
            _functionsInProgress.Add(entry);
            SourceWriter? body = EmitMethod(entry, entry.Name, isEntry: true);
            _functionsInProgress.Remove(entry);
            if (body is not null)
            {
                _functions.Append(body);
            }
        }

        private SourceWriter? EmitMethod(IMethodSymbol method, string name, bool isEntry)
        {
            SyntaxNode? syntax = method.DeclaringSyntaxReferences[0].GetSyntax();
            if (syntax is not MethodDeclarationSyntax declaration)
            {
                Unsupported("The method '" + method.Name + "' has no translatable body", method.Locations.FirstOrDefault());
                return null;
            }

            SemanticModel model = Context.GetModel(declaration.SyntaxTree);
            var emitter = new FunctionEmitter(this, method, model);
            return emitter.EmitFunction(declaration, name, isEntry);
        }
    }
}
