using System.Globalization;
using System.Numerics;
using System.Text;
using Aibou.RHI;
using Aibou.RHI.Materials;

namespace Aibou.RHI.Shaders.Graph;

/// <summary>
/// Shared graph traversal expressions for backend shader emitters.
/// </summary>
public abstract class GraphEmitterBase : IShaderGraphEmitter
{
    /// <summary>Gets the target shading language.</summary>
    public abstract ShaderTargetLanguage Language { get; }
    private ShaderTargetLanguage Lang => Language;
    private bool Hlsl => Language == ShaderTargetLanguage.Hlsl;

    /// <summary>Formats a constant literal in the target language.</summary>
    public string Literal(ShaderValueType type, Vector4 value) => Literal(type, value, Lang);
    /// <summary>Emits an expression node.</summary>
    public void Value(StringBuilder sb, ShaderGraph graph, in ShaderNode node, string name, string?[] names, bool lighting) => EmitValue(sb, graph, node, name, names, Lang, lighting);
    /// <summary>Emits a texture sampling node.</summary>
    public void Texture(StringBuilder sb, in ShaderNode node, MaterialTextureSlot slot, string name, string?[] names) => EmitTextureNode(sb, node, slot, name, names);
    /// <summary>Emits a shader expression that samples a texture at the supplied coordinates.</summary>
    protected abstract string SampleTexture(MaterialTextureSlotInfo metadata, string uv);
    /// <summary>Emits the three-point filtered texture sampling expression.</summary>
    protected abstract string SampleThreePointTexture(MaterialTextureSlotInfo metadata, string sampler, string uv);
    /// <summary>Returns the bindless descriptor index for the texture.</summary>
    protected abstract string TextureIndex(MaterialTextureSlotInfo metadata);
    /// <summary>Gets the white sample.</summary>
    protected abstract string WhiteSample { get; }
    /// <summary>Emits a fallback sample expression when a three-point texture sample is unavailable.</summary>
    protected abstract void EmitMissingThreePoint(StringBuilder sb, in ShaderNode node, string name, string index, string fallback, string value);
    /// <summary>Emits the surface output node.</summary>
    public void Surface(StringBuilder sb, ShaderGraph graph, in ShaderNode node, string?[] names) => EmitOutput(sb, graph, node, names, Lang);
    /// <summary>Emits the custom lighting output node.</summary>
    public abstract void Lighting(StringBuilder sb, in ShaderNode node, string?[] names);
    /// <summary>Emits the post-process color output node.</summary>
    public void OutputColor(StringBuilder sb, in ShaderNode node, string?[] names) =>
        sb.Append("    return ").Append(names[node.Inputs[0].Node.Value]).Append(";\n");
    /// <summary>Begins a surface function for the graph.</summary>
    public abstract void Begin(StringBuilder sb, ShaderGraph graph, bool retro);
    /// <summary>Ends the surface function.</summary>
    public void EndSurface(StringBuilder sb) => sb.Append("    return s;\n}\n");

    internal static void ApplySurfaceEvaluator(StringBuilder sb, ShaderTargetLanguage language)
    {
        LoadSurfaceValues(sb, language);
        sb.Append("    authored = Evaluate(authored);\n")
          .Append("    s.BaseColor = authored.BaseColor;\n")
          .Append("    s.Normal = normalize(authored.Normal);\n")
          .Append("    s.Roughness = clamp(authored.Roughness, 0.04, 1.0);\n");
    }

