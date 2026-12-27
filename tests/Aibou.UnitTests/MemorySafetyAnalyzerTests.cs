using System.Collections.Immutable;
using Aibou.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aibou.UnitTests;

public sealed class MemorySafetyAnalyzerTests
{
    private static readonly ImmutableArray<MetadataReference> RuntimeReferences =
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(path => MetadataReference.CreateFromFile(path))
        .ToImmutableArray<MetadataReference>();

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source, path: "MemoryCases.cs");
        CSharpCompilation compilation = CSharpCompilation.Create(
            "MemoryCases",
            new[] { tree },
            RuntimeReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

        return await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new MemorySafetyAnalyzer()))
            .GetAnalyzerDiagnosticsAsync();
    }

    [Fact]
    public async Task ReportsMemorySafetyRulesOnRiskySemanticPatterns()
    {
        const string source = """
            using System;
            using System.Buffers;
            using System.Runtime.InteropServices;
            namespace Aibou.RHI
            {
                public sealed class RHIBufferDesc { public RHIBufferDesc(ulong size) { } }
            }
            public struct Large { public long A, B, C, D, E, F, G, H; }
            public static unsafe class Cases
            {
                public static void Run(int length, int count, byte[] input, Large source)
                {
                    Span<byte> large = stackalloc byte[2048];
                    Span<byte> variable = stackalloc byte[length];
                    byte[] overflow = new byte[count * 4];
                    _ = new Aibou.RHI.RHIBufferDesc((ulong)(count * 16));
                    byte[] rented = ArrayPool<byte>.Shared.Rent(32);
                    IMemoryOwner<byte> owner = MemoryPool<byte>.Shared.Rent();
                    _ = NativeMemory.Alloc((nuint)32);
                    _ = Marshal.AllocHGlobal(32);
                    Large copy = default;
                    copy = source;
                    Consume(source);
                }
                public static void Consume(Large value) { }
                public static Large ReturnLarge() => default;
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);
        foreach (string id in Enumerable.Range(40, 10).Select(number => $"AIBOU{number:D3}"))
        {
            Assert.True(diagnostics.Any(diagnostic => diagnostic.Id == id),
                $"Missing {id}; found: {string.Join(", ", diagnostics.Select(diagnostic => diagnostic.Id))}");
        }
    }

    [Fact]
    public async Task AllowsBoundedStackallocAndCheckedArraySizeWithExplicitOwnership()
    {
        const string source = """
            using System;
            using System.Buffers;
            using System.Runtime.InteropServices;
            public static unsafe class SafeCases
            {
                public static void Run(int count)
                {
                    Span<byte> small = stackalloc byte[64];
                    byte[] bytes = new byte[checked(count * 4)];
                    byte[] rented = ArrayPool<byte>.Shared.Rent(32);
                    try { Use(rented); }
                    finally { ArrayPool<byte>.Shared.Return(rented); }
                    using IMemoryOwner<byte> owner = MemoryPool<byte>.Shared.Rent();
                    Use(owner.Memory.Span);
                }
                public static void Use(Span<byte> bytes) { }
            }
            public sealed unsafe class Owner : IDisposable
            {
                private void* _memory;
                public Owner() { _memory = NativeMemory.Alloc((nuint)32); }
                public void Dispose() { NativeMemory.Free(_memory); }
            }
            public sealed class HGlobalOwner : IDisposable
            {
                private nint _memory;
                public HGlobalOwner() { _memory = Marshal.AllocHGlobal(32); }
                public void Dispose() { Marshal.FreeHGlobal(_memory); }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id is
            "AIBOU040" or "AIBOU041" or "AIBOU043" or "AIBOU044" or "AIBOU045" or "AIBOU046");
    }
}
