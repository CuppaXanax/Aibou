using System.Collections.Immutable;
using Aibou.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WorldAccessDeclarationAnalyzerTests
{
    private static readonly ImmutableArray<MetadataReference> References =
        ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToImmutableArray();

    [Fact]
    public async Task FlagsDirectWritesMissingFromAccessDeclaration()
    {
        const string source = """
            using System;
            namespace Aibou.World
            {
                public struct EntityId { }
                public sealed class SystemAccessDescriptor
                {
                    public SystemAccessDescriptor Read<T>() => this;
                    public SystemAccessDescriptor Write<T>() => this;
                }
                public interface IWorldSystem
                {
                    SystemAccessDescriptor Access { get; }
                    void Execute(EntityWorld world, float deltaTime);
                }
                public sealed class ComponentTable<T>
                {
                    public Span<T> Values => default;
                    public void Set(EntityId id, in T value) { }
                }
                public sealed class EntityWorld
                {
                    public ComponentTable<T> Table<T>() => new ComponentTable<T>();
                }
            }
            public struct Position { }
            public sealed class InvalidSystem : Aibou.World.IWorldSystem
            {
                private static readonly Aibou.World.SystemAccessDescriptor Descriptor =
                    new Aibou.World.SystemAccessDescriptor().Read<Position>();
                public Aibou.World.SystemAccessDescriptor Access => Descriptor;

                public void Execute(Aibou.World.EntityWorld world, float deltaTime)
                {
                    _ = world.Table<Position>().Values;
                    world.Table<Position>().Set(default, default);
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, diagnostic => Assert.Equal("AIBOU081", diagnostic.Id));
    }

    [Fact]
    public async Task AllowsDeclaredReadsAndWritesAndDoesNotGuessForIndirectAccess()
    {
        const string source = """
            using System;
            namespace Aibou.World
            {
                public struct EntityId { }
                public sealed class SystemAccessDescriptor
                {
                    public SystemAccessDescriptor Read<T>() => this;
                    public SystemAccessDescriptor Write<T>() => this;
                }
                public interface IWorldSystem
                {
                    SystemAccessDescriptor Access { get; }
                    void Execute(EntityWorld world, float deltaTime);
                }
                public sealed class ComponentTable<T>
                {
                    public Span<T> Values => default;
                    public ReadOnlySpan<T> ReadOnlyValues => default;
                    public bool Has(EntityId id) => false;
                    public ref readonly T GetReadOnlyRef(EntityId id) => throw new NotImplementedException();
                    public void Set(EntityId id, in T value) { }
                }
                public sealed class EntityWorld
                {
                    public ComponentTable<T> Table<T>() => new ComponentTable<T>();
                }
            }
            public struct Position { }
            public sealed class ValidSystem : Aibou.World.IWorldSystem
            {
                public Aibou.World.SystemAccessDescriptor Access { get; } =
                    new Aibou.World.SystemAccessDescriptor().Read<Position>().Write<Position>();

                public void Execute(Aibou.World.EntityWorld world, float deltaTime)
                {
                    _ = world.Table<Position>().ReadOnlyValues;
                    world.Table<Position>().Set(default, default);
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task TreatsGetRefAsAWriteEvenWhenReadIsDeclared()
    {
        const string source = """
            using System;
            namespace Aibou.World
            {
                public struct EntityId { }
                public sealed class SystemAccessDescriptor
                {
                    public SystemAccessDescriptor Read<T>() => this;
                    public SystemAccessDescriptor Write<T>() => this;
                }
                public interface IWorldSystem
                {
                    SystemAccessDescriptor Access { get; }
                    void Execute(EntityWorld world, float deltaTime);
                }
                public sealed class ComponentTable<T>
                {
                    public ref T GetRef(EntityId id) => throw new NotImplementedException();
                }
                public sealed class EntityWorld
                {
                    public ComponentTable<T> Table<T>() => new ComponentTable<T>();
                }
            }
            public struct Position { }
            public sealed class InvalidSystem : Aibou.World.IWorldSystem
            {
                public Aibou.World.SystemAccessDescriptor Access { get; } =
                    new Aibou.World.SystemAccessDescriptor().Read<Position>();
                public void Execute(Aibou.World.EntityWorld world, float deltaTime)
                {
                    world.Table<Position>().GetRef(default).GetHashCode();
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(source);

        Assert.Single(diagnostics);
        Assert.Equal("AIBOU081", diagnostics[0].Id);
    }

    [Fact]
    public async Task AnalyzesPartialSystemsAcrossSyntaxTreesOnce()
    {
        const string declarations = """
            using System;
            namespace Aibou.World
            {
                public struct EntityId { }
                public sealed class SystemAccessDescriptor
                {
                    public SystemAccessDescriptor Read<T>() => this;
                    public SystemAccessDescriptor Write<T>() => this;
                }
                public interface IWorldSystem
                {
                    SystemAccessDescriptor Access { get; }
                    void Execute(EntityWorld world, float deltaTime);
                }
                public sealed class ComponentTable<T>
                {
                    public ref T GetRef(EntityId id) => throw new NotImplementedException();
                }
                public sealed class EntityWorld
                {
                    public ComponentTable<T> Table<T>() => new ComponentTable<T>();
                }
            }
            public struct Position { }
            public sealed partial class PartialSystem : Aibou.World.IWorldSystem
            {
                public Aibou.World.SystemAccessDescriptor Access { get; } =
                    new Aibou.World.SystemAccessDescriptor().Read<Position>();
            }
            """;
        const string implementation = """
            public sealed partial class PartialSystem
            {
                public void Execute(Aibou.World.EntityWorld world, float deltaTime)
                {
                    world.Table<Position>().GetRef(default).GetHashCode();
                }
            }
            """;

        ImmutableArray<Diagnostic> diagnostics = await AnalyzeAsync(declarations, implementation);

        Assert.Single(diagnostics);
        Assert.Equal("AIBOU081", diagnostics[0].Id);
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(params string[] sources)
    {
        CSharpCompilation compilation = CSharpCompilation.Create(
            "WorldAccessAnalyzerTest",
            sources.Select((source, index) => CSharpSyntaxTree.ParseText(source, path: $"Test{index}.cs")),
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(
            new WorldAccessDeclarationAnalyzer())).GetAnalyzerDiagnosticsAsync();
    }
}
