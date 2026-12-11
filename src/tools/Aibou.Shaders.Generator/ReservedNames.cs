using System;
using System.Collections.Generic;
using System.Text;

namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// Identifier rules for the generated shader languages.
    /// </summary>
    internal static class ReservedNames
    {
        private static readonly HashSet<string> s_hlsl = new(StringComparer.Ordinal)
        {
            "AppendStructuredBuffer", "asm", "asm_fragment", "BlendState", "bool", "break", "Buffer", "ByteAddressBuffer", "case", "cbuffer",
            "centroid", "class", "column_major", "compile", "compile_fragment", "CompileShader", "const", "continue", "ComputeShader",
            "ConsumeStructuredBuffer", "default", "DepthStencilState", "DepthStencilView", "discard", "do", "double", "DomainShader", "dword",
            "else", "export", "extern", "false", "float", "for", "fxgroup", "GeometryShader", "groupshared", "half", "Hullshader", "if", "in",
            "inline", "inout", "InputPatch", "int", "interface", "line", "lineadj", "linear", "LineStream", "matrix", "min16float",
            "min10float", "min16int", "min12int", "min16uint", "namespace", "nointerpolation", "noperspective", "NULL", "out", "OutputPatch",
            "packoffset", "pass", "pixelfragment", "PixelShader", "point", "PointStream", "precise", "RasterizerState", "RenderTargetView",
            "return", "register", "row_major", "RWBuffer", "RWByteAddressBuffer", "RWStructuredBuffer", "RWTexture1D", "RWTexture1DArray",
            "RWTexture2D", "RWTexture2DArray", "RWTexture3D", "sample", "sampler", "SamplerState", "SamplerComparisonState", "shared",
            "snorm", "stateblock", "stateblock_state", "static", "string", "struct", "switch", "StructuredBuffer", "tbuffer", "technique",
            "technique10", "technique11", "texture", "Texture1D", "Texture1DArray", "Texture2D", "Texture2DArray", "Texture2DMS",
            "Texture2DMSArray", "Texture3D", "TextureCube", "TextureCubeArray", "true", "typedef", "triangle", "triangleadj", "TriangleStream",
            "uint", "uniform", "unorm", "unsigned", "vector", "vertexfragment", "VertexShader", "void", "volatile", "while", "this", "template",
            "typename", "auto", "catch", "char", "const_cast", "delete", "dynamic_cast", "enum", "explicit", "friend", "goto", "long", "mutable",
            "new", "operator", "private", "protected", "public", "reinterpret_cast", "short", "signed", "sizeof", "static_cast", "throw",
            "try", "union", "using", "virtual", "abs", "acos", "all", "any", "asfloat", "asin", "asint", "asuint", "atan", "atan2", "ceil",
            "clamp", "clip", "cos", "cosh", "cross", "ddx", "ddy", "degrees", "determinant", "distance", "dot", "exp", "exp2", "floor", "fmod",
            "frac", "fwidth", "isinf", "isnan", "ldexp", "length", "lerp", "log", "log10", "log2", "mad", "max", "min", "modf", "mul",
            "normalize", "pow", "radians", "rcp", "reflect", "refract", "round", "rsqrt", "saturate", "sign", "sin", "sincos", "sinh",
            "smoothstep", "sqrt", "step", "tan", "tanh", "transpose", "trunc", "select", "and", "or", "uint64_t", "int64_t", "uint2", "uint3",
            "uint4", "int2", "int3", "int4", "float2", "float3", "float4", "float3x3", "float4x4", "SV_Position", "Texture2D",
        };

        private static readonly HashSet<string> s_wgsl = new(StringComparer.Ordinal)
        {
            "alias", "break", "case", "const", "const_assert", "continue", "continuing", "default", "diagnostic", "discard", "else", "enable",
            "false", "fn", "for", "if", "let", "loop", "override", "requires", "return", "struct", "switch", "true", "var", "while", "NULL",
            "Self", "abstract", "active", "alignas", "alignof", "as", "asm", "asm_fragment", "async", "attribute", "auto", "await", "become",
            "cast", "catch", "class", "co_await", "co_return", "co_yield", "coherent", "column_major", "common", "compile", "compile_fragment",
            "concept", "const_cast", "consteval", "constexpr", "constinit", "crate", "debugger", "decltype", "delete", "demote",
            "demote_to_helper", "do", "dynamic_cast", "enum", "explicit", "export", "extends", "extern", "external", "fallthrough", "filter",
            "final", "finally", "friend", "from", "fxgroup", "get", "goto", "groupshared", "highp", "impl", "implements", "import", "inline",
            "instanceof", "interface", "layout", "lowp", "macro", "macro_rules", "match", "mediump", "meta", "mod", "module", "move", "mut",
            "mutable", "namespace", "new", "nil", "noexcept", "noinline", "nointerpolation", "non_coherent", "noncoherent", "noperspective",
            "null", "nullptr", "of", "operator", "package", "packoffset", "partition", "pass", "patch", "pixelfragment", "precise",
            "precision", "premerge", "priv", "protected", "pub", "public", "readonly", "ref", "regardless", "register", "reinterpret_cast",
            "require", "resource", "restrict", "self", "set", "shared", "sizeof", "smooth", "snorm", "static", "static_assert", "static_cast",
            "std", "subroutine", "super", "target", "template", "this", "thread_local", "throw", "trait", "try", "type", "typedef", "typeid",
            "typename", "typeof", "union", "unless", "unorm", "unsafe", "unsized", "use", "using", "varying", "virtual", "volatile", "wgsl",
            "where", "with", "writeonly", "yield", "bool", "f16", "f32", "i32", "u32", "vec2", "vec3", "vec4", "mat2x2", "mat3x3", "mat4x4",
            "array", "atomic", "ptr", "sampler", "sampler_comparison", "texture_2d", "texture_depth_2d", "function", "private", "workgroup",
            "uniform", "storage", "read", "write", "read_write", "abs", "acos", "all", "any", "asin", "atan", "atan2", "bitcast", "ceil",
            "clamp", "cos", "cosh", "cross", "degrees", "determinant", "distance", "dot", "dpdx", "dpdy", "exp", "exp2", "floor", "fma",
            "fract", "fwidth", "inverseSqrt", "length", "log", "log2", "max", "min", "mix", "normalize", "pow", "radians", "reflect", "round",
            "saturate", "select", "sign", "sin", "sinh", "smoothstep", "sqrt", "step", "tan", "tanh", "transpose", "trunc", "textureSample",
            "textureSampleLevel", "textureLoad", "textureDimensions", "textureSampleCompare", "textureSampleCompareLevel", "atomicAdd",
            "atomicMin", "atomicMax", "atomicAnd", "atomicOr", "atomicXor", "atomicLoad", "atomicStore", "atomicExchange",
            "atomicCompareExchangeWeak", "arrayLength", "workgroupBarrier", "storageBarrier", "position", "location", "builtin", "group",
            "binding", "vertex", "fragment", "compute", "workgroup_size", "interpolate", "flat", "sample", "texture", "in", "out",
        };

        /// <summary>
        /// Converts a C# identifier into a safe identifier for the target language.
        /// </summary>
        public static string Mangle(string name, ShaderLanguage language)
        {
            string result = name;
            if (result.StartsWith("@", StringComparison.Ordinal))
            {
                result = result.Substring(1);
            }

            var sb = new StringBuilder(result.Length);
            foreach (char c in result)
            {
                sb.Append(c < 128 && (char.IsLetterOrDigit(c) || c == '_') ? c : '_');
            }

            result = sb.ToString();
            if (result.Length == 0 || result == "_")
            {
                result = "_v";
            }

            if (result.StartsWith("__", StringComparison.Ordinal))
            {
                result = "v" + result;
            }

            HashSet<string> reserved = language == ShaderLanguage.Hlsl ? s_hlsl : s_wgsl;
            if (reserved.Contains(result) || (language == ShaderLanguage.Hlsl ? s_wgsl : s_hlsl).Contains(result))
            {
                result += "_";
            }

            return result;
        }
    }

    /// <summary>
    /// Accumulates indented lines of generated shader source.
    /// </summary>
    internal sealed class SourceWriter
    {
        private readonly StringBuilder _sb = new();

        public int Indent { get; set; }

        public void Line(string text)
        {
            if (text.Length == 0)
            {
                _sb.Append('\n');
                return;
            }

            _sb.Append(' ', Indent * 4).Append(text).Append('\n');
        }

        public void Raw(string text) => _sb.Append(text).Append('\n');

        public void Append(SourceWriter other) => _sb.Append(other._sb);

        public bool IsEmpty => _sb.Length == 0;

        public override string ToString() => _sb.ToString();
    }
}
