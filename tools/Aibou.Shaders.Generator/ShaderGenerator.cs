using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// Translates classes marked with <c>[AibouShader]</c>, and <c>[ShaderModule]</c> source modules, into HLSL and WGSL source at compile time.
    /// </summary>
    [Generator(LanguageNames.CSharp)]
    public sealed class ShaderGenerator : IIncrementalGenerator
    {
        internal const string AibouShaderAttributeName = "Aibou.Shaders.AibouShaderAttribute";
        internal const string ShaderModuleAttributeName = "Aibou.Shaders.ShaderModuleAttribute";
        internal const string ShaderSourceProviderInterfaceName = "Aibou.Rendering.Shaders.IShaderSourceProvider";

        /// <inheritdoc />
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            MaterialGenerator.Register(context);

            IncrementalValuesProvider<ShaderResult> shaders = context.SyntaxProvider.ForAttributeWithMetadataName(
                AibouShaderAttributeName,
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, ct) => Translate(ctx, ct));

            var particles = context.SyntaxProvider.ForAttributeWithMetadataName(
                "Aibou.VFX.AibouVFXAttribute",
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, ct) => TranslateParticle(ctx, ct));
            context.RegisterSourceOutput(particles, static (spc, shader) =>
            {
                foreach (DiagnosticInfo diagnostic in shader.Diagnostics)
                {
                    spc.ReportDiagnostic(diagnostic.ToDiagnostic());
                }
                if (shader.CanEmit)
                {
                    spc.AddSource(shader.HintName, CSharpEmitter.EmitShaderClass(shader, ShaderClassKind.Particle));
                }
            });

            var grids = context.SyntaxProvider.ForAttributeWithMetadataName(
                "Aibou.VFX.AibouGridAttribute",
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, ct) => TranslateGrid(ctx, ct));
            context.RegisterSourceOutput(grids, static (spc, shader) =>
            {
                foreach (DiagnosticInfo diagnostic in shader.Diagnostics)
                {
                    spc.ReportDiagnostic(diagnostic.ToDiagnostic());
                }
                if (shader.CanEmit)
                {
                    spc.AddSource(shader.HintName, CSharpEmitter.EmitShaderClass(shader, ShaderClassKind.Grid));
                }
            });

            IncrementalValuesProvider<ShaderResult> sourceModules = context.SyntaxProvider.ForAttributeWithMetadataName(
                ShaderModuleAttributeName,
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, ct) => ShaderTranslator.TranslateModule((INamedTypeSymbol)ctx.TargetSymbol, ctx.SemanticModel.Compilation, ct))
                .Where(static result => result is not null)
                .Select(static (result, _) => result!);

            // Only the renderer owns the source adapter. Consumers need their module registry, not a second adapter.
            IncrementalValueProvider<bool> hasSourceProvider = context.CompilationProvider.Select(
                static (compilation, _) => compilation.Assembly.GetTypeByMetadataName(ShaderSourceProviderInterfaceName) is not null);

            context.RegisterSourceOutput(sourceModules, static (spc, shader) =>
            {
                foreach (DiagnosticInfo diagnostic in shader.Diagnostics)
                {
                    spc.ReportDiagnostic(diagnostic.ToDiagnostic());
                }

                if (shader.CanEmit)
                {
                    spc.AddSource(shader.HintName, CSharpEmitter.EmitShaderClass(shader));
                }
            });

            context.RegisterSourceOutput(shaders, static (spc, shader) =>
            {
                foreach (DiagnosticInfo diagnostic in shader.Diagnostics)
                {
                    spc.ReportDiagnostic(diagnostic.ToDiagnostic());
                }

                if (shader.CanEmit)
                {
                    spc.AddSource(shader.HintName, CSharpEmitter.EmitShaderClass(shader));
                }
            });

            IncrementalValueProvider<((ImmutableArray<ShaderResult> Shaders, ImmutableArray<ShaderResult> SourceModules) All, bool HasProvider)> registry =
                shaders.Collect().Combine(particles.Collect()).Select(static (pair, _) =>
                    pair.Left.AddRange(pair.Right)).Combine(grids.Collect()).Select(static (pair, _) =>
                    pair.Left.AddRange(pair.Right)).Combine(sourceModules.Collect()).Combine(hasSourceProvider);
            var registryWithAssemblyName = registry.Combine(context.CompilationProvider.Select(
                static (compilation, _) => compilation.AssemblyName));

            context.RegisterSourceOutput(registryWithAssemblyName, static (spc, input) =>
            {
                ImmutableArray<ShaderResult> all = input.Left.All.Shaders.AddRange(input.Left.All.SourceModules);
                if (all.IsEmpty)
                {
                    return;
                }
                CSharpEmitter.ValidateUniqueStableIds(spc, all);
                string registryName = input.Right switch
                {
                    "Aibou.Rendering.Sprites" => "SpriteGeneratedShaderRegistry",
                    "Aibou.Rendering.VirtualGeometry" => "VirtualGeometryGeneratedShaderRegistry",
                    "Aibou.Rendering.PathTracing" => "PathTracingGeneratedShaderRegistry",
                    _ => "GeneratedShaderRegistry"
                };
                spc.AddSource("Aibou.Shaders.Generated.GeneratedShaderRegistry.g.cs",
                    CSharpEmitter.EmitRegistry(all, input.Left.HasProvider, registryName));
            });
        }

        private static ShaderResult Translate(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
        {
            var type = (INamedTypeSymbol)context.TargetSymbol;
            AttributeData attribute = context.Attributes[0];
            return ShaderTranslator.Translate(type, attribute, context.SemanticModel.Compilation, cancellationToken);
        }

        private static ShaderResult TranslateParticle(GeneratorAttributeSyntaxContext context, CancellationToken ct)
        {
            // Bind the implicit dispatch in the author's compilation, not as a second generator's output.
            var declaration = (ClassDeclarationSyntax)context.TargetNode;
            var tree = declaration.SyntaxTree;
            var root = tree.GetRoot(ct);
            var wrapper = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration("""
                static class DispatchWrapper
                {
                    [global::Aibou.Shaders.ConstantBuffer, global::Aibou.Shaders.ShaderBinding(0, 0)]
                    private static global::Aibou.VFX.VFXFrame VFXUniforms;
                    [global::Aibou.Shaders.ShaderBinding(0, 1)]
                    private static global::Aibou.Shaders.GpuRwStructuredBuffer<global::Aibou.VFX.VFXPoint> VFXBuffer;
                    [global::Aibou.Shaders.ShaderEntry(global::Aibou.Shaders.ShaderStageKind.Compute)]
                    [global::Aibou.Shaders.NumThreads(64, 1, 1)]
                    public static void VFXDispatch([global::Aibou.Shaders.SvDispatchThreadId] global::Aibou.Shaders.UInt3 threadId)
                    {
                        uint slot = threadId.x;
                        if (slot >= VFXUniforms.Count) { return; }
                        global::Aibou.VFX.VFXFrame inputFrame = default;
                        inputFrame.Time = VFXUniforms.Time;
                        inputFrame.DeltaTime = VFXUniforms.DeltaTime;
                        inputFrame.Count = VFXUniforms.Count;
                        inputFrame.Seed = VFXUniforms.Seed;
                        inputFrame.Control0 = VFXUniforms.Control0;
                        inputFrame.Control1 = VFXUniforms.Control1;
                        VFXBuffer[slot] = Update(VFXBuffer[slot], inputFrame, slot);
                    }
                }
                """)!;
            var marker = new SyntaxAnnotation();
            var replacement = declaration.AddMembers(wrapper.Members.ToArray()).WithAdditionalAnnotations(marker);
            var augmented = tree.WithRootAndOptions(root.ReplaceNode(declaration, replacement), tree.Options);
            var compilation = context.SemanticModel.Compilation.ReplaceSyntaxTree(tree, augmented);
            var node = (ClassDeclarationSyntax)augmented.GetRoot(ct).GetAnnotatedNodes(marker).Single();
            var type = compilation.GetSemanticModel(augmented).GetDeclaredSymbol(node, ct)!;
            var attribute = type.GetAttributes().First(a => a.AttributeClass?.ToDisplayString() == "Aibou.VFX.AibouVFXAttribute");
            bool valid = type.GetMembers("Update").OfType<IMethodSymbol>().Any(m =>
                m.IsStatic && !m.IsGenericMethod && !m.ReturnsByRef && !m.ReturnsByRefReadonly &&
                m.ReturnType.ToDisplayString() == "Aibou.VFX.VFXPoint" && m.Parameters.Length == 3 &&
                m.Parameters.All(p => p.RefKind == RefKind.None) &&
                m.Parameters[0].Type.ToDisplayString() == "Aibou.VFX.VFXPoint" &&
                m.Parameters[1].Type.ToDisplayString() == "Aibou.VFX.VFXFrame" &&
                m.Parameters[2].Type.SpecialType == SpecialType.System_UInt32);
            if (!valid || type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is AibouShaderAttributeName or "Aibou.VFX.AibouGridAttribute"))
            {
                var diagnostic = DiagnosticInfo.Create("AIBOU001",
                    "Use [AibouVFX] without [AibouShader] and declare static VFXPoint Update(VFXPoint particle, VFXFrame frame, uint slot)",
                    declaration.Identifier.GetLocation());
                return new ShaderResult("", type.Name, "", "", 0, 0, null, null, null, null, "",
                    default, default, new EquatableArray<DiagnosticInfo>(ImmutableArray.Create(diagnostic)), false);
            }
            return ShaderTranslator.Translate(type, attribute, compilation, ct);
        }

        private static ShaderResult TranslateGrid(GeneratorAttributeSyntaxContext context, CancellationToken ct)
        {
            var declaration = (ClassDeclarationSyntax)context.TargetNode;
            var tree = declaration.SyntaxTree;
            var root = tree.GetRoot(ct);
            var wrapper = (ClassDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration("""
                static class DispatchWrapper
                {
                    [global::Aibou.Shaders.ConstantBuffer, global::Aibou.Shaders.ShaderBinding(0, 0)]
                    private static global::Aibou.VFX.VFXGridFrame GridUniforms;
                    [global::Aibou.Shaders.ShaderBinding(0, 1)]
                    private static global::Aibou.Shaders.GpuStructuredBuffer<global::Aibou.Shaders.Float4> GridSource;
                    [global::Aibou.Shaders.ShaderBinding(0, 2, Register = 0)]
                    private static global::Aibou.Shaders.GpuRwStructuredBuffer<global::Aibou.Shaders.Float4> GridTarget;

                    private static global::Aibou.Shaders.Float4 Read(int x, int y, int z)
                    {
                        int cx = global::Aibou.Shaders.ShaderMath.Clamp(x, 0, (int)GridUniforms.Width - 1);
                        int cy = global::Aibou.Shaders.ShaderMath.Clamp(y, 0, (int)GridUniforms.Height - 1);
                        int cz = global::Aibou.Shaders.ShaderMath.Clamp(z, 0, (int)GridUniforms.Depth - 1);
                        uint index = (uint)((cz * (int)GridUniforms.Height + cy) * (int)GridUniforms.Width + cx);
                        return GridSource[index];
                    }

                    private static global::Aibou.Shaders.Float4 Sample(global::Aibou.Shaders.Float3 coord)
                    {
                        global::Aibou.Shaders.Float3 maxCoord = new global::Aibou.Shaders.Float3(
                            (float)(GridUniforms.Width - 1u),
                            (float)(GridUniforms.Height - 1u),
                            (float)(GridUniforms.Depth - 1u));
                        global::Aibou.Shaders.Float3 p = global::Aibou.Shaders.ShaderMath.Clamp(
                            coord,
                            new global::Aibou.Shaders.Float3(0.0f, 0.0f, 0.0f),
                            maxCoord);
                        int x0 = (int)global::Aibou.Shaders.ShaderMath.Floor(p.x);
                        int y0 = (int)global::Aibou.Shaders.ShaderMath.Floor(p.y);
                        int z0 = (int)global::Aibou.Shaders.ShaderMath.Floor(p.z);
                        float fx = p.x - (float)x0;
                        float fy = p.y - (float)y0;
                        float fz = p.z - (float)z0;
                        global::Aibou.Shaders.Float4 c00 = global::Aibou.Shaders.ShaderMath.Lerp(Read(x0, y0, z0), Read(x0 + 1, y0, z0), fx);
                        global::Aibou.Shaders.Float4 c10 = global::Aibou.Shaders.ShaderMath.Lerp(Read(x0, y0 + 1, z0), Read(x0 + 1, y0 + 1, z0), fx);
                        global::Aibou.Shaders.Float4 c01 = global::Aibou.Shaders.ShaderMath.Lerp(Read(x0, y0, z0 + 1), Read(x0 + 1, y0, z0 + 1), fx);
                        global::Aibou.Shaders.Float4 c11 = global::Aibou.Shaders.ShaderMath.Lerp(Read(x0, y0 + 1, z0 + 1), Read(x0 + 1, y0 + 1, z0 + 1), fx);
                        global::Aibou.Shaders.Float4 c0 = global::Aibou.Shaders.ShaderMath.Lerp(c00, c10, fy);
                        global::Aibou.Shaders.Float4 c1 = global::Aibou.Shaders.ShaderMath.Lerp(c01, c11, fy);
                        return global::Aibou.Shaders.ShaderMath.Lerp(c0, c1, fz);
                    }

                    [global::Aibou.Shaders.ShaderEntry(global::Aibou.Shaders.ShaderStageKind.Compute)]
                    [global::Aibou.Shaders.NumThreads(8, 8, 1)]
                    public static void GridDispatch([global::Aibou.Shaders.SvDispatchThreadId] global::Aibou.Shaders.UInt3 threadId)
                    {
                        if (threadId.x >= GridUniforms.Width || threadId.y >= GridUniforms.Height || threadId.z >= GridUniforms.Depth) { return; }
                        global::Aibou.VFX.VFXGridFrame inputFrame = default;
                        inputFrame.Width = GridUniforms.Width;
                        inputFrame.Height = GridUniforms.Height;
                        inputFrame.Depth = GridUniforms.Depth;
                        inputFrame.Seed = GridUniforms.Seed;
                        inputFrame.Time = GridUniforms.Time;
                        inputFrame.DeltaTime = GridUniforms.DeltaTime;
                        inputFrame.Pad0 = GridUniforms.Pad0;
                        inputFrame.Pad1 = GridUniforms.Pad1;
                        inputFrame.Control0 = GridUniforms.Control0;
                        inputFrame.Control1 = GridUniforms.Control1;
                        global::Aibou.Shaders.Int3 cell = new global::Aibou.Shaders.Int3((int)threadId.x, (int)threadId.y, (int)threadId.z);
                        uint index = (threadId.z * GridUniforms.Height + threadId.y) * GridUniforms.Width + threadId.x;
                        GridTarget[index] = Update(cell, inputFrame);
                    }
                }
                """)!;
            var marker = new SyntaxAnnotation();
            var replacement = declaration.AddMembers(wrapper.Members.ToArray()).WithAdditionalAnnotations(marker);
            var augmented = tree.WithRootAndOptions(root.ReplaceNode(declaration, replacement), tree.Options);
            var compilation = context.SemanticModel.Compilation.ReplaceSyntaxTree(tree, augmented);
            var node = (ClassDeclarationSyntax)augmented.GetRoot(ct).GetAnnotatedNodes(marker).Single();
            var type = compilation.GetSemanticModel(augmented).GetDeclaredSymbol(node, ct)!;
            var attribute = type.GetAttributes().First(a => a.AttributeClass?.ToDisplayString() == "Aibou.VFX.AibouGridAttribute");
            bool valid = type.GetMembers("Update").OfType<IMethodSymbol>().Any(m =>
                m.IsStatic && !m.IsGenericMethod && !m.ReturnsByRef && !m.ReturnsByRefReadonly &&
                m.ReturnType.ToDisplayString() == "Aibou.Shaders.Float4" && m.Parameters.Length == 2 &&
                m.Parameters.All(p => p.RefKind == RefKind.None) &&
                m.Parameters[0].Type.ToDisplayString() == "Aibou.Shaders.Int3" &&
                m.Parameters[1].Type.ToDisplayString() == "Aibou.VFX.VFXGridFrame");
            if (!valid || type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is AibouShaderAttributeName or "Aibou.VFX.AibouVFXAttribute"))
            {
                var diagnostic = DiagnosticInfo.Create("AIBOU001",
                    "Use [AibouGrid] without [AibouShader] or [AibouVFX] and declare static Float4 Update(Int3 cell, VFXGridFrame frame)",
                    declaration.Identifier.GetLocation());
                return new ShaderResult("", type.Name, "", "", 0, 0, null, null, null, null, "",
                    default, default, new EquatableArray<DiagnosticInfo>(ImmutableArray.Create(diagnostic)), false);
            }
            return ShaderTranslator.Translate(type, attribute, compilation, ct);
        }
    }

    internal enum ShaderClassKind
    {
        Shader,
        Particle,
        Grid,
    }

    /// <summary>
    /// Emits the C# side of generated shaders.
    /// </summary>
    internal static class CSharpEmitter
    {
        public static void ValidateUniqueStableIds(SourceProductionContext context, ImmutableArray<ShaderResult> shaders)
        {
            var seen = new Dictionary<string, string>(System.StringComparer.Ordinal);
            foreach (ShaderResult shader in shaders.Where(result => result.CanEmit && !string.IsNullOrEmpty(result.ContractJson)))
            {
                foreach (string id in shader.StableIds)
                {
                    if (seen.TryGetValue(id, out string? previous))
                    {
                        context.ReportDiagnostic(Diagnostic.Create(
                            ShaderDiagnostics.Get("AIBOU091"),
                            Location.None,
                            "Stable shader ID '" + id + "' is shared by '" + previous + "' and '" + shader.ModuleName + "'"));
                    }
                    else
                    {
                        seen.Add(id, shader.ModuleName);
                    }
                }
            }
        }

        public static string EmitShaderClass(ShaderResult shader, ShaderClassKind kind = ShaderClassKind.Shader)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated>");
            sb.AppendLine("//     Generated by Aibou.Shaders.Generator. Do not edit.");
            sb.AppendLine("// </auto-generated>");
            sb.AppendLine("#nullable enable");
            sb.AppendLine();
            string indent = string.Empty;
            if (shader.Namespace.Length > 0)
            {
                sb.Append("namespace ").AppendLine(shader.Namespace);
                sb.AppendLine("{");
                indent = "    ";
            }

            sb.Append(indent).Append("static partial class ").AppendLine(shader.ClassName);
            sb.Append(indent).AppendLine("{");
            string member = indent + "    ";
            sb.Append(member).Append("internal const string __AibouShaderManifest = ")
                .Append(Literal(shader.ContractJson)).AppendLine(";");
            sb.Append(member).Append("internal const string __AibouShaderHlslPath = ")
                .Append(Literal(shader.HlslPath ?? string.Empty)).AppendLine(";");
            sb.Append(member).Append("internal const string __AibouShaderWgslPath = ")
                .Append(Literal(shader.WgslPath ?? string.Empty)).AppendLine(";");
            sb.Append(member).Append("internal const string __AibouShaderHlslProfile = ")
                .Append(Literal(shader.MinimumHlslShaderModel)).AppendLine(";");
            foreach (EntryArtifactInfo artifact in shader.EntryArtifacts)
            {
                string field = EntryField(artifact);
                EmitCompressedSource(sb, member, field, artifact.Source, "internal", artifact.SourceReferences);
                sb.Append(member).Append("internal const string ").Append(field).Append("Path = ")
                    .Append(Literal(artifact.LogicalPath)).AppendLine(";");
                sb.Append(member).Append("internal const string ").Append(field).Append("Profile = ")
                    .Append(Literal(artifact.Profile ?? string.Empty)).AppendLine(";");
                if (artifact.SourceReferences.Count == 0)
                {
                    sb.Append(member).Append("internal const string ").Append(field).Append("Fingerprint = ")
                        .Append(Literal(artifact.Fingerprint)).AppendLine(";");
                }
                else
                {
                    sb.Append(member).Append("internal static string ").Append(field).Append("Fingerprint => ")
                        .Append(RuntimeFingerprint(artifact.Language, artifact.Profile, field, new[] { artifact.EntryId }))
                        .AppendLine(";");
                }
            }
            if (shader.Hlsl is not null)
            {
                EmitCompressedSource(sb, member, "Hlsl", shader.Hlsl, "public", shader.HlslSourceReferences);
                sb.AppendLine();
            }

            if (shader.Wgsl is not null)
            {
                EmitCompressedSource(sb, member, "Wgsl", shader.Wgsl, "public", shader.WgslSourceReferences);
                sb.AppendLine();
            }

            sb.Append(member).AppendLine("/// <summary>The versioned shader contract generated for this declaration.</summary>");
            sb.Append(member).Append("public static global::Aibou.Shaders.Contracts.ShaderContract Contract { get; } = ")
                .Append("global::Aibou.Shaders.Contracts.ShaderContractCodec.Deserialize(__AibouShaderManifest);").AppendLine();
            sb.AppendLine();
            EmitTypedReferences(sb, shader, member);
            if (shader.HasRHIBindings && !shader.BindingSetters.Items.IsEmpty)
            {
                EmitBindingSetters(sb, shader.BindingSetters, member);
            }
            if (shader.Surfaces.Items.Any(surface => surface.Parameters.Count > 0))
            {
                EmitSurfaceParameterSetters(sb, shader, member);
            }

            EmitCreateModule(sb, shader, member);
            if (kind == ShaderClassKind.Particle)
            {
                sb.Append(member).AppendLine("/// <summary>CPU update and generated compute entry for this particle kernel.</summary>");
                sb.Append(member).AppendLine("public static global::Aibou.VFX.VFXKernel Kernel { get; } = new(Module, Pass, Update);");
            }
            else if (kind == ShaderClassKind.Grid)
            {
                sb.Append(member).AppendLine("private static global::Aibou.Shaders.Float4 Read(int x, int y, int z) => global::Aibou.VFX.VFXGridRuntime.Read(x, y, z);");
                sb.Append(member).AppendLine("private static global::Aibou.Shaders.Float4 Sample(global::Aibou.Shaders.Float3 coord) => global::Aibou.VFX.VFXGridRuntime.Sample(coord);");
                sb.Append(member).AppendLine("/// <summary>CPU update and generated compute entry for this grid kernel.</summary>");
                sb.Append(member).AppendLine("public static global::Aibou.VFX.VFXGridKernel Kernel { get; } = new(Module, Pass, Update);");
            }
            sb.Append(indent).AppendLine("}");
            if (shader.Namespace.Length > 0)
            {
                sb.AppendLine("}");
            }

            return sb.ToString();
        }

        private static void EmitCompressedSource(
            StringBuilder sb,
            string member,
            string name,
            string source,
            string accessibility,
            EquatableArray<ShaderSourceReference> sourceReferences = default)
        {
            byte[] sourceBytes = Encoding.UTF8.GetBytes(source);
            byte[] compressedBytes;
            using (var compressedStream = new MemoryStream())
            {
                using (var deflateStream = new DeflateStream(compressedStream, CompressionLevel.Optimal, leaveOpen: true))
                {
                    deflateStream.Write(sourceBytes, 0, sourceBytes.Length);
                }

                compressedBytes = compressedStream.ToArray();
            }

            string compressedName = name + "Compressed";
            string cacheName = name + "Cache";
            sb.Append(member).Append("private static global::System.ReadOnlySpan<byte> ").Append(compressedName).AppendLine(" => new byte[]");
            sb.Append(member).AppendLine("{");
            for (int i = 0; i < compressedBytes.Length; i++)
            {
                if (i % 16 == 0)
                {
                    sb.Append(member).Append("    ");
                }

                sb.Append("0x").Append(compressedBytes[i].ToString("X2", System.Globalization.CultureInfo.InvariantCulture)).Append(", ");
                if (i % 16 == 15 || i == compressedBytes.Length - 1)
                {
                    sb.AppendLine();
                }
            }

            sb.Append(member).AppendLine("};");
            sb.Append(member).Append("private static readonly global::System.Lazy<string> ").Append(cacheName)
                .Append(" = new global::System.Lazy<string>(() => global::Aibou.Shaders.GeneratedShaderSourceCodec.Decode(")
                .Append(compressedName).Append(", ").Append(sourceBytes.Length)
                .Append(")");
            foreach (ShaderSourceReference reference in sourceReferences)
            {
                sb.Append(".Replace(").Append(Literal(reference.Marker)).Append(", ")
                    .Append(reference.ModuleType).Append('.').Append(reference.PropertyName)
                    .Append(".Replace(\"#pragma once\", global::System.String.Empty, global::System.StringComparison.Ordinal), global::System.StringComparison.Ordinal)");
            }

            sb.AppendLine(");");
            if (accessibility == "public")
            {
                string language = name == "Hlsl" ? "HLSL" : "WGSL";
                sb.Append(member).Append("/// <summary>The generated ").Append(language).AppendLine(" source of this shader.</summary>");
            }

            sb.Append(member).Append(accessibility).Append(" static string ").Append(name)
                .Append(" => ").Append(cacheName).AppendLine(".Value;");
        }

        private static void EmitBindings(StringBuilder sb, EquatableArray<BindingInfo> bindings, string indent)
        {
            sb.Append(indent).AppendLine("    {");
            foreach (BindingInfo binding in bindings)
            {
                sb.Append(indent).Append("        new global::Aibou.Shaders.ShaderBindingEntry(")
                    .Append(binding.Group).Append("u, ").Append(binding.Binding)
                    .Append("u, (global::Aibou.Shaders.ShaderBindingKind)").Append(binding.Kind)
                    .Append(", (global::Aibou.Shaders.ShaderBindingSampleType)").Append(binding.SampleType)
                    .Append(", (global::Aibou.Shaders.ShaderBindingVisibility)").Append(binding.Visibility)
                    .Append(", (global::Aibou.Shaders.ShaderBindingSamplerType)").Append(binding.SamplerType)
                    .Append(", ").Append(binding.HasDynamicOffset ? "true" : "false").AppendLine("),");
            }
        }

        private static void EmitBindingSetters(StringBuilder sb, EquatableArray<BindingSetterInfo> bindings, string member)
        {
            string indent = member + "    ";
            sb.Append(indent).AppendLine("/// <summary>Provides typed setters for this shader's declared resource bindings.</summary>");
            sb.Append(indent).AppendLine("public static class Bindings");
            sb.Append(indent).AppendLine("{");
            foreach (BindingSetterInfo binding in bindings)
            {
                string name = char.ToUpperInvariant(binding.Name[0]) + binding.Name.Substring(1);
                if (name != binding.Name && bindings.Items.Any(other => other.Name == name))
                {
                    name = binding.Name;
                }
                sb.Append(indent).Append("    /// <summary>Binds ").Append(binding.Name).AppendLine(" for this shader.</summary>");
                switch (binding.SetterKind)
                {
                    case 0:
                        sb.Append(indent).Append("    ").Append(binding.IsPrivatePayload ? "private" : "public").Append(" static void Set").Append(name)
                            .Append("(global::Aibou.RHI.IRHICommandList cmd, in ").Append(binding.Type).AppendLine(" value)");
                        sb.Append(indent).AppendLine("    {");
                        sb.Append(indent).Append("        if (global::System.Runtime.CompilerServices.Unsafe.SizeOf<")
                            .Append(binding.Type).Append(">() != ").Append(binding.ByteSize)
                            .Append("u) throw new global::System.InvalidOperationException(\"Inline shader constant layout mismatch for ")
                            .Append(binding.Name).AppendLine(".\");");
                        sb.Append(indent).Append("        cmd.SetShaderConstants(").Append(binding.Group).Append("u, ")
                            .Append(binding.Binding).Append("u, global::System.Runtime.InteropServices.MemoryMarshal.Cast<")
                            .Append(binding.Type).AppendLine(", uint>(global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in value), 1)));");
                        sb.Append(indent).AppendLine("    }");
                        break;
                    case 1:
                        sb.Append(indent).Append("    public static void Set").Append(name)
                            .Append("(global::Aibou.RHI.IRHICommandList cmd, global::Aibou.RHI.RHIBufferHandle buffer, ulong offsetBytes = 0)")
                            .AppendLine();
                        sb.Append(indent).Append("        => cmd.SetShaderBuffer(").Append(binding.Group).Append("u, ")
                            .Append(binding.Binding).Append("u, (global::Aibou.RHI.RHIBindingKind)").Append(binding.RHIKind)
                            .AppendLine(", buffer, offsetBytes);");
                        break;
                    case 2:
                        sb.Append(indent).Append("    public static void Set").Append(name)
                            .Append("(global::Aibou.RHI.IRHICommandList cmd, global::Aibou.RHI.RHITextureHandle texture)")
                            .AppendLine();
                        sb.Append(indent).Append("        => cmd.SetShaderTexture(").Append(binding.Group).Append("u, ")
                            .Append(binding.Binding).Append("u, texture");
                        if (binding.RHIKind == 7)
                        {
                            sb.Append(", writable: true");
                        }

                        sb.AppendLine(");");
                        break;
                    case 3:
                        sb.Append(indent).Append("    public static void Set").Append(name)
                            .Append("(global::Aibou.RHI.IRHICommandList cmd, global::Aibou.RHI.RHIBindingSamplerType sampler)")
                            .AppendLine();
                        sb.Append(indent).Append("        => cmd.SetShaderSampler(").Append(binding.Group).Append("u, ")
                            .Append(binding.Binding).AppendLine("u, sampler);");
                        break;
                }
            }

            sb.Append(indent).AppendLine("}");
            sb.AppendLine();
        }

        private static void EmitSurfaceParameterSetters(StringBuilder sb, ShaderResult shader, string member)
        {
            SurfaceParameterInfo[] parameters = shader.Surfaces.Items
                .SelectMany(surface => surface.Parameters.Items)
                .OrderBy(parameter => parameter.Row)
                .ToArray();
            string indent = member + "    ";
            sb.Append(indent).AppendLine("/// <summary>Provides typed accessors for the declared custom material rows.</summary>");
            sb.Append(indent).AppendLine("public static class Parameters");
            sb.Append(indent).AppendLine("{");
            foreach (SurfaceParameterInfo parameter in parameters)
            {
                string name = char.ToUpperInvariant(parameter.Name[0]) + parameter.Name.Substring(1);
                string method = ShaderStableIds.EscapeIdentifier("Set" + name);
                string customName = "custom" + parameter.Row.ToString(System.Globalization.CultureInfo.InvariantCulture);
                int layoutVersion = shader.Surfaces.Items
                    .First(surface => surface.Parameters.Items.Contains(parameter))
                    .LayoutVersion;
                if (shader.HasRenderScene)
                {
                    string valueType = parameter.IsVector ? "global::System.Numerics.Vector4" : "float";
                    string sceneSetter = parameter.IsVector ? "SetMaterialCustomVector" : "SetMaterialCustomScalar";
                    sb.Append(indent).Append("    public static bool ").Append(method)
                        .Append("(global::Aibou.Rendering.RenderScene scene, uint instanceId, ")
                        .Append(valueType).AppendLine(" value)");
                    sb.Append(indent).AppendLine("        => scene." + sceneSetter + "(instanceId, " + Literal(customName) + ", value);");
                    sb.Append(indent).Append("    public static bool ").Append(ShaderStableIds.EscapeIdentifier("Clear" + name))
                        .AppendLine("(global::Aibou.Rendering.RenderScene scene, uint instanceId)");
                    sb.Append(indent).Append("        => scene.ClearMaterialCustomOverride(instanceId, ")
                        .Append(Literal(customName)).AppendLine(");");
                }

                if (shader.HasAibouMaterial)
                {
                    string materialSetter = parameter.IsVector ? "SetVector" : "SetScalar";
                    string valueType = parameter.IsVector ? "global::System.Numerics.Vector4" : "float";
                    string surfaceName = shader.Surfaces.Items
                        .First(surface => surface.Parameters.Items.Contains(parameter))
                        .Name;
                    sb.Append(indent).Append("    public static void ").Append(method)
                        .Append("(global::Aibou.Content.Assets.AibouMaterial material, ")
                        .Append(valueType).AppendLine(" value)");
                    sb.Append(indent).Append("    {").AppendLine();
                    sb.Append(indent).Append("        if (material.ShaderSurfaceLayoutVersion != ")
                        .Append(layoutVersion).AppendLine(")");
                    sb.Append(indent).AppendLine("        {");
                    sb.Append(indent).Append("            throw new global::System.InvalidOperationException(")
                        .Append(Literal("Surface '" + surfaceName + "' requires material layout version " +
                            layoutVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                            ". Migrate the material and set ShaderSurfaceLayoutVersion when creating it, or recook its content."))
                        .AppendLine(");");
                    sb.Append(indent).AppendLine("        }");
                    sb.Append(indent).Append("        material.").Append(materialSetter).Append("(")
                        .Append(Literal(customName)).AppendLine(", value);");
                    sb.Append(indent).AppendLine("    }");
                }
            }

            sb.Append(indent).AppendLine("}");
            sb.AppendLine();
        }

        private static void EmitCreateModule(StringBuilder sb, ShaderResult shader, string member)
        {
            string arg = member + "    ";
            sb.Append(member).AppendLine("/// <summary>The description of this generated shader module.</summary>");
            sb.Append(member).Append("public static global::Aibou.Shaders.GeneratedShaderModule Module { get; } = ")
                .AppendLine(shader.Surfaces.Count > 0 ? "CreateModule();" : "CreateModuleCore(Contract);");
            sb.Append(member).AppendLine("private static global::Aibou.Shaders.GeneratedShaderModule CreateModuleCore(global::Aibou.Shaders.Contracts.ShaderContract contract)");
            sb.Append(member).AppendLine("{");
            sb.Append(arg).Append("return new global::Aibou.Shaders.GeneratedShaderModule(").Append(Literal(shader.ModuleName)).AppendLine(",");
            sb.Append(arg).AppendLine("    new global::Aibou.Shaders.GeneratedShaderArtifact[]");
            sb.Append(arg).AppendLine("    {");
            if (shader.Hlsl is not null && shader.HlslPath is not null)
            {
                sb.Append(arg).Append("        new global::Aibou.Shaders.GeneratedShaderArtifact(global::Aibou.Shaders.ShaderLanguage.Hlsl, Hlsl, ")
                    .Append(Literal(shader.HlslPath)).Append(", ").Append(Literal(shader.MinimumHlslShaderModel))
                    .Append(", fingerprint: ").Append(shader.HlslSourceReferences.Count == 0
                        ? Literal(ShaderArtifactFingerprint.Compute(
                            (int)ShaderLanguage.Hlsl, shader.MinimumHlslShaderModel, shader.Hlsl!, shader.Entries.Select(entry => entry.AssetId)))
                        : RuntimeFingerprint((int)ShaderLanguage.Hlsl, shader.MinimumHlslShaderModel, "Hlsl", shader.Entries.Select(entry => entry.AssetId)))
                    .AppendLine("),");
            }

            if (shader.Wgsl is not null && shader.WgslPath is not null)
            {
                sb.Append(arg).Append("        new global::Aibou.Shaders.GeneratedShaderArtifact(global::Aibou.Shaders.ShaderLanguage.Wgsl, Wgsl, ")
                    .Append(Literal(shader.WgslPath)).AppendLine(", bindings: new global::Aibou.Shaders.ShaderBindingEntry[]");
                EmitBindings(sb, shader.Bindings, arg);
                sb.Append(arg).AppendLine("        },");
                sb.Append(arg).Append("            fingerprint: ").Append(shader.WgslSourceReferences.Count == 0
                        ? Literal(ShaderArtifactFingerprint.Compute(
                            (int)ShaderLanguage.Wgsl, null, shader.Wgsl!, shader.Entries.Select(entry => entry.AssetId)))
                        : RuntimeFingerprint((int)ShaderLanguage.Wgsl, null, "Wgsl", shader.Entries.Select(entry => entry.AssetId)))
                    .AppendLine("),");
            }

            foreach (EntryArtifactInfo artifact in shader.EntryArtifacts)
            {
                sb.Append(arg).Append("        new global::Aibou.Shaders.GeneratedShaderArtifact((global::Aibou.Shaders.ShaderLanguage)")
                    .Append(artifact.Language).Append(", ").Append(EntryField(artifact)).Append(", ")
                    .Append(Literal(artifact.LogicalPath)).Append(", ").Append(Literal(artifact.Profile ?? string.Empty));
                if (artifact.Language == (int)ShaderLanguage.Wgsl)
                {
                    sb.AppendLine(", bindings: new global::Aibou.Shaders.ShaderBindingEntry[]");
                    EmitBindings(sb, artifact.Bindings, arg);
                    sb.Append(arg).AppendLine("        },");
                    sb.Append(arg).Append("            fingerprint: ");
                }
                else
                {
                    sb.Append(", fingerprint: ");
                }

                sb.Append(artifact.SourceReferences.Count == 0
                        ? Literal(artifact.Fingerprint)
                        : RuntimeFingerprint(artifact.Language, artifact.Profile, EntryField(artifact), new[] { artifact.EntryId }))
                    .Append(", entryIds: new string[] { ").Append(Literal(artifact.EntryId)).AppendLine(" }),");
            }

            sb.Append(arg).AppendLine("    },");
            sb.Append(arg).AppendLine("    new global::Aibou.Shaders.GeneratedShaderEntry[]");
            sb.Append(arg).AppendLine("    {");
            foreach (EntryInfo entry in shader.Entries)
            {
                sb.Append(arg).Append("        new global::Aibou.Shaders.GeneratedShaderEntry(")
                    .Append(Literal(entry.Name)).Append(", (global::Aibou.Shaders.ShaderStageKind)").Append(entry.Stage)
                    .Append(", ").Append(entry.X).Append(", ").Append(entry.Y).Append(", ").Append(entry.Z)
                    .Append(", (global::Aibou.Shaders.ShaderFeature)").Append(entry.RequiredFeatures)
                    .Append(", ").Append(Literal(entry.AssetId)).Append(", ").Append(Literal(entry.FallbackEntryId)).AppendLine("),");
            }

            sb.Append(arg).Append("    }, (global::Aibou.Shaders.ShaderFeature)").Append(shader.RequiredFeatures).AppendLine(",");
            sb.Append(arg).AppendLine("    contract);");
            sb.Append(member).AppendLine("}");
            sb.AppendLine();

            if (shader.Surfaces.Count > 0)
            {
                sb.Append(member).AppendLine("/// <summary>Creates a fresh shader module and contract from the current generated declaration.</summary>");
                sb.Append(member).AppendLine("public static global::Aibou.Shaders.GeneratedShaderModule CreateModule()");
                sb.Append(member).AppendLine("    => CreateModuleCore(global::Aibou.Shaders.Contracts.ShaderContractCodec.Deserialize(__AibouShaderManifest));");
                sb.AppendLine();
            }
        }

        private static void EmitTypedReferences(StringBuilder sb, ShaderResult shader, string member)
        {
            string indent = member + "    ";
            if (shader.Entries.Count > 0)
            {
                sb.Append(indent).AppendLine("/// <summary>Provides stable, typed references to shader entries.</summary>");
                sb.Append(indent).AppendLine("public static class Entries");
                sb.Append(indent).AppendLine("{");
                foreach (EntryInfo entry in shader.Entries)
                {
                    sb.Append(indent).Append("    public static global::Aibou.Shaders.Contracts.ShaderEntryReference ")
                        .Append(ShaderStableIds.EscapeIdentifier(entry.Name)).Append(" { get; } = new global::Aibou.Shaders.Contracts.ShaderEntryReference(")
                        .Append("new global::System.Guid(").Append(Literal(shader.ContractAssetId)).Append("), ")
                        .Append("new global::System.Guid(").Append(Literal(entry.AssetId)).Append("), ")
                        .Append("(global::Aibou.Shaders.ShaderStageKind)").Append(entry.Stage).AppendLine(");");
                }

                sb.Append(indent).AppendLine("}");
                sb.AppendLine();
            }

            if (shader.Programs.Count > 0)
            {
                sb.Append(indent).AppendLine("/// <summary>Provides stable, typed references to shader programs.</summary>");
                sb.Append(indent).AppendLine("public static class Programs");
                sb.Append(indent).AppendLine("{");
                foreach (ProgramInfo program in shader.Programs)
                {
                    sb.Append(indent).Append("    public static global::Aibou.Shaders.Contracts.ShaderProgramReference ")
                        .Append(ShaderStableIds.EscapeIdentifier(program.Name)).Append(" { get; } = new global::Aibou.Shaders.Contracts.ShaderProgramReference(")
                        .Append("new global::System.Guid(").Append(Literal(shader.ContractAssetId)).Append("), ")
                        .Append("new global::System.Guid(").Append(Literal(program.AssetId)).AppendLine("));");
                }

                sb.Append(indent).AppendLine("}");
                sb.AppendLine();
            }

            if (shader.HasPass && shader.Programs.Count == 1)
            {
                sb.Append(indent).AppendLine("/// <summary>Gets the unique unambiguous shader program.</summary>");
                sb.Append(indent).Append("public static global::Aibou.Shaders.Contracts.ShaderProgramReference Pass => Programs.")
                    .Append(ShaderStableIds.EscapeIdentifier(shader.Programs.Items[0].Name)).AppendLine(";");
                sb.AppendLine();
            }

            if (shader.Surfaces.Count > 0)
            {
                sb.Append(indent).AppendLine("/// <summary>Provides stable, typed references to shader surfaces.</summary>");
                sb.Append(indent).AppendLine("public static class Surfaces");
                sb.Append(indent).AppendLine("{");
                foreach (SurfaceInfo surface in shader.Surfaces)
                {
                    sb.Append(indent).AppendLine("    /// <summary>Gets the typed reference for this surface.</summary>");
                    sb.Append(indent).Append("    public static global::Aibou.Shaders.Contracts.ShaderSurfaceReference ")
                        .Append(ShaderStableIds.EscapeIdentifier(surface.Name)).Append(" { get; } = new global::Aibou.Shaders.Contracts.ShaderSurfaceReference(")
                        .Append("new global::System.Guid(").Append(Literal(shader.ContractAssetId)).Append("), ")
                        .Append("new global::System.Guid(").Append(Literal(surface.AssetId)).AppendLine("));");
                }

                sb.Append(indent).AppendLine("}");
                if (shader.Surfaces.Count == 1)
                {
                    sb.Append(indent).AppendLine("/// <summary>Gets this shader's single surface.</summary>");
                    sb.Append(indent).Append("public static global::Aibou.Shaders.Contracts.ShaderSurfaceReference Surface => Surfaces.")
                        .Append(ShaderStableIds.EscapeIdentifier(shader.Surfaces.Items[0].Name)).AppendLine(";");
                }

                sb.AppendLine();
            }

            var surfacePasses = shader.Surfaces.Items
                .SelectMany(surface => surface.Passes.Items.Select(pass => (Surface: surface, Pass: pass)))
                .OrderBy(pair => pair.Surface.Name, StringComparer.Ordinal)
                .ThenBy(pair => pair.Pass.Pass)
                .ToArray();
            if (surfacePasses.Length > 0)
            {
                sb.Append(indent).AppendLine("/// <summary>Provides typed references to declared surface pass overrides.</summary>");
                sb.Append(indent).AppendLine("public static class SurfacePasses");
                sb.Append(indent).AppendLine("{");
                foreach (var pair in surfacePasses)
                {
                    string property = ShaderStableIds.EscapeIdentifier(
                        pair.Surface.Name + "_" + (global::Aibou.Shaders.ShaderSurfacePass)pair.Pass.Pass);
                    sb.Append(indent).Append("    public static global::Aibou.Shaders.Contracts.ShaderSurfacePassReference ")
                        .Append(property).Append(" { get; } = new global::Aibou.Shaders.Contracts.ShaderSurfacePassReference(")
                        .Append("Surfaces.").Append(ShaderStableIds.EscapeIdentifier(pair.Surface.Name)).Append(", ")
                        .Append("(global::Aibou.Shaders.ShaderSurfacePass)").Append(pair.Pass.Pass).Append(", ")
                        .Append("Programs.").Append(ShaderStableIds.EscapeIdentifier(pair.Pass.ProgramName)).AppendLine(");");
                }

                sb.Append(indent).AppendLine("}");
                sb.AppendLine();
            }
        }

        public static string EmitRegistry(
            ImmutableArray<ShaderResult> shaders,
            bool hasProvider,
            string registryName = "GeneratedShaderRegistry")
        {
            List<ShaderResult> ordered = shaders.Where(s => s.CanEmit).OrderBy(s => s.HintName, System.StringComparer.Ordinal).ToList();
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated>");
            sb.AppendLine("//     Generated by Aibou.Shaders.Generator. Do not edit.");
            sb.AppendLine("// </auto-generated>");
            sb.AppendLine("#nullable enable");
            sb.AppendLine();
            sb.AppendLine("namespace Aibou.Shaders.Generated");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>Lists the shader modules generated from <c>[AibouShader]</c> classes in this assembly.</summary>");
            sb.Append("    internal static class ").AppendLine(registryName);
            sb.AppendLine("    {");
            sb.AppendLine("        internal static string DependencyFingerprint { get; } = ComputeDependencyFingerprint();");
            sb.AppendLine();
            sb.AppendLine("        private static string ComputeDependencyFingerprint()");
            sb.AppendLine("        {");
            sb.AppendLine("            string[] fingerprints = new string[]");
            sb.AppendLine("            {");
            foreach (ShaderResult shader in ordered)
            {
                string qualifiedName = QualifiedName(shader);
                sb.Append("                ")
                    .Append(shader.Hlsl is null
                        ? Literal(ShaderArtifactFingerprint.Compute(
                            (int)ShaderLanguage.Hlsl, shader.MinimumHlslShaderModel, string.Empty, new[] { shader.ContractJson }))
                        : RuntimeFingerprint(
                            (int)ShaderLanguage.Hlsl, shader.MinimumHlslShaderModel, qualifiedName + ".Hlsl", new[] { shader.ContractJson }))
                    .AppendLine(",");
                sb.Append("                ")
                    .Append(shader.Wgsl is null
                        ? Literal(ShaderArtifactFingerprint.Compute(
                            (int)ShaderLanguage.Wgsl, null, string.Empty, new[] { shader.ContractJson }))
                        : RuntimeFingerprint(
                            (int)ShaderLanguage.Wgsl, null, qualifiedName + ".Wgsl", new[] { shader.ContractJson }))
                    .AppendLine(",");
                foreach (EntryArtifactInfo artifact in shader.EntryArtifacts)
                {
                    sb.Append("                ").Append(qualifiedName).Append('.').Append(EntryField(artifact)).AppendLine("Fingerprint,");
                }
            }

            sb.AppendLine("            };");
            sb.AppendLine("            return global::Aibou.Shaders.GeneratedShaderSourceCodec.ComputeFingerprint(0, \"registry\", string.Empty, fingerprints);");
            sb.AppendLine("        }");
            sb.AppendLine("        private static readonly global::System.Collections.Generic.Dictionary<string, string> s_sources = CreateSources();");
            sb.AppendLine();
            sb.AppendLine("        /// <summary>Gets every generated shader module in this assembly.</summary>");
            sb.AppendLine("        public static global::System.Collections.Generic.IReadOnlyList<global::Aibou.Shaders.GeneratedShaderModule> Modules { get; } = new global::Aibou.Shaders.GeneratedShaderModule[]");
            sb.AppendLine("        {");
            foreach (ShaderResult shader in ordered.Where(s => s.ListInModules))
            {
                sb.Append("            ").Append(QualifiedName(shader)).AppendLine(".Module,");
            }

            sb.AppendLine("        };");
            sb.AppendLine();
            sb.AppendLine("        /// <summary>Gets every generated shader contract, including templates and source includes.</summary>");
            sb.AppendLine("        public static global::System.Collections.Generic.IReadOnlyList<global::Aibou.Shaders.Contracts.ShaderContract> Contracts { get; } = new global::Aibou.Shaders.Contracts.ShaderContract[]");
            sb.AppendLine("        {");
            foreach (ShaderResult shader in ordered)
            {
                sb.Append("            ").Append(QualifiedName(shader)).AppendLine(".Contract,");
            }

            sb.AppendLine("        };");
            sb.AppendLine();
            sb.AppendLine("        /// <summary>Finds a generated shader module by its logical name.</summary>");
            sb.AppendLine("        public static bool TryGetModule(string name, [global::System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out global::Aibou.Shaders.GeneratedShaderModule? module)");
            sb.AppendLine("        {");
            sb.AppendLine("            foreach (global::Aibou.Shaders.GeneratedShaderModule candidate in Modules)");
            sb.AppendLine("            {");
            sb.AppendLine("                if (string.Equals(candidate.Name, name, global::System.StringComparison.Ordinal))");
            sb.AppendLine("                {");
            sb.AppendLine("                    module = candidate;");
            sb.AppendLine("                    return true;");
            sb.AppendLine("                }");
            sb.AppendLine("            }");
            sb.AppendLine();
            sb.AppendLine("            module = null;");
            sb.AppendLine("            return false;");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        /// <summary>Reads generated shader source by its logical path, such as <c>Hlsl/Passes/UiOverlay.hlsl</c>.</summary>");
            sb.AppendLine("        public static bool TryGetSource(string logicalPath, out string source)");
            sb.AppendLine("        {");
            sb.AppendLine("            if (!string.IsNullOrWhiteSpace(logicalPath) && s_sources.TryGetValue(NormalizePath(logicalPath), out string? found))");
            sb.AppendLine("            {");
            sb.AppendLine("                source = found;");
            sb.AppendLine("                return true;");
            sb.AppendLine("            }");
            sb.AppendLine();
            sb.AppendLine("            source = string.Empty;");
            sb.AppendLine("            return false;");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        private static string NormalizePath(string logicalPath)");
            sb.AppendLine("        {");
            sb.AppendLine("            string path = logicalPath.Trim().Replace('\\\\', '/');");
            sb.AppendLine("            while (path.StartsWith(\"./\", global::System.StringComparison.Ordinal))");
            sb.AppendLine("            {");
            sb.AppendLine("                path = path.Substring(2);");
            sb.AppendLine("            }");
            sb.AppendLine();
            sb.AppendLine("            return path.TrimStart('/');");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine("        private static global::System.Collections.Generic.Dictionary<string, string> CreateSources()");
            sb.AppendLine("        {");
            sb.AppendLine("            var sources = new global::System.Collections.Generic.Dictionary<string, string>(global::System.StringComparer.OrdinalIgnoreCase);");
            foreach (ShaderResult shader in ordered)
            {
                sb.Append("            foreach (global::Aibou.Shaders.GeneratedShaderArtifact artifact in ")
                    .Append(QualifiedName(shader)).AppendLine(".Module.Artifacts)");
                sb.AppendLine("            {");
                sb.AppendLine("                sources[NormalizePath(artifact.LogicalPath)] = artifact.Source;");
                sb.AppendLine("            }");
            }

            sb.AppendLine("            return sources;");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            if (hasProvider)
            {
                sb.AppendLine();
                sb.AppendLine("    /// <summary>Provides the generated shader sources of this assembly under their logical paths.</summary>");
                sb.AppendLine("    internal sealed class GeneratedShaderSourceProvider : global::Aibou.Rendering.Shaders.IShaderSourceProvider");
                sb.AppendLine("    {");
                sb.AppendLine("        /// <inheritdoc />");
                sb.Append("        public bool TryReadSource(string logicalPath, out string source) => ")
                    .Append(registryName).AppendLine(".TryGetSource(logicalPath, out source);");
                sb.AppendLine("    }");
            }

            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string EntryField(EntryArtifactInfo artifact) =>
            "__AibouShaderEntry" + (ShaderLanguage)artifact.Language + "_" + artifact.EntryId.Replace("-", "");

        private static string RuntimeFingerprint(int language, string? profile, string source, IEnumerable<string> entryIds) =>
            "global::Aibou.Shaders.GeneratedShaderSourceCodec.ComputeFingerprint(" +
            language.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", " +
            Literal(profile) + ", " + source + ", new string[] { " +
            string.Join(", ", entryIds.Select(Literal)) + " })";

        private static string QualifiedName(ShaderResult shader) =>
            shader.Namespace.Length > 0 ? "global::" + shader.Namespace + "." + shader.ClassName : "global::" + shader.ClassName;

        private static string Verbatim(string text) => "@\"" + text.Replace("\"", "\"\"") + "\"";

        private static string Literal(string? text) =>
            text is null ? "null" : "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
