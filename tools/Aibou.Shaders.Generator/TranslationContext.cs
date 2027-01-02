using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Aibou.Shaders.Generator
{
    internal enum ShaderLanguage
    {
        Hlsl,
        Wgsl,
    }

    internal enum ShaderTypeKind
    {
        Unsupported,
        Void,
        Bool,
        Float,
        Int,
        UInt,
        ULong,
        Vector,
        Matrix,
        Struct,
        Texture2D,
        DepthTexture2D,
        RwTexture2D,
        Sampler,
        ComparisonSampler,
        StructuredBuffer,
        RwStructuredBuffer,
        AccelerationStructure,
        Bindless,
        Span,
        FixedArray,
    }

    /// <summary>
    /// The shader-language classification of a C# type.
    /// </summary>
    internal sealed class ShaderType
    {
        public ShaderType(ShaderTypeKind kind, ITypeSymbol symbol, ShaderTypeKind scalar = ShaderTypeKind.Unsupported, int size = 0, ShaderType? element = null)
        {
            Kind = kind;
            Symbol = symbol;
            Scalar = scalar;
            Size = size;
            Element = element;
        }

        public ShaderTypeKind Kind { get; }

        public ITypeSymbol Symbol { get; }

        /// <summary>The component kind of a vector or matrix (or the kind itself for scalars).</summary>
        public ShaderTypeKind Scalar { get; }

        /// <summary>The component count of a vector, or the dimension of a square matrix.</summary>
        public int Size { get; }

        public ShaderType? Element { get; }

        public bool IsScalar => Kind is ShaderTypeKind.Bool or ShaderTypeKind.Float or ShaderTypeKind.Int or ShaderTypeKind.UInt or ShaderTypeKind.ULong;

        public bool IsNumericValue => IsScalar || Kind is ShaderTypeKind.Vector or ShaderTypeKind.Matrix;

        public bool IsValue => IsNumericValue || Kind == ShaderTypeKind.Struct;

        public bool IsResource => Kind is ShaderTypeKind.Texture2D or ShaderTypeKind.DepthTexture2D or ShaderTypeKind.RwTexture2D or ShaderTypeKind.Sampler
            or ShaderTypeKind.ComparisonSampler or ShaderTypeKind.StructuredBuffer or ShaderTypeKind.RwStructuredBuffer or ShaderTypeKind.AccelerationStructure or ShaderTypeKind.Bindless;

        public bool IsInteger => Scalar is ShaderTypeKind.Int or ShaderTypeKind.UInt or ShaderTypeKind.ULong;
    }

    /// <summary>
    /// Shared state for translating one shader class: well-known symbols, type classification, and diagnostics.
    /// </summary>
    internal sealed class TranslationContext
    {
        private readonly Dictionary<ITypeSymbol, ShaderType> _types = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<SyntaxTree, SemanticModel> _models = new();
        private readonly List<DiagnosticInfo> _diagnostics = new();
        private readonly HashSet<string> _diagnosticKeys = new(StringComparer.Ordinal);

        public TranslationContext(Compilation compilation, INamedTypeSymbol shaderType)
        {
            Compilation = compilation;
            ShaderClass = shaderType;
            ShaderMath = compilation.GetTypeByMetadataName("Aibou.Shaders.ShaderMath");
            ShaderDefines = compilation.GetTypeByMetadataName("Aibou.Shaders.ShaderDefines");
            GpuInterlocked = compilation.GetTypeByMetadataName("Aibou.Shaders.GpuInterlocked");
        }

        public Compilation Compilation { get; }

        public INamedTypeSymbol ShaderClass { get; }

        public INamedTypeSymbol? ShaderMath { get; }

        public INamedTypeSymbol? ShaderDefines { get; }

        public INamedTypeSymbol? GpuInterlocked { get; }

        public IReadOnlyList<DiagnosticInfo> Diagnostics => _diagnostics;

        public void Report(string id, string message, Location? location)
        {
            DiagnosticInfo info = DiagnosticInfo.Create(id, message, location);
            if (_diagnosticKeys.Add(info.Key))
            {
                _diagnostics.Add(info);
            }
        }

        public void AddRange(IEnumerable<DiagnosticInfo> diagnostics)
        {
            foreach (DiagnosticInfo info in diagnostics)
            {
                if (_diagnosticKeys.Add(info.Key))
                {
                    _diagnostics.Add(info);
                }
            }
        }

        public SemanticModel GetModel(SyntaxTree tree)
        {
            if (!_models.TryGetValue(tree, out SemanticModel? model))
            {
#pragma warning disable RS1030 // The generator needs semantic models for helper methods declared in other files.
                model = Compilation.GetSemanticModel(tree);
#pragma warning restore RS1030
                _models[tree] = model;
            }

            return model;
        }

        public static bool IsInShadersNamespace(ISymbol symbol)
        {
            INamespaceSymbol? ns = symbol.ContainingNamespace;
            return ns is not null && ns.Name == "Shaders" && ns.ContainingNamespace is { Name: "Aibou" } parent && parent.ContainingNamespace is { IsGlobalNamespace: true };
        }

        public static bool HasAttribute(ISymbol symbol, string name) => GetAttribute(symbol, name) is not null;

        public static AttributeData? GetAttribute(ISymbol symbol, string name)
        {
            foreach (AttributeData attribute in symbol.GetAttributes())
            {
                INamedTypeSymbol? cls = attribute.AttributeClass;
                if (cls is not null && cls.Name == name && IsInShadersNamespace(cls))
                {
                    return attribute;
                }
            }

            return null;
        }

        public static AttributeData? GetReturnAttribute(IMethodSymbol method, string name)
        {
            foreach (AttributeData attribute in method.GetReturnTypeAttributes())
            {
                INamedTypeSymbol? cls = attribute.AttributeClass;
                if (cls is not null && cls.Name == name && IsInShadersNamespace(cls))
                {
                    return attribute;
                }
            }

            return null;
        }

        public bool IsShaderCodeContainer(INamedTypeSymbol? type)
        {
            if (type is null)
            {
                return false;
            }

            if (SymbolEqualityComparer.Default.Equals(type, ShaderClass))
            {
                return true;
            }

            return HasAttribute(type, "ShaderModuleAttribute");
        }

        /// <summary>
        /// Returns the logical path of the include file that a <c>[ShaderModule]</c> source module publishes for a language.
        /// </summary>
        public static string? SourceModulePath(INamedTypeSymbol? type, ShaderLanguage language)
        {
            if (type is null)
            {
                return null;
            }

            AttributeData? attribute = GetAttribute(type, "ShaderModuleAttribute");
            if (attribute is null)
            {
                return null;
            }

            return attribute.ConstructorArguments.Length > 0 &&
                attribute.ConstructorArguments[0].Value is string path && !string.IsNullOrWhiteSpace(path)
                ? VirtualPath(path, language, module: true)
                : null;
        }

        public static string VirtualPath(string logicalPath, ShaderLanguage language, bool module) =>
            (language == ShaderLanguage.Hlsl ? "Hlsl/" : "Wgsl/") +
            logicalPath.Trim().Trim('/') +
            (module
                ? (language == ShaderLanguage.Hlsl ? ".hlsli" : ".wgsli")
                : (language == ShaderLanguage.Hlsl ? ".hlsl" : ".wgsl"));

        /// <summary>
        /// Returns the top-level shader names declared by every source module of the compilation for a language. Templates and
        /// source modules reserve these names so that their own declarations never collide with included declarations.
        /// </summary>
        public HashSet<string> SourceModuleNames(ShaderLanguage language)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<INamespaceOrTypeSymbol>();
            pending.Push(Compilation.Assembly.GlobalNamespace);
            while (pending.Count > 0)
            {
                INamespaceOrTypeSymbol current = pending.Pop();
                if (current is INamespaceSymbol ns)
                {
                    foreach (INamespaceOrTypeSymbol member in ns.GetMembers())
                    {
                        pending.Push(member);
                    }

                    continue;
                }

                if (current is not INamedTypeSymbol type || SourceModulePath(type, language) is null)
                {
                    continue;
                }

                foreach (ISymbol member in type.GetMembers())
                {
                    switch (member)
                    {
                        case INamedTypeSymbol nested:
                            names.Add(ReservedNames.Mangle(nested.Name, language));
                            break;
                        case IFieldSymbol { IsStatic: true, IsImplicitlyDeclared: false } field:
                            names.Add(ReservedNames.Mangle(field.Name, language));
                            if (language == ShaderLanguage.Hlsl && (HasAttribute(field, "ConstantBufferAttribute") || HasAttribute(field.Type, "ConstantBufferAttribute")))
                            {
                                names.Add(ReservedNames.Mangle(field.Type.Name, language));
                                foreach (IFieldSymbol cbMember in ShaderEmitter.InstanceFields(field.Type))
                                {
                                    names.Add(ReservedNames.Mangle(cbMember.Name, language));
                                }
                            }

                            break;
                        case IMethodSymbol { MethodKind: MethodKind.Ordinary, IsStatic: true } method:
                            AttributeData? external = GetAttribute(method, "ShaderExternAttribute");
                            if (external is null)
                            {
                                names.Add(ReservedNames.Mangle(method.Name, language));
                            }
                            else
                            {
                                int index = language == ShaderLanguage.Hlsl ? 0 : 1;
                                if (external.ConstructorArguments.Length > index && external.ConstructorArguments[index].Value is string externalName && externalName.Length > 0)
                                {
                                    names.Add(externalName);
                                }
                            }

                            break;
                    }
                }
            }

            return names;
        }

        public ShaderType Classify(ITypeSymbol type)
        {
            if (_types.TryGetValue(type, out ShaderType? cached))
            {
                return cached;
            }

            ShaderType result = ClassifyCore(type);
            _types[type] = result;
            return result;
        }

        private ShaderType ClassifyCore(ITypeSymbol type)
        {
            switch (type.SpecialType)
            {
                case SpecialType.System_Void:
                    return new ShaderType(ShaderTypeKind.Void, type);
                case SpecialType.System_Boolean:
                    return new ShaderType(ShaderTypeKind.Bool, type, ShaderTypeKind.Bool, 1);
                case SpecialType.System_Single:
                    return new ShaderType(ShaderTypeKind.Float, type, ShaderTypeKind.Float, 1);
                case SpecialType.System_Int32:
                    return new ShaderType(ShaderTypeKind.Int, type, ShaderTypeKind.Int, 1);
                case SpecialType.System_UInt32:
                    return new ShaderType(ShaderTypeKind.UInt, type, ShaderTypeKind.UInt, 1);
                case SpecialType.System_UInt64:
                    return new ShaderType(ShaderTypeKind.ULong, type, ShaderTypeKind.ULong, 1);
            }

            if (type is not INamedTypeSymbol named)
            {
                return new ShaderType(ShaderTypeKind.Unsupported, type);
            }

            if (IsInShadersNamespace(named))
            {
                switch (named.MetadataName)
                {
                    case "Float2": return new ShaderType(ShaderTypeKind.Vector, type, ShaderTypeKind.Float, 2);
                    case "Float3": return new ShaderType(ShaderTypeKind.Vector, type, ShaderTypeKind.Float, 3);
                    case "Float4": return new ShaderType(ShaderTypeKind.Vector, type, ShaderTypeKind.Float, 4);
                    case "Int2": return new ShaderType(ShaderTypeKind.Vector, type, ShaderTypeKind.Int, 2);
                    case "Int3": return new ShaderType(ShaderTypeKind.Vector, type, ShaderTypeKind.Int, 3);
                    case "Int4": return new ShaderType(ShaderTypeKind.Vector, type, ShaderTypeKind.Int, 4);
                    case "UInt2": return new ShaderType(ShaderTypeKind.Vector, type, ShaderTypeKind.UInt, 2);
                    case "UInt3": return new ShaderType(ShaderTypeKind.Vector, type, ShaderTypeKind.UInt, 3);
                    case "UInt4": return new ShaderType(ShaderTypeKind.Vector, type, ShaderTypeKind.UInt, 4);
                    case "Float2x2": return new ShaderType(ShaderTypeKind.Matrix, type, ShaderTypeKind.Float, 2);
                    case "Float3x3": return new ShaderType(ShaderTypeKind.Matrix, type, ShaderTypeKind.Float, 3);
                    case "Float4x4": return new ShaderType(ShaderTypeKind.Matrix, type, ShaderTypeKind.Float, 4);
                    case "GpuSampler": return new ShaderType(ShaderTypeKind.Sampler, type);
                    case "GpuComparisonSampler": return new ShaderType(ShaderTypeKind.ComparisonSampler, type);
                    case "GpuDepthTexture2D": return new ShaderType(ShaderTypeKind.DepthTexture2D, type);
                    case "GpuTexture2D`1": return Generic(ShaderTypeKind.Texture2D, named);
                    case "GpuRwTexture2D`1": return Generic(ShaderTypeKind.RwTexture2D, named);
                    case "GpuStructuredBuffer`1": return Generic(ShaderTypeKind.StructuredBuffer, named);
                    case "GpuRwStructuredBuffer`1": return Generic(ShaderTypeKind.RwStructuredBuffer, named);
                    case "GpuAccelerationStructure": return new ShaderType(ShaderTypeKind.AccelerationStructure, type);
                    case "SurfaceValues":
                    case "LightValues":
                    case "RayQueryHit": return new ShaderType(ShaderTypeKind.Struct, type);
                    case "GpuBindlessArray`1": return Generic(ShaderTypeKind.Bindless, named);
                    case "GpuArray`1": return Generic(ShaderTypeKind.FixedArray, named);
                }

                return new ShaderType(ShaderTypeKind.Unsupported, type);
            }

            if (named.IsGenericType && (named.MetadataName == "Span`1" || named.MetadataName == "ReadOnlySpan`1")
                && named.ContainingNamespace is { Name: "System" } ns && ns.ContainingNamespace.IsGlobalNamespace)
            {
                return Generic(ShaderTypeKind.Span, named);
            }

            bool vfxAbi = named.ContainingAssembly?.Name == "Aibou.VFX" &&
                named.ToDisplayString() is "Aibou.VFX.VFXPoint" or "Aibou.VFX.VFXFrame" or "Aibou.VFX.VFXGridFrame";
            if (named.TypeKind == TypeKind.Struct && !named.IsGenericType && named.SpecialType == SpecialType.None
                && (named.DeclaringSyntaxReferences.Length > 0 || vfxAbi) && !named.IsRefLikeType)
            {
                return new ShaderType(ShaderTypeKind.Struct, type);
            }

            return new ShaderType(ShaderTypeKind.Unsupported, type);
        }

        private ShaderType Generic(ShaderTypeKind kind, INamedTypeSymbol named)
        {
            ShaderType element = Classify(named.TypeArguments[0]);
            return new ShaderType(kind, named, element.Scalar, element.Size, element);
        }
    }
}
