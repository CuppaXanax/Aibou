using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Aibou.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aibou.UnitTests;

public sealed class OwnershipContractsAnalyzerTests
{
    private static readonly MetadataReference CoreLibReference =
        MetadataReference.CreateFromFile(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "System.Private.CoreLib.dll"));

    private const string ContractStubs = """
        namespace Aibou.Core.Diagnostics
        {
            [System.AttributeUsage(System.AttributeTargets.Parameter)] public sealed class BorrowedAttribute : System.Attribute { }
            [System.AttributeUsage(System.AttributeTargets.Parameter | System.AttributeTargets.ReturnValue)] public sealed class OwnedAttribute : System.Attribute { }
            [System.AttributeUsage(System.AttributeTargets.Parameter)] public sealed class TransfersOwnershipAttribute : System.Attribute { }
            [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Struct | System.AttributeTargets.Parameter | System.AttributeTargets.ReturnValue)] public sealed class FrameScopedAttribute : System.Attribute { }
            [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Struct | System.AttributeTargets.Method | System.AttributeTargets.Property | System.AttributeTargets.Field)] public sealed class ThreadAffineAttribute : System.Attribute { }
            [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Struct | System.AttributeTargets.Method | System.AttributeTargets.ReturnValue)] public sealed class MustDisposeAttribute : System.Attribute { }
        }
        """;

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source + ContractStubs, path: "Ownership.cs");
        CSharpCompilation compilation = CSharpCompilation.Create(
            "OwnershipContracts",
            new[] { tree },
            new[] { CoreLibReference },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
        CompilationWithAnalyzers withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new OwnershipContractsAnalyzer()));
        return await withAnalyzers.GetAnalyzerDiagnosticsAsync();
    }

    [Fact]
    public async Task BorrowedAliasesCannotEscapeOrTransfer()
    {
        const string source = """
            using Aibou.Core.Diagnostics;
            using System;
            public sealed class Holder
            {
                private IDisposable? _resource;
                public IDisposable? ReturnAlias([Borrowed] IDisposable resource)
                {
                    IDisposable alias = resource;
                    _resource = alias;
                    return alias;
                }
                public void Take([TransfersOwnership] IDisposable resource) { }
                public void TransferAlias([Borrowed] IDisposable resource)
                {
                    IDisposable alias = resource;
                    Take(alias);
                }
                public Action Capture([Borrowed] IDisposable resource)
                {
                    IDisposable alias = resource;
                    return () => alias.Dispose();
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);
        Assert.Equal(4, diagnostics.Count(diagnostic => diagnostic.Id == "AIBOU021" || diagnostic.Id == "AIBOU022"));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU021");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU022");
    }

    [Fact]
    public async Task InterfaceDisposalConstructorTransferAndExplicitDiscardsRespectOwnership()
    {
        const string source = """
            using System;
            using Aibou.Core.Diagnostics;
            public sealed class Holder
            {
                public Holder([TransfersOwnership] IDisposable item) { }
                [return: Owned] static IDisposable Open() => throw new Exception();
                static void Bad([Borrowed] IDisposable item)
                {
                    var alias = item;
                    alias.Dispose();
                    _ = new Holder(item);
                    _ = Open();
                }
                static void Good()
                {
                    var first = Open();
                    first.Dispose();
                    var second = Open();
                    _ = new Holder(second);
                }
            }
            """;
        var diagnostics = await AnalyzeAsync(source);
        Assert.Equal(new[] { "AIBOU022", "AIBOU022", "AIBOU023" }, diagnostics.Select(d => d.Id).Order());
    }

    [Fact]
    public async Task AffinityDoesNotFlowImplicitlyIntoDeferredCallbacks()
    {
        const string source = """
            using Aibou.Core.Diagnostics;
            static class Frame
            {
                [ThreadAffine] static void Draw() { }
                [ThreadAffine] static System.Action Deferred() => () => Draw();
                static System.Action Marked() => [ThreadAffine] () => Draw();
            }
            """;
        var diagnostics = await AnalyzeAsync(source);
        var violation = Assert.Single(diagnostics);
        Assert.Equal("AIBOU027", violation.Id);
        Assert.Equal(source.IndexOf("Draw();", StringComparison.Ordinal), violation.Location.SourceSpan.Start);
    }

    [Fact]
    public async Task UsingOnlyReleasesItsOwnResource()
    {
        const string source = """
            using System;
            using Aibou.Core.Diagnostics;
            static class Resources
            {
                [return: Owned] static IDisposable Open() => throw new Exception();
                static void Run([Borrowed] IDisposable borrowed)
                {
                    using var illegal = borrowed;
                    var released = Open();
                    using (released) { }
                    using (var owner = Open())
                    {
                        var leaked = Open();
                    }
                }
            }
            """;
        var diagnostics = await AnalyzeAsync(source);
        Assert.Single(diagnostics, d => d.Id == "AIBOU022");
        var leak = Assert.Single(diagnostics, d => d.Id == "AIBOU024");
        Assert.Contains("leaked", leak.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BorrowedValueMayRemainLocal()
    {
        const string source = """
            using Aibou.Core.Diagnostics;
            public sealed class Reader
            {
                public void Read([Borrowed] object value)
                {
                    object alias = value;
                }
            }
            """;

        Assert.Empty(await AnalyzeAsync(source));
    }

    [Fact]
    public async Task OwnedResultsNeedConsumptionAndAliasesShareDisposal()
    {
        const string source = """
            using System;
            using Aibou.Core.Diagnostics;
            public sealed class Resource : IDisposable { public void Dispose() { } }
            public static class Factory
            {
                [return: Owned] public static Resource Create() => new Resource();
                public static void Bad() { Create(); }
                public static void Leak()
                {
                    Resource resource = Create();
                }
                public static void Good()
                {
                    Resource resource = Create();
                    Resource alias = resource;
                    alias.Dispose();
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU023");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU024");
    }

    [Fact]
    public async Task FrameScopedAliasesCannotEscapeAndCannotBeUsedAfterAwait()
    {
        const string source = """
            using System.Threading.Tasks;
            using Aibou.Core.Diagnostics;
            public sealed class FrameValue { }
            public sealed class Use
            {
                public async Task<FrameValue> Escape([FrameScoped] FrameValue value)
                {
                    FrameValue alias = value;
                    await Task.Yield();
                    return alias;
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU025");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU026");
    }

    [Fact]
    public async Task ThreadAffineMembersRequireThreadAffineCaller()
    {
        const string source = """
            using Aibou.Core.Diagnostics;
            [ThreadAffine] public sealed class Arena { public void Reset() { } }
            public sealed class Use
            {
                public void Bad(Arena arena) { arena.Reset(); }
                [ThreadAffine] public void Good(Arena arena) { arena.Reset(); }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);
        Assert.Single(diagnostics.Where(diagnostic => diagnostic.Id == "AIBOU027"));
    }

    [Fact]
    public async Task MustDisposeReportsIgnoredAndUnreleasedValuesButAllowsUsing()
    {
        const string source = """
            using System;
            using Aibou.Core.Diagnostics;
            [MustDispose] public sealed class Resource : IDisposable { public void Dispose() { } }
            public static class Factory
            {
                public static Resource Create() => new Resource();
                public static void Bad()
                {
                    Create();
                    Resource resource = Create();
                }
                public static void Good() { using Resource resource = Create(); }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU028");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == "AIBOU029");
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.GetMessage().Contains("Good", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OwnedParametersMustBeDisposedOrTransferred()
    {
        const string source = """
            using System;
            using Aibou.Core.Diagnostics;
            public sealed class Resource : IDisposable { public void Dispose() { } }
            public sealed class FakeResource { public void Dispose() { } }
            public sealed class Consumer
            {
                public void Bad([Owned] Resource resource) { }
                public void Good([Owned] Resource resource) { resource.Dispose(); }
                public void Fake([Owned] FakeResource resource) { resource.Dispose(); }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);
        Assert.Equal(2, diagnostics.Count(diagnostic => diagnostic.Id == "AIBOU030"));
    }
}
