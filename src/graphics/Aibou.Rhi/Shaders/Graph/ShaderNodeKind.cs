namespace Aibou.Rhi.Shaders.Graph;

/// <summary>
/// Specifies the operation performed by a <see cref="ShaderNode"/>.
/// </summary>
public enum ShaderNodeKind : byte
{
    /// <summary>
    /// An inline literal stored in <see cref="ShaderNode.InlineConstant"/>. No inputs.
    /// </summary>
    Constant = 0,

    /// <summary>
    /// A named material parameter. Numeric parameters read the material custom constants and use <see cref="ShaderNode.InlineConstant"/> as the default value; <see cref="ShaderValueType.Texture2D"/> parameters bind a material texture slot. No inputs.
    /// </summary>
    Parameter = 1,

    /// <summary>
    /// A built-in material parameter selected by <see cref="ShaderNode.Payload"/> (a <see cref="ShaderMaterialInput"/> value). No inputs.
    /// </summary>
    MaterialInput = 2,

    /// <summary>
    /// Samples a texture. Inputs: texture (<see cref="ShaderValueType.Texture2D"/>), texture coordinate (<see cref="ShaderValueType.Float2"/>). Produces <see cref="ShaderValueType.Float4"/>.
    /// </summary>
    SampleTexture = 3,

    /// <summary>
    /// Component-wise addition. Inputs: a, b. A scalar operand is broadcast.
    /// </summary>
    Add = 4,

    /// <summary>
    /// Component-wise subtraction. Inputs: a, b. A scalar operand is broadcast.
    /// </summary>
    Sub = 5,

    /// <summary>
    /// Component-wise multiplication. Inputs: a, b. A scalar operand is broadcast.
    /// </summary>
    Mul = 6,

    /// <summary>
    /// Component-wise division. Inputs: a, b. A scalar operand is broadcast.
    /// </summary>
    Div = 7,

    /// <summary>
    /// Component-wise minimum. Inputs: a, b. A scalar operand is broadcast.
    /// </summary>
    Min = 8,

    /// <summary>
    /// Component-wise maximum. Inputs: a, b. A scalar operand is broadcast.
    /// </summary>
    Max = 9,

    /// <summary>
    /// Linear interpolation. Inputs: a, b, t. A scalar t is broadcast.
    /// </summary>
    Lerp = 10,

    /// <summary>
    /// Clamps a value. Inputs: x, minimum, maximum. Scalar bounds are broadcast.
    /// </summary>
    Clamp = 11,

    /// <summary>
    /// Clamps a value to the [0, 1] range. Input: x.
    /// </summary>
    Saturate = 12,

    /// <summary>
    /// Returns 1 where x is greater than or equal to edge; otherwise 0. Inputs: edge, x.
    /// </summary>
    Step = 13,

    /// <summary>
    /// Hermite interpolation between two edges. Inputs: edge0, edge1, x.
    /// </summary>
    Smoothstep = 14,

    /// <summary>
    /// Raises x to a power. Inputs: x, exponent.
    /// </summary>
    Pow = 15,

    /// <summary>
    /// Sine in radians. Input: x.
    /// </summary>
    Sin = 16,

    /// <summary>
    /// Cosine in radians. Input: x.
    /// </summary>
    Cos = 17,

    /// <summary>
    /// Absolute value. Input: x.
    /// </summary>
    Abs = 18,

    /// <summary>
    /// Largest integer not greater than x. Input: x.
    /// </summary>
    Floor = 19,

    /// <summary>
    /// Fractional part of x. Input: x.
    /// </summary>
    Frac = 20,

    /// <summary>
    /// Negation. Input: x.
    /// </summary>
    Negate = 21,

    /// <summary>
    /// Computes 1 - x. Input: x.
    /// </summary>
    OneMinus = 22,

    /// <summary>
    /// Square root. Input: x.
    /// </summary>
    Sqrt = 23,

    /// <summary>
    /// Dot product. Inputs: a, b of the same vector type. Produces <see cref="ShaderValueType.Float"/>.
    /// </summary>
    Dot = 24,

    /// <summary>
    /// Cross product. Inputs: two <see cref="ShaderValueType.Float3"/> values.
    /// </summary>
    Cross = 25,

    /// <summary>
    /// Normalizes a vector. Input: x.
    /// </summary>
    Normalize = 26,

    /// <summary>
    /// Reflects an incident vector about a normal. Inputs: incident, normal (<see cref="ShaderValueType.Float3"/>).
    /// </summary>
    Reflect = 27,

    /// <summary>
    /// Refracts an incident vector. Inputs: incident, normal (<see cref="ShaderValueType.Float3"/>), ratio of indices of refraction (<see cref="ShaderValueType.Float"/>).
    /// </summary>
    Refract = 28,

    /// <summary>
    /// Vector length. Input: x. Produces <see cref="ShaderValueType.Float"/>.
    /// </summary>
    Length = 29,

