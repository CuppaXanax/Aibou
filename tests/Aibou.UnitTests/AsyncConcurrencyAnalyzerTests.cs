using System.Collections.Immutable;
using Aibou.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AsyncConcurrencyAnalyzerTests
{
    private static readonly ImmutableArray<MetadataReference> References =
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "AnalyzerTest",
            new[] { tree },
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(
            new AsyncConcurrencyAnalyzer())).GetAnalyzerDiagnosticsAsync();
    }

    [Fact]
    public async Task AsyncVoid_FlagsNonEventMethodsButAllowsRealEventHandlers()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;

            public sealed class Emitter
            {
                public event EventHandler? Changed;
                public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
            }

            public sealed class Handlers
            {
                public Handlers(Emitter emitter)
                {
                    emitter.Changed += OnChanged;
                    emitter.Changed += async (_, _) => await Task.Yield();
                    emitter.Changed += (_, _) =>
                    {
                        Action callback = NestedAsyncVoid;
                        callback();
                    };
                    RegisterLocalFunction();
                }

                private async void OnChanged(object? sender, EventArgs args) => await Task.Yield();
                private async void NotAnEventHandler() => await Task.Yield();

                private async void NestedAsyncVoid() => await Task.Yield();

                private void RegisterLocalFunction()
                {
                    async void LocalHandler() => await Task.Yield();
                    LocalHandler();
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Equal("AIBOU031", diagnostic.Id));
        string[] reportedNames = diagnostics
            .Select(diagnostic => source.Substring(
                diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length))
            .ToArray();
        Assert.Contains(reportedNames, name => name.Contains("NotAnEventHandler", StringComparison.Ordinal));
        Assert.Contains(reportedNames, name => name.Contains("NestedAsyncVoid", StringComparison.Ordinal));
        Assert.Contains(reportedNames, name => name.Contains("LocalHandler", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Locks_FlagsSharedUnsafeTargetsAndAllowsPrivateReadonlyAndLocalGates()
    {
        const string source = """
            public sealed class LockTargets
            {
                public static readonly object Shared = new object();
                private readonly object _gate = new object();
                private readonly string _name = "gate";
                public object PublicGate { get; } = new object();
                internal object InternalGate { get; } = new object();

                public void Check(object external)
                {
                    lock (this) { }
                    lock (typeof(LockTargets)) { }
                    lock (Shared) { }
                    lock (external) { }
                    lock (_gate) { }
                    lock (_name) { }
                    lock ("literal") { }
                    lock (PublicGate) { }
                    lock (InternalGate) { }
                    object local = new object();
                    lock (local) { }
                    string localName = "local";
                    lock (localName) { }
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);

        Assert.Equal(8, diagnostics.Length);
        Assert.Equal(1, diagnostics.Count(diagnostic => diagnostic.Id == "AIBOU032"));
        Assert.Equal(1, diagnostics.Count(diagnostic => diagnostic.Id == "AIBOU033"));
        Assert.Equal(6, diagnostics.Count(diagnostic => diagnostic.Id == "AIBOU034"));
    }

    [Fact]
    public async Task CallbackUnderLock_FlagsOnlyDelegateInvocationInsideLock()
    {
        const string source = """
            public sealed class CallbackOwner
            {
                private readonly object _gate = new object();

                public void Call(System.Action callback)
                {
                    lock (_gate) { callback(); }
                    callback();
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal("AIBOU035", diagnostic.Id);
    }

    [Fact]
    public async Task CallbackUnderLock_DoesNotExemptMethodsByName()
    {
        const string source = """
            using System;

            namespace Aibou.Core.Hosting
            {
                public sealed class AibouServiceProvider
                {
                    private readonly object _gate = new object();
                    public object Resolve(Func<AibouServiceProvider, object> factory)
                    {
                        lock (_gate) { return factory(this); }
                    }
                }
            }

            namespace Aibou.Core.Jobs
            {
                public sealed class JobScheduler
                {
                    private readonly object _gate = new object();
                    public void DispatchParallelFor(Action callback)
                    {
                        lock (_gate) { callback(); }
                    }
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);

        Assert.Equal(2, diagnostics.Count(d => d.Id == "AIBOU035"));
    }

    [Fact]
    public async Task Channels_FlagsUnboundedCreationAndAllowsBoundedCreation()
    {
        const string source = """
            using System.Threading.Channels;

            public static class Queues
            {
                public static void Create()
                {
                    Channel.CreateUnbounded<int>();
                    Channel.CreateBounded<int>(16);
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal("AIBOU036", diagnostic.Id);
    }

    [Fact]
    public async Task FrameAsyncRules_ScopeTaskRunAndHotPathSleep()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            namespace Aibou.Core.Diagnostics
            {
                public sealed class FrameThreadOnlyAttribute : Attribute { }
                public sealed class HotPathAttribute : Attribute { }
            }

            public sealed class FrameWork
            {
                [Aibou.Core.Diagnostics.FrameThreadOnly]
                public void Frame()
                {
                    Task task = Task.Run(() => { });
                    Task.Run(() => { });
                }

                [Aibou.Core.Diagnostics.HotPath]
                public void Hot()
                {
                    Task task = Task.Run(() => { });
                    Thread.Sleep(1);
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);

        Assert.Equal(4, diagnostics.Length);
        Assert.Equal(2, diagnostics.Count(diagnostic => diagnostic.Id == "AIBOU037"));
        Assert.Equal(1, diagnostics.Count(diagnostic => diagnostic.Id == "AIBOU038"));
        Assert.Equal(1, diagnostics.Count(diagnostic => diagnostic.Id == "AIBOU039"));
    }
}