    internal static void EmitSurfaceLighting(StringBuilder sb, ShaderTargetLanguage language)
    {
        bool hlsl = language == ShaderTargetLanguage.Hlsl;
        sb.Append(hlsl
            ? "float3 EvaluateSurfaceLighting(SurfaceOutput s, SurfaceInput i, float3 v, float3 l, float3 color, float shadow, float3 ambient, float3 localLights)\n{\n"
            : "fn EvaluateSurfaceLighting(s: SurfaceOutput, i: SurfaceInput, v: vec3<f32>, l: vec3<f32>, color: vec3<f32>, shadow: f32, ambient: vec3<f32>, localLights: vec3<f32>) -> vec3<f32>\n{\n");
        LoadSurfaceValues(sb, language);
        sb.Append(hlsl ? "    LightValues lights;\n" : "    var lights : LightValues;\n")
          .Append("    lights.ViewDirection = v;\n")
          .Append("    lights.LightDirection = l;\n")
          .Append("    lights.LightColor = color;\n")
          .Append("    lights.Shadow = shadow;\n")
          .Append("    lights.AmbientIrradiance = ambient;\n")
          .Append("    lights.LocalLights = localLights;\n")
          .Append("    return Light(authored, lights);\n}\n");
    }

    private static void LoadSurfaceValues(StringBuilder sb, ShaderTargetLanguage language)
    {
        sb.Append(language == ShaderTargetLanguage.Hlsl
            ? "    SurfaceValues authored;\n"
            : "    var authored : SurfaceValues;\n");
        sb.Append("    authored.TexCoord = i.TexCoord;\n")
          .Append("    authored.TexCoord1 = i.TexCoord1;\n")
          .Append("    authored.VertexColor = i.VertexColor;\n")
          .Append("    authored.WorldPosition = i.WorldPos;\n")
          .Append("    authored.RestPosition = i.RestPosition;\n")
          .Append("    authored.ObjectPosition = i.ObjectPosition;\n")
          .Append("    authored.RestNormal = i.RestNormal;\n")
          .Append("    authored.Custom0 = objectData[i.ObjectIndex].MaterialCustom[0];\n")
          .Append("    authored.Custom1 = objectData[i.ObjectIndex].MaterialCustom[1];\n")
          .Append("    authored.Custom2 = objectData[i.ObjectIndex].MaterialCustom[2];\n")
          .Append("    authored.Custom3 = objectData[i.ObjectIndex].MaterialCustom[3];\n")
          .Append("    authored.BaseColor = s.BaseColor;\n")
          .Append("    authored.Normal = s.Normal;\n")
          .Append("    authored.Roughness = s.Roughness;\n");
    }
    /// <summary>Ends a PostProcess function.</summary>
    public void EndPostProcess(StringBuilder sb) => sb.Append("}\n");
    /// <summary>Begins the optional custom lighting function.</summary>
    public abstract void BeginLighting(StringBuilder sb);
    /// <summary>Ends the custom lighting function.</summary>
    public abstract void EndLighting(StringBuilder sb);
    private static void EmitValue(StringBuilder sb, ShaderGraph graph, in ShaderNode node, string name, string?[] names, ShaderTargetLanguage lang, bool lighting = false)
    {
        bool hlsl = lang == ShaderTargetLanguage.Hlsl;
        ShaderValueType t = node.ValueType;

        string expr = node.Kind switch
        {
            ShaderNodeKind.Parameter => ParameterExpression(graph, node, lang),
            ShaderNodeKind.MaterialInput => lighting
                ? LightingMaterialExpression((ShaderMaterialInput)node.Payload, lang)
                : MaterialInputExpression((ShaderMaterialInput)node.Payload, lang),
            ShaderNodeKind.LightingInput when lighting => LightingInputExpression((ShaderLightingInput)node.Payload, lang),
            ShaderNodeKind.Time => hlsl ? "LocalLightCounts.z" : "frameConst.LocalLightCounts.z",
            ShaderNodeKind.WorldPos => "i.WorldPos",
            ShaderNodeKind.WorldNormal => lighting ? "normalize(s.Normal)" : "normalize(i.WorldNormal)",
            ShaderNodeKind.ViewDir => lighting ? "v" : "normalize(i.ViewDir)",
            ShaderNodeKind.Uv0 => "i.TexCoord",
            ShaderNodeKind.AffineUv0 => "i.AffineTexCoord",
            ShaderNodeKind.Uv1 => "i.TexCoord1",
            ShaderNodeKind.ScreenUv when graph.Domain == MaterialDomain.PostProcess => "ScreenUv",
            ShaderNodeKind.ScreenUv => hlsl
                ? "(i.ScreenPos.xy - ViewportRect.xy) / max(ViewportRect.zw, float2(1.0, 1.0))"
                : "(i.ScreenPos.xy - frameConst.ViewportRect.xy) / max(frameConst.ViewportRect.zw, vec2<f32>(1.0, 1.0))",
            ShaderNodeKind.SceneColor => "SceneColor",
            ShaderNodeKind.SceneDepth => "SceneDepth",
            ShaderNodeKind.ScreenResolution => "ScreenResolution",
            ShaderNodeKind.FragmentDepth => "i.ScreenPos.z",
            ShaderNodeKind.SampleSceneDepth => $"SampleSceneDepth({Arg(graph, node, names, 0)})",
            ShaderNodeKind.VertexColor => "i.VertexColor",
            ShaderNodeKind.LocalLightsPbr when lighting => "EvaluateLocalLights(i.WorldPos, normalize(s.Normal), v, s.BaseColor, s.Metallic, s.Roughness, i.ObjectIndex)",
            ShaderNodeKind.LocalLightsToon when lighting => hlsl
                ? "EvaluateLocalLightsToon(i.WorldPos, normalize(s.Normal), s.BaseColor, Npr.x, Npr.y, i.ObjectIndex)"
                : "EvaluateLocalLightsToon(i.WorldPos, normalize(s.Normal), s.BaseColor, drawConst.Npr.x, drawConst.Npr.y, i.ObjectIndex)",

            ShaderNodeKind.Add => Infix(graph, node, names, "+", lang),
            ShaderNodeKind.Sub => Infix(graph, node, names, "-", lang),
            ShaderNodeKind.Mul => Infix(graph, node, names, "*", lang),
            ShaderNodeKind.Div => Infix(graph, node, names, "/", lang),
            ShaderNodeKind.Min => Call("min", graph, node, names, lang, t),
            ShaderNodeKind.Max => Call("max", graph, node, names, lang, t),
            ShaderNodeKind.Lerp => Call(hlsl ? "lerp" : "mix", graph, node, names, lang, t),
            ShaderNodeKind.Clamp => Call("clamp", graph, node, names, lang, t),
            ShaderNodeKind.Step => Call("step", graph, node, names, lang, t),
            ShaderNodeKind.Smoothstep => Call("smoothstep", graph, node, names, lang, t),
            ShaderNodeKind.Pow => Call("pow", graph, node, names, lang, t),
            ShaderNodeKind.Saturate => hlsl
                ? $"saturate({Arg(graph, node, names, 0)})"
                : $"clamp({Arg(graph, node, names, 0)}, {Splat("0.0", ShaderValueType.Float, t, lang)}, {Splat("1.0", ShaderValueType.Float, t, lang)})",
            ShaderNodeKind.Saturation => SaturationExpression(graph, node, names, lang),
            ShaderNodeKind.Contrast => $"(({Arg(graph, node, names, 0)} - {Splat("0.5", ShaderValueType.Float, ShaderValueType.Float3, lang)}) * {Arg(graph, node, names, 1)} + {Splat("0.5", ShaderValueType.Float, ShaderValueType.Float3, lang)})",
            ShaderNodeKind.Sin => Call("sin", graph, node, names, lang, t),
            ShaderNodeKind.Cos => Call("cos", graph, node, names, lang, t),
            ShaderNodeKind.Abs => Call("abs", graph, node, names, lang, t),
            ShaderNodeKind.Floor => Call("floor", graph, node, names, lang, t),
            ShaderNodeKind.Frac => Call(hlsl ? "frac" : "fract", graph, node, names, lang, t),
            ShaderNodeKind.Sqrt => Call("sqrt", graph, node, names, lang, t),
            ShaderNodeKind.Negate => $"(-{Arg(graph, node, names, 0)})",
            ShaderNodeKind.OneMinus => $"({Splat("1.0", ShaderValueType.Float, t, lang)} - {Arg(graph, node, names, 0)})",
            ShaderNodeKind.Normalize => Call("normalize", graph, node, names, lang, t),
            ShaderNodeKind.Length => Call("length", graph, node, names, lang, ShaderValueType.Void),
            ShaderNodeKind.Dot => Call("dot", graph, node, names, lang, ShaderValueType.Void),
            ShaderNodeKind.Cross => Call("cross", graph, node, names, lang, ShaderValueType.Void),
            ShaderNodeKind.Reflect => Call("reflect", graph, node, names, lang, ShaderValueType.Void),
            ShaderNodeKind.Refract => Call("refract", graph, node, names, lang, ShaderValueType.Void),
            ShaderNodeKind.Fresnel => Call("AibouFresnel", graph, node, names, lang, ShaderValueType.Void),
            ShaderNodeKind.ThinFilm => Call("AibouThinFilm", graph, node, names, lang, ShaderValueType.Void),
            ShaderNodeKind.Noise3D => Call("AibouNoise3D", graph, node, names, lang, ShaderValueType.Void),
            ShaderNodeKind.Fbm3D => $"AibouFbm3D({Arg(graph, node, names, 0)}, {node.Payload.ToString(CultureInfo.InvariantCulture)})",
            ShaderNodeKind.Swizzle => SwizzleExpression(graph, node, names, lang),
            ShaderNodeKind.Construct => ConstructExpression(graph, node, names, lang),
            _ => throw new ShaderGraphException(node.Id, $"{node.Kind} cannot be emitted.")
        };

        AppendDeclaration(sb, name, t, lang, isMutable: false).Append(expr).Append(";\n");
    }