    /// <summary>
    /// Schlick-style facing ratio pow(1 - saturate(dot(n, v)), power). Inputs: normal, view direction (<see cref="ShaderValueType.Float3"/>), power (<see cref="ShaderValueType.Float"/>). Produces <see cref="ShaderValueType.Float"/>.
    /// </summary>
    Fresnel = 30,

    /// <summary>
    /// Thin-film interference tint. Inputs: normalized film thickness, cosine of the view angle (<see cref="ShaderValueType.Float"/>). Produces <see cref="ShaderValueType.Float3"/>.
    /// </summary>
    ThinFilm = 31,

    /// <summary>
    /// Smooth value noise in the [0, 1] range. Input: position (<see cref="ShaderValueType.Float3"/>). Produces <see cref="ShaderValueType.Float"/>.
    /// </summary>
    Noise3D = 32,

    /// <summary>
    /// Fractal Brownian motion of <see cref="Noise3D"/>; <see cref="ShaderNode.Payload"/> holds the octave count (1 to 8). Input: position (<see cref="ShaderValueType.Float3"/>). Produces <see cref="ShaderValueType.Float"/>.
    /// </summary>
    Fbm3D = 33,

    /// <summary>
    /// Perturbs the interpolated world normal with a tangent-space normal texture. Inputs: texture (<see cref="ShaderValueType.Texture2D"/>), texture coordinate (<see cref="ShaderValueType.Float2"/>), strength (<see cref="ShaderValueType.Float"/>). Produces <see cref="ShaderValueType.Float3"/>.
    /// </summary>
    NormalMap = 34,

    /// <summary>
    /// Selects components of the input; <see cref="ShaderNode.Payload"/> is encoded by <see cref="ShaderNode.EncodeSwizzle(System.ReadOnlySpan{byte})"/>. Input: x.
    /// </summary>
    Swizzle = 35,

    /// <summary>
    /// Concatenates the components of one to four inputs into a vector whose width equals the total component count.
    /// </summary>
    Construct = 36,

    /// <summary>
    /// Elapsed time in seconds (<see cref="ShaderValueType.Float"/>). No inputs.
    /// </summary>
    Time = 37,

    /// <summary>
    /// World-space position of the shaded point (<see cref="ShaderValueType.Float3"/>). No inputs.
    /// </summary>
    WorldPos = 38,

    /// <summary>
    /// Normalized world-space geometric normal, flipped toward the viewer for double-sided back faces (<see cref="ShaderValueType.Float3"/>). No inputs.
    /// </summary>
    WorldNormal = 39,

    /// <summary>
    /// Normalized direction from the shaded point toward the camera (<see cref="ShaderValueType.Float3"/>). No inputs.
    /// </summary>
    ViewDir = 40,

    /// <summary>
    /// First texture coordinate set (<see cref="ShaderValueType.Float2"/>). No inputs.
    /// </summary>
    Uv0 = 41,

    /// <summary>
    /// Vertex color (<see cref="ShaderValueType.Float4"/>). No inputs.
    /// </summary>
    VertexColor = 42,

    /// <summary>
    /// The graph root. Inputs are indexed by <see cref="ShaderSurfaceField"/>; unconnected inputs keep the material defaults.
    /// </summary>
    OutputSurface = 43,

    /// <summary>A value supplied to the custom lighting stage; the payload selects the input.</summary>
    LightingInput = 44,

    /// <summary>The optional custom lighting root; inputs are direct and indirect RGB radiance.</summary>
    OutputLighting = 45,

    /// <summary>Second texture coordinate set.</summary>
    Uv1 = 46,

    /// <summary>Normalized screen-space texture coordinates (xy).</summary>
    ScreenUv = 47,

    /// <summary>Current fragment's rasterized device-space depth.</summary>
    FragmentDepth = 48,

    /// <summary>Point and spot lighting using the PBR BRDF.</summary>
    LocalLightsPbr = 49,

    /// <summary>Point and spot lighting using the stepped toon diffuse model.</summary>
    LocalLightsToon = 50,

    /// <summary>Primary texture coordinate without perspective correction.</summary>
    AffineUv0 = 51,

    /// <summary>
    /// Three-point texture filtering at a derivative-selected mip level.
    /// </summary>
    SampleThreePoint = 52,

    /// <summary>Loads linear view depth from the opt-in scene depth prepass at normalized UV.</summary>
    SampleSceneDepth = 53,

    /// <summary>Scene color supplied to a full-screen post-process graph.</summary>
    SceneColor = 54,
    /// <summary>Scene depth supplied to a full-screen post-process graph.</summary>
    SceneDepth = 55,
    /// <summary>Screen resolution in pixels.</summary>
    ScreenResolution = 56,
    /// <summary>Adjusts color saturation around luminance.</summary>
    Saturation = 57,
    /// <summary>Adjusts color contrast around middle gray.</summary>
    Contrast = 58,
    /// <summary>The full-screen post-process graph output.</summary>
    OutputColor = 59
}
