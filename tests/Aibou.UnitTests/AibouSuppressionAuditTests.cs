using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Aibou.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AibouSuppressionAuditTests
{
    private static readonly MetadataReference CoreLibReference =
        MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Private.CoreLib.dll"));

    private static async Task<ImmutableArray<Diagnostic>> RunAnalyzerAsync(
        DiagnosticAnalyzer analyzer,
        string source,
        string filePath = "Test.cs")
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, path: filePath);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "Aibou.AnalyzerTests",
            new[] { tree },
            new[] { CoreLibReference },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return await compilation.WithAnalyzers(ImmutableArray.Create(analyzer)).GetAnalyzerDiagnosticsAsync();
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_RequiresMeaningfulPragmaExplanation()
    {
        const string source = """
            #pragma warning disable CS0168
            public sealed class Suppressed { }
            #pragma warning restore CS0168
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(new SemanticAuditAnalyzer(), source);

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal("AIBOU020", diagnostic.Id);
        Assert.Contains("#pragma warning disable", diagnostic.GetMessage());
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_AllowsExplainedPragmaAndSuppressMessage()
    {
        const string source = """
            using System.Diagnostics.CodeAnalysis;
            #pragma warning disable CS0168 // The generated field is intentionally retained for debugger inspection.
            [SuppressMessage("Category", "Rule", Justification = "The generated API surface is required by the serializer.")]
            public sealed class Suppressed { }
            #pragma warning restore CS0168
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(new SemanticAuditAnalyzer(), source);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task SemanticAuditAnalyzer_RejectsPlaceholderSuppressMessageJustification()
    {
        const string source = """
            using System.Diagnostics.CodeAnalysis;
            [SuppressMessage("Category", "Rule", Justification = "TODO")]
            public sealed class Suppressed { }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(new SemanticAuditAnalyzer(), source);

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal("AIBOU020", diagnostic.Id);
        Assert.Contains("SuppressMessageAttribute", diagnostic.GetMessage());
    }

    [Fact]
    public async Task EmptyCatchRationaleAnalyzer_RequiresCommentOrRecovery()
    {
        const string source = """
            public sealed class EmptyCatch
            {
                public void Run()
                {
                    try { throw new System.Exception(); }
                    catch (System.Exception) { }
                    try { throw new System.Exception(); }
                    catch (System.Exception) { /* Cancellation during shutdown is an expected completion path. */ }
                    try { throw new System.Exception(); }
                    catch (System.Exception) { /* ignore */ }
                    try { throw new System.Exception(); }
                    catch (System.Exception) { _ = 1; }
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(new EmptyCatchRationaleAnalyzer(), source);

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Equal(EmptyCatchRationaleAnalyzer.DiagnosticId, diagnostic.Id));
    }

    [Fact]
    public async Task RiskyNullForgivenessAnalyzer_FlagsNullableCollectionElementsOnly()
    {
        const string source = """
            #nullable enable
            public sealed class NullForgiveness
            {
                public string? Get(string?[] nullableItems, string[] requiredItems, int index)
                {
                    _ = nullableItems[index]!;
                    return requiredItems[index]!;
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(new RiskyNullForgivenessAnalyzer(), source);

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(RiskyNullForgivenessAnalyzer.DiagnosticId, diagnostic.Id);
    }

    [Fact]
    public async Task PolicyLiteralAnalyzer_FlagsOnlyInlineDurationsPassedToWaits()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            public sealed class WaitPolicies
            {
                private static readonly TimeSpan PollDelay = TimeSpan.FromMilliseconds(15);
                public Task RunAsync()
                {
                    _ = Task.Delay(TimeSpan.FromMilliseconds(15));
                    _ = Task.Delay(25);
                    return Task.Delay(PollDelay);
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await RunAnalyzerAsync(new PolicyLiteralAnalyzer(), source);

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal(PolicyLiteralAnalyzer.DiagnosticId, diagnostic.Id);
            Assert.Contains("Delay", diagnostic.GetMessage());
        });
    }
}