    private static string SaturationExpression(ShaderGraph graph, in ShaderNode node, string?[] names, ShaderTargetLanguage lang)
    {
        string color = Arg(graph, node, names, 0);
        string amount = Arg(graph, node, names, 1);
        string weights = lang == ShaderTargetLanguage.Hlsl
            ? "float3(0.2126, 0.7152, 0.0722)"
            : "vec3<f32>(0.2126, 0.7152, 0.0722)";
        string luminance = Splat($"dot({color}, {weights})", ShaderValueType.Float,
            ShaderValueType.Float3, lang);
        return $"{(lang == ShaderTargetLanguage.Hlsl ? "lerp" : "mix")}({luminance}, {color}, {amount})";
    }

    private void EmitTextureNode(StringBuilder sb, in ShaderNode node, MaterialTextureSlot slot, string name, string?[] names)
    {
        string uv = GetName(names, node.Inputs[1].Node.Value);
        MaterialTextureSlotInfo metadata = MaterialTextureSlotMetadata.Get(slot);
        string? gate = metadata.FeatureGateDefine;
        string sample = SampleTexture(metadata, uv);
        if (node.Kind == ShaderNodeKind.SampleThreePoint)
        {
            string pointSampler = (RHIAddressMode)node.Payload switch
            {
                RHIAddressMode.Wrap => "pointWrap",
                RHIAddressMode.Clamp => "pointClamp",
                RHIAddressMode.Mirror => "pointMirror",
                _ => throw new ShaderGraphException(node.Id, "Invalid three-point texture address mode.")
            };
            sample = SampleThreePointTexture(metadata, pointSampler, uv);
        }

        string value;
        string fallback;
        if (node.Kind is ShaderNodeKind.SampleTexture or ShaderNodeKind.SampleThreePoint)
        {
            value = sample;
            fallback = WhiteSample;
        }
        else
        {
            string strength = GetName(names, node.Inputs[2].Node.Value);
            string texIdx = TextureIndex(metadata);
            value = $"AibouPerturbNormal(i, {texIdx}, {sample}, {strength})";
            fallback = "normalize(i.WorldNormal)";
        }

        if (gate is null)
        {
            if (node.Kind == ShaderNodeKind.SampleThreePoint)
            {
                EmitMissingThreePoint(sb, node, name, TextureIndex(metadata), fallback, value);
                return;
            }
            AppendDeclaration(sb, name, node.ValueType, Lang, isMutable: false).Append(value).Append(";\n");
            return;
        }

        AppendDeclaration(sb, name, node.ValueType, Lang, isMutable: true).Append(fallback).Append(";\n");
        sb.Append("#ifdef ").Append(gate).Append('\n');
        sb.Append("    ").Append(name).Append(" = ").Append(value).Append(";\n");
        sb.Append("#endif\n");
    }

