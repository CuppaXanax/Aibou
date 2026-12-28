using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Aibou.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ShaderBoundaryAnalyzer : DiagnosticAnalyzer
{
    public const string ArtifactSelectionDiagnosticId = "AIBOU083";
    public const string PhysicalBindingDiagnosticId = "AIBOU084";
    public const string UndeclaredVariantDiagnosticId = "AIBOU085";
    public const string PackagedCompilerDiagnosticId = "AIBOU086";

    private static readonly DiagnosticDescriptor ArtifactSelectionRule = CreateRule(
        ArtifactSelectionDiagnosticId,
        "Select shader artifacts through the generated program contract",
        "Standard game code must not select or inspect backend shader artifacts directly; use the generated program reference");

    private static readonly DiagnosticDescriptor PhysicalBindingRule = CreateRule(
        PhysicalBindingDiagnosticId,
        "Declare shader bindings once in the shader contract",
        "Standard game code must not duplicate shader resource bindings or backend register assignments");

    private static readonly DiagnosticDescriptor UndeclaredVariantRule = CreateRule(
        UndeclaredVariantDiagnosticId,
        "Use declared shader variants",
        "Standard game code must not construct or compile shader variants outside the generated finite contract");

    private static readonly DiagnosticDescriptor PackagedCompilerRule = CreateRule(
        PackagedCompilerDiagnosticId,
        "Do not register a shader compiler in packaged mode",
        "Packaged game code must resolve shaders from its cooked archive and must not register a source compiler");

    private const string GeneratedModule = "Aibou.Shaders.GeneratedShaderModule";
    private const string GeneratedArtifact = "Aibou.Shaders.GeneratedShaderArtifact";
    private const string ShaderBindingAttribute = "Aibou.Shaders.ShaderBindingAttribute";
    private const string ShaderCompiler = "Aibou.RHI.IShaderCompiler";

    private static readonly ImmutableHashSet<string> ArtifactProperties =
        ImmutableHashSet.Create(StringComparer.Ordinal, "Language", "Source", "LogicalPath", "Profile", "Bindings", "EntryIds");

    private static readonly ImmutableHashSet<string> PhysicalBindingTypes =
        ImmutableHashSet.Create(
            StringComparer.Ordinal,
            "Aibou.Shaders.ShaderBindingEntry",
            "Aibou.RHI.RHIShaderBinding",
            "Aibou.RHI.RHIBindGroupLayoutEntry",
            "Aibou.RHI.RHIShaderLayout");

    private static readonly ImmutableHashSet<string> VariantKeyTypes =
        ImmutableHashSet.Create(
            StringComparer.Ordinal,
            "Aibou.Rendering.Shaders.ShaderPermutationKey",
            "Aibou.Rendering.Shaders.ShaderVariantKey",
            "Aibou.Rendering.Shaders.PipelineVariantKey");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(ArtifactSelectionRule, PhysicalBindingRule, UndeclaredVariantRule, PackagedCompilerRule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(compilationContext =>
        {
            string assemblyName = compilationContext.Compilation.AssemblyName ?? string.Empty;
            if (IsLowLevelOrTestAssembly(assemblyName))
            {
                return;
            }

            bool packaged = compilationContext.Compilation.SyntaxTrees.Any(tree =>
                tree.Options is CSharpParseOptions options &&
                options.PreprocessorSymbolNames.Contains("AIBOU_PACKAGED", StringComparer.Ordinal));

            compilationContext.RegisterOperationAction(
                operationContext => AnalyzeInvocation(operationContext, packaged),
                OperationKind.Invocation);
            compilationContext.RegisterOperationAction(
                AnalyzeObjectCreation,
                OperationKind.ObjectCreation);
            compilationContext.RegisterOperationAction(
                AnalyzePropertyReference,
                OperationKind.PropertyReference);
            if (packaged)
            {
                compilationContext.RegisterOperationAction(
                    AnalyzeAssignment,
                    OperationKind.SimpleAssignment);
            }

            compilationContext.RegisterSyntaxNodeAction(
                AnalyzeBindingAttribute,
                SyntaxKind.Attribute);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, bool packaged)
    {
        var invocation = (IInvocationOperation)context.Operation;
        IMethodSymbol method = invocation.TargetMethod;
        string containingType = TypeName(method.ContainingType);

        if (IsArtifactSelectionMethod(containingType, method.Name))
        {
            context.ReportDiagnostic(Diagnostic.Create(ArtifactSelectionRule, invocation.Syntax.GetLocation()));
            return;
        }

        if (IsVariantBypassMethod(containingType, method.Name))
        {
            context.ReportDiagnostic(Diagnostic.Create(UndeclaredVariantRule, invocation.Syntax.GetLocation()));
            return;
        }

        if (packaged && IsCompilerRegistration(invocation))
        {
            context.ReportDiagnostic(Diagnostic.Create(PackagedCompilerRule, invocation.Syntax.GetLocation()));
        }
    }

    private static void AnalyzeObjectCreation(OperationAnalysisContext context)
    {
        var creation = (IObjectCreationOperation)context.Operation;
        string typeName = TypeName(creation.Type);
        if (typeName == GeneratedModule || typeName == GeneratedArtifact)
        {
            context.ReportDiagnostic(Diagnostic.Create(ArtifactSelectionRule, creation.Syntax.GetLocation()));
            return;
        }

        if (PhysicalBindingTypes.Contains(typeName))
        {
            context.ReportDiagnostic(Diagnostic.Create(PhysicalBindingRule, creation.Syntax.GetLocation()));
            return;
        }

        if (VariantKeyTypes.Contains(typeName))
        {
            context.ReportDiagnostic(Diagnostic.Create(UndeclaredVariantRule, creation.Syntax.GetLocation()));
        }
    }

    private static void AnalyzePropertyReference(OperationAnalysisContext context)
    {
        var property = (IPropertyReferenceOperation)context.Operation;
        string containingType = TypeName(property.Property.ContainingType);
        if (containingType == GeneratedModule &&
            property.Property.Name is "Artifacts" or "Targets")
        {
            context.ReportDiagnostic(Diagnostic.Create(ArtifactSelectionRule, property.Syntax.GetLocation()));
            return;
        }

        if (containingType == GeneratedArtifact && ArtifactProperties.Contains(property.Property.Name))
        {
            context.ReportDiagnostic(Diagnostic.Create(ArtifactSelectionRule, property.Syntax.GetLocation()));
        }
    }

    private static void AnalyzeAssignment(OperationAnalysisContext context)
    {
        var assignment = (ISimpleAssignmentOperation)context.Operation;
        if (assignment.Target is not IPropertyReferenceOperation property ||
            !string.Equals(property.Property.Name, "ShaderCompiler", StringComparison.Ordinal) ||
            !IsCompilerType(property.Property.Type) ||
            IsNullValue(assignment.Value))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(PackagedCompilerRule, assignment.Syntax.GetLocation()));
    }

    private static void AnalyzeBindingAttribute(SyntaxNodeAnalysisContext context)
    {
        var attribute = (AttributeSyntax)context.Node;
        ITypeSymbol? attributeType = context.SemanticModel.GetTypeInfo(attribute, context.CancellationToken).Type;
        if (TypeName(attributeType) != ShaderBindingAttribute)
        {
            return;
        }

        foreach (AttributeArgumentSyntax argument in attribute.ArgumentList?.Arguments ?? default)
        {
            if (argument.NameEquals?.Name.Identifier.ValueText is "Register" or "Space")
            {
                context.ReportDiagnostic(Diagnostic.Create(PhysicalBindingRule, argument.NameEquals.Name.GetLocation()));
            }
        }
    }

    private static bool IsArtifactSelectionMethod(string containingType, string methodName) =>
        containingType == GeneratedModule &&
        methodName is "GetArtifact" or "TryGetArtifact" or "TrySelectArtifact";

    private static bool IsVariantBypassMethod(string containingType, string methodName) =>
        containingType switch
        {
            "Aibou.Rendering.Shaders.ShaderVariantPlanner" => methodName == "Normalize",
            "Aibou.Rendering.Shaders.ShaderPermutationKey" => methodName == "Normalize",
            "Aibou.Rendering.Shaders.ShaderVariantCache" => methodName is "GetOrCompile" or "CompileFresh",
            "Aibou.Rendering.Shaders.PipelineVariantCache" => methodName == "Get",
            _ => false
        };

    private static bool IsCompilerRegistration(IInvocationOperation invocation)
    {
        IMethodSymbol method = invocation.TargetMethod;
        string namespaceName = method.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        bool stronglyNamedRegistration = method.Name is
            "AddSingleton" or "TryAddSingleton" or "AddScoped" or "TryAddScoped" or "AddTransient" or "TryAddTransient";
        bool dependencyInjectionRegistration = (method.Name is "Replace" or "Add") &&
            namespaceName.StartsWith("Microsoft.Extensions.DependencyInjection", StringComparison.Ordinal);
        if (!stronglyNamedRegistration && !dependencyInjectionRegistration)
        {
            return false;
        }

        if (method.TypeArguments.Any(IsCompilerType))
        {
            return true;
        }

        return namespaceName.StartsWith("Microsoft.Extensions.DependencyInjection", StringComparison.Ordinal) &&
            invocation.Arguments.Any(argument =>
            argument.Value is ITypeOfOperation typeOf && IsCompilerType(typeOf.TypeOperand));
    }

    private static bool IsCompilerType(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol named)
        {
            return false;
        }

        if (TypeName(named) == ShaderCompiler)
        {
            return true;
        }

        return named.AllInterfaces.Any(interfaceType => TypeName(interfaceType) == ShaderCompiler);
    }

    private static bool IsNullValue(IOperation value)
    {
        while (value is IConversionOperation conversion)
        {
            value = conversion.Operand;
        }

        return value is IDefaultValueOperation ||
            value.ConstantValue is { HasValue: true, Value: null };
    }

    private static string TypeName(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol named)
        {
            return string.Empty;
        }

        INamedTypeSymbol definition = named.OriginalDefinition;
        string namespaceName = definition.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        return namespaceName.Length == 0
            ? definition.MetadataName
            : namespaceName + "." + definition.MetadataName;
    }

    private static bool IsLowLevelOrTestAssembly(string assemblyName)
    {
        if (assemblyName.Length == 0)
        {
            return false;
        }

        return assemblyName is "Aibou.RHI" or "Aibou.Rendering" or "Aibou.Rendering.PathTracing" or "Aibou.Shaders" or
                "Aibou.Shaders.Cooker" or "Aibou.Shaders.Generator" or "Aibou.Drawing.Gpu" or
                "Aibou.Production.Browser"
            || assemblyName.StartsWith("Aibou.RHI.", StringComparison.Ordinal)
            || assemblyName.EndsWith(".UnitTests", StringComparison.Ordinal)
            || assemblyName.EndsWith(".IntegrationTests", StringComparison.Ordinal)
            || assemblyName.EndsWith(".Tests", StringComparison.Ordinal);
    }

    private static DiagnosticDescriptor CreateRule(string id, string title, string message) =>
        new(
            id,
            title,
            message,
            "Aibou.Shaders",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true);
}
