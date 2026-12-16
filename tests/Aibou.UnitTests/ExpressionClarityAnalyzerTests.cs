using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Aibou.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ExpressionClarityAnalyzerTests
{
    private static readonly MetadataReference CoreLibReference =
        MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Private.CoreLib.dll"));

    [Fact]
    public async Task ReportsAmbiguousExpressionPatternsAndPositionalBooleanArguments()
    {
        const string source = """
            using System;
            [AttributeUsage(AttributeTargets.Class)]
            sealed class SwitchAttribute(bool active, bool visible) : Attribute { }

            [Switch(true, false)]
            class Sample : Base
            {
                static bool _flag;
                static int _count;
                static string Read() => "";

                static bool Check(bool a, bool b, bool c)
                {
                    bool nested = a ? b ? c ? true : false : true : false;
                    if (a && _count++ > 0) { }
                    if (_flag = b) { }
                    while ((ReadResult = Read()) != null) { break; }
                    return nested;
                }

                static string? ReadResult;
                static bool _state;
                static bool Set(bool active, bool visible) => true;
                static bool Run() => true ? (_state = Set(true, false)) : (_state = Set(false, true));
                static void Invoke(Action<bool, bool> callback) => callback(true, false);
                static void Construct() => _ = new Child(true, false);
                static void Many(bool first, bool second, bool third) { }
                static void RunMany() => Many(true, false, true);
            }

            class Base { protected Base(bool active, bool visible) { } }
            sealed class Child : Base
            {
                public Child(bool first, bool second) : base(true, false) { }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(source);
        string[] ids = diagnostics.Select(diagnostic => diagnostic.Id).ToArray();

        Assert.Contains(ExpressionClarityAnalyzer.NestedConditionalId, ids);
        Assert.Contains(ExpressionClarityAnalyzer.ConditionalSideEffectId, ids);
        Assert.Contains(ExpressionClarityAnalyzer.AssignmentConditionId, ids);
        Assert.Contains(ExpressionClarityAnalyzer.ComplexExpressionBodyId, ids);
        Assert.Contains(ExpressionClarityAnalyzer.InvocationBooleanSoupId, ids);
        Assert.Contains(ExpressionClarityAnalyzer.CreationBooleanSoupId, ids);
        Assert.Contains(ExpressionClarityAnalyzer.DelegateBooleanSoupId, ids);
        Assert.Contains(ExpressionClarityAnalyzer.ConstructorInitializerBooleanSoupId, ids);
        Assert.Contains(ExpressionClarityAnalyzer.AttributeBooleanSoupId, ids);
        Assert.Contains(ExpressionClarityAnalyzer.ManyBooleanArgumentsId, ids);
        Assert.DoesNotContain(diagnostics, diagnostic =>
            diagnostic.Id == ExpressionClarityAnalyzer.AssignmentConditionId
            && diagnostic.Location.SourceTree?.GetText().ToString(diagnostic.Location.SourceSpan).Contains("=", StringComparison.Ordinal) == true
            && diagnostic.Location.SourceTree.GetText().ToString(diagnostic.Location.SourceSpan).Contains("ReadResult", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AllowsPureExpressionsNamedBooleansAndWhileReadIdiom()
    {
        const string source = """
            static class Safe
            {
                static bool Choose(bool a, bool b) => a ? b : false;
                static bool Compare(bool a, bool b) => a && b;
                static string? ReadResult;
                static string Read() => "";
                static void Set(bool active, bool visible) { }
                static bool Register(System.Action action) => true;
                static void Test()
                {
                    Set(active: true, visible: false);
                    if (Choose(a: true, b: false) && Register(() => ReadResult = Read())) { }
                    while ((ReadResult = Read()) != null) { break; }
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(source);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task BooleanCallFixAddsParameterNamesWithoutChangingValues()
    {
        const string source = """
            static class Calls
            {
                static void Set(bool active, bool @event) { }
                static void Run() => Set(true, /* keep */ false);
            }
            """;

        using var workspace = new AdhocWorkspace();
        Project project = workspace.AddProject("FixTest", LanguageNames.CSharp)
            .WithParseOptions(CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest))
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .AddMetadataReference(CoreLibReference);
        Document document = workspace.AddDocument(project.Id, "Test.cs", Microsoft.CodeAnalysis.Text.SourceText.From(source));
        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(source);
        Diagnostic diagnostic = Assert.Single(diagnostics);

        var provider = new BooleanArgumentCodeFixProvider();
        var actions = new List<CodeAction>();
        await provider.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), default));
        CodeAction action = Assert.Single(actions);
        ImmutableArray<CodeActionOperation> operations = await action.GetOperationsAsync(default);
        ApplyChangesOperation apply = Assert.IsType<ApplyChangesOperation>(Assert.Single(operations));
        string fixedSource = (await apply.ChangedSolution.GetDocument(document.Id)!.GetTextAsync()).ToString();

        Assert.Contains("Set(active: true, /* keep */ @event: false)", fixedSource, StringComparison.Ordinal);
    }

    private static async Task<ImmutableArray<Diagnostic>> RunAnalyzerAsync(string source)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Aibou.ExpressionClarity.Tests",
            new[] { tree },
            new[] { CoreLibReference },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ExpressionClarityAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
    }
}