    private static void EmitOutput(StringBuilder sb, ShaderGraph graph, in ShaderNode node, string?[] names, ShaderTargetLanguage lang)
    {
        bool hlsl = lang == ShaderTargetLanguage.Hlsl;
        sb.Append(hlsl ? "    SurfaceOutput s = DefaultSurfaceOutput(i);\n" : "    var s = DefaultSurfaceOutput(i);\n");
        for (int f = 0; f < node.Inputs.Length; f++)
        {
            ShaderPort port = node.Inputs[f];
            if (!port.IsConnected)
            {
                continue;
            }
            var field = (ShaderSurfaceField)f;
            ShaderValueType target = ShaderNodeTypeRules.SurfaceFieldType(field);
            string value = Splat(GetName(names, port.Node.Value), graph[port.Node].ValueType, target, lang);
            if (field == ShaderSurfaceField.Normal)
            {
                value = $"normalize({value})";
            }
            sb.Append("    s.").Append(field).Append(" = ").Append(value).Append(";\n");
        }
    }

    /// <summary>Appends a declaration to the generated shader source.</summary>
    protected static StringBuilder AppendDeclaration(StringBuilder sb, string name, ShaderValueType type, ShaderTargetLanguage lang, bool isMutable)
    {
        sb.Append("    ");
        if (lang == ShaderTargetLanguage.Hlsl)
        {
            return sb.Append(TypeName(type, lang)).Append(' ').Append(name).Append(" = ");
        }
        return sb.Append(isMutable ? "var " : "let ").Append(name).Append(" : ").Append(TypeName(type, lang)).Append(" = ");
    }

    private static string ParameterExpression(ShaderGraph graph, in ShaderNode node, ShaderTargetLanguage lang)
    {
        graph.TryGetParameter(node.ParameterName!, out ShaderGraphParameter? parameter);
        int offset = parameter!.CustomOffset;
        int row = offset / 4;
        int component = offset % 4;
        if (graph.Domain == MaterialDomain.PostProcess)
        {
            string componentName = "xyzw"[component].ToString();
            return node.ValueType == ShaderValueType.Float
                ? $"MaterialCustom{row}.{componentName}"
                : $"MaterialCustom{row}.{(node.ValueType == ShaderValueType.Float2 ? "xy" : node.ValueType == ShaderValueType.Float3 ? "xyz" : "xyzw")}";
        }
        string baseExpr = "objectData[i.ObjectIndex].MaterialCustom["
            + row.ToString(CultureInfo.InvariantCulture) + "]";
        return node.ValueType switch
        {
            ShaderValueType.Float => baseExpr + "." + "xyzw"[component],
            ShaderValueType.Float2 => baseExpr + ".xy",
            ShaderValueType.Float3 => baseExpr + ".xyz",
            _ => baseExpr
        };
    }

    private static string MaterialInputExpression(ShaderMaterialInput input, ShaderTargetLanguage lang)
    {
        bool hlsl = lang == ShaderTargetLanguage.Hlsl;
        return input switch
        {
            ShaderMaterialInput.BaseColor => "i.Material.BaseColor",
            ShaderMaterialInput.Emissive => "i.Material.EmissiveCutoff.xyz",
            ShaderMaterialInput.AlphaCutoff => "i.Material.EmissiveCutoff.w",
            ShaderMaterialInput.Metallic => "i.Material.Surface.x",
            ShaderMaterialInput.Roughness => "i.Material.Surface.y",
            ShaderMaterialInput.NormalScale => hlsl
                ? "(i.Material.Surface.z > 0.0 ? i.Material.Surface.z : 1.0)"
                : "select(1.0, i.Material.Surface.z, i.Material.Surface.z > 0.0)",
            ShaderMaterialInput.Occlusion => hlsl
                ? "(i.Material.Surface.w > 0.0 ? i.Material.Surface.w : 1.0)"
                : "select(1.0, i.Material.Surface.w, i.Material.Surface.w > 0.0)",
            ShaderMaterialInput.ShadeColor => "i.Material.ShadeColor.xyz",
            ShaderMaterialInput.RimColor => "i.Material.RimColor.xyz",
            ShaderMaterialInput.ShadeShift => "i.Material.Npr.x",
            ShaderMaterialInput.Toony => "i.Material.Npr.y",
            ShaderMaterialInput.RimPower => "i.Material.Npr.z",
            _ => "i.Material.Npr.w"
        };
    }

    private static string LightingMaterialExpression(ShaderMaterialInput input, ShaderTargetLanguage lang) => input switch
    {
        ShaderMaterialInput.BaseColor => lang == ShaderTargetLanguage.Hlsl
            ? "float4(s.BaseColor, s.Alpha)" : "vec4<f32>(s.BaseColor, s.Alpha)",
        ShaderMaterialInput.Emissive => "s.Emissive",
        ShaderMaterialInput.Metallic => "s.Metallic",
        ShaderMaterialInput.Roughness => "s.Roughness",
        ShaderMaterialInput.Occlusion => "s.Occlusion",
        ShaderMaterialInput.ShadeColor => "s.ShadeColor",
        ShaderMaterialInput.RimColor => "s.RimColor",
        _ => throw new ShaderGraphException($"Material input {input} is not available in the lighting stage.")
    };

    private static string LightingInputExpression(ShaderLightingInput input, ShaderTargetLanguage lang) => input switch
    {
        ShaderLightingInput.LightDir => "l",
        ShaderLightingInput.LightColor => lang == ShaderTargetLanguage.Hlsl
            ? "(LightColor.xyz * LightColor.w)" : "(frameConst.LightColor.xyz * frameConst.LightColor.w)",
        ShaderLightingInput.ShadowFactor => "shadowFactor",
        ShaderLightingInput.AmbientIrradiance => "EvaluateDiffuseIrradiance(i.WorldPos, normalize(s.Normal))",
        ShaderLightingInput.SurfaceBaseColor => "s.BaseColor",
        ShaderLightingInput.SurfaceShadeColor => "s.ShadeColor",
        ShaderLightingInput.SurfaceNormal => "s.Normal",
        ShaderLightingInput.SurfaceRoughness => "s.Roughness",
        ShaderLightingInput.SurfaceMetallic => "s.Metallic",
        ShaderLightingInput.SurfaceOcclusion => "s.Occlusion",
        ShaderLightingInput.SurfaceRimColor => "s.RimColor",
        ShaderLightingInput.SurfaceEmissive => "s.Emissive",
        _ => throw new ShaderGraphException($"Unknown lighting input {input}.")
    };

    private static string Arg(ShaderGraph graph, in ShaderNode node, string?[] names, int index)
        => GetName(names, node.Inputs[index].Node.Value);

    private static string GetName(string?[] names, int nodeIndex)
        => names[nodeIndex] ?? throw new InvalidOperationException("Shader node name was not emitted before its dependent node.");

    private static string Infix(ShaderGraph graph, in ShaderNode node, string?[] names, string op, ShaderTargetLanguage lang)
    {
        string a = Splat(Arg(graph, node, names, 0), graph[node.Inputs[0].Node].ValueType, node.ValueType, lang);
        string b = Splat(Arg(graph, node, names, 1), graph[node.Inputs[1].Node].ValueType, node.ValueType, lang);
        return $"({a} {op} {b})";
    }

    private static string Call(string function, ShaderGraph graph, in ShaderNode node, string?[] names, ShaderTargetLanguage lang, ShaderValueType splatTo)
    {
        var sb = new StringBuilder(function.Length + 32);
        sb.Append(function).Append('(');
        for (int i = 0; i < node.Inputs.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }
            string arg = Arg(graph, node, names, i);
            sb.Append(splatTo == ShaderValueType.Void ? arg : Splat(arg, graph[node.Inputs[i].Node].ValueType, splatTo, lang));
        }
        return sb.Append(')').ToString();
    }

    private static string SwizzleExpression(ShaderGraph graph, in ShaderNode node, string?[] names, ShaderTargetLanguage lang)
    {
        string source = Arg(graph, node, names, 0);
        ShaderValueType sourceType = graph[node.Inputs[0].Node].ValueType;
        if (sourceType == ShaderValueType.Float)
        {
            return Splat(source, ShaderValueType.Float, node.ValueType, lang);
        }
        int count = ShaderNode.GetSwizzleLength(node.Payload);
        Span<char> mask = stackalloc char[count];
        for (int i = 0; i < count; i++)
        {
            mask[i] = "xyzw"[ShaderNode.GetSwizzleComponent(node.Payload, i)];
        }
        return $"{source}.{mask}";
    }

    private static string ConstructExpression(ShaderGraph graph, in ShaderNode node, string?[] names, ShaderTargetLanguage lang)
    {
        if (node.Inputs.Length == 1 && graph[node.Inputs[0].Node].ValueType == node.ValueType)
        {
            return Arg(graph, node, names, 0);
        }
        var sb = new StringBuilder();
        sb.Append(TypeName(node.ValueType, lang)).Append('(');
        for (int i = 0; i < node.Inputs.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }
            sb.Append(Arg(graph, node, names, i));
        }
        return sb.Append(')').ToString();
    }

    private static string Splat(string expr, ShaderValueType from, ShaderValueType to, ShaderTargetLanguage lang)
    {
        if (from == to || from != ShaderValueType.Float || ShaderNodeTypeRules.Width(to) < 2)
        {
            return expr;
        }
        return lang == ShaderTargetLanguage.Hlsl
            ? $"(({TypeName(to, lang)})({expr}))"
            : $"{TypeName(to, lang)}({expr})";
    }

    private static string TypeName(ShaderValueType type, ShaderTargetLanguage lang) => (lang, type) switch
    {
        (ShaderTargetLanguage.Hlsl, ShaderValueType.Float) => "float",
        (ShaderTargetLanguage.Hlsl, ShaderValueType.Float2) => "float2",
        (ShaderTargetLanguage.Hlsl, ShaderValueType.Float3) => "float3",
        (ShaderTargetLanguage.Hlsl, ShaderValueType.Float4) => "float4",
        (ShaderTargetLanguage.Wgsl, ShaderValueType.Float) => "f32",
        (ShaderTargetLanguage.Wgsl, ShaderValueType.Float2) => "vec2<f32>",
        (ShaderTargetLanguage.Wgsl, ShaderValueType.Float3) => "vec3<f32>",
        (ShaderTargetLanguage.Wgsl, ShaderValueType.Float4) => "vec4<f32>",
        _ => throw new ShaderGraphException($"Type {type} has no {lang} value representation.")
    };

    private static string Literal(ShaderValueType type, Vector4 value, ShaderTargetLanguage lang)
    {
        int width = ShaderNodeTypeRules.Width(type);
        if (width == 1)
        {
            return Scalar(value.X);
        }
        var sb = new StringBuilder();
        sb.Append(TypeName(type, lang)).Append('(');
        for (int i = 0; i < width; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }
            sb.Append(Scalar(value[i]));
        }
        return sb.Append(')').ToString();
    }

    private static string Scalar(float value)
    {
        if (!float.IsFinite(value))
        {
            throw new ShaderGraphException($"Shader graph constants must be finite; found {value}.");
        }
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        if (!text.Contains('.', StringComparison.Ordinal) && !text.Contains('E', StringComparison.Ordinal))
        {
            text += ".0";
        }
        text = text.Replace("E", "e", StringComparison.Ordinal);
        return value < 0f || (value == 0f && float.IsNegative(value)) ? "(" + text + ")" : text;
    }

    /// <summary>Escapes comment delimiters so text is safe to emit in generated shader source.</summary>
    protected static string SanitizeComment(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            sb.Append(char.IsControl(c) ? ' ' : c);
        }
        return sb.ToString();
    }
}
