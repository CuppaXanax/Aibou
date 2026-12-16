using System.Collections.Immutable;
using System.Numerics;
using Aibou.Core.Math;
using Aibou.Rhi;

namespace Aibou.Rhi.Shaders.Graph;

/// <summary>
/// Builds a <see cref="ShaderGraph"/> from statically typed, operator-overloaded <see cref="Expr{T}"/> expressions.
/// </summary>
/// <remarks>
/// <para>
/// Each method appends nodes to the graph under construction and validates operand types immediately, so most errors surface at
/// the call that introduces them. Leaf nodes (inputs, parameters, material inputs and constants) are shared automatically.
/// </para>
/// <para>
/// The following example creates a tiled, tinted surface with a Fresnel rim:
/// </para>
/// <code>
/// var g = new ShaderGraphBuilder("Example/Rim");
/// var uv     = g.Uv0() * g.Param("Tiling", 4f);
/// var albedo = g.Sample("BaseColor", uv) * g.Param("Tint", Color4.White);
/// var rim    = g.Fresnel(power: 3f) * g.Param("RimColor", new Vector3(0.2f, 0.8f, 1f));
/// g.Surface(albedo: albedo.Rgb, roughness: 0.35f, emissive: rim);
/// ShaderGraph graph = g.Build();
/// </code>
/// </remarks>
public sealed class ShaderGraphBuilder
{
    private readonly List<ShaderNode> _nodes = [];
    private readonly Dictionary<(ShaderValueType Type, Vector4 Value), ShaderPort> _constants = [];
    private readonly Dictionary<(ShaderNodeKind Kind, uint Payload), ShaderPort> _leaves = [];
    private readonly Dictionary<string, ShaderPort> _parameters = new(StringComparer.OrdinalIgnoreCase);
    private ShaderNodeId _output = ShaderNodeId.None;
    private ShaderNodeId _lightingOutput = ShaderNodeId.None;

    /// <summary>
    /// Initializes a new <see cref="ShaderGraphBuilder"/>.
    /// </summary>
    /// <param name="name">The name of the graph to build.</param>
    public ShaderGraphBuilder(string name)
        : this(name, MaterialDomain.Surface)
    {
    }

    /// <summary>Initializes a graph builder for the specified material domain.</summary>
    public ShaderGraphBuilder(string name, MaterialDomain domain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((int)domain, (int)MaterialDomain.Particle);
        Name = name;
        Domain = domain;
    }

    /// <summary>
    /// Gets the name of the graph under construction.
    /// </summary>
    public string Name { get; }

    /// <summary>Gets the material domain of the graph under construction.</summary>
    public MaterialDomain Domain { get; }

    /// <summary>
    /// Gets the number of nodes added so far.
    /// </summary>
    public int NodeCount => _nodes.Count;

    // ------------------------------------------------------------------ Inputs

    /// <summary>
    /// Returns the first texture coordinate set.
    /// </summary>
    public Expr<Vector2> Uv0() => Leaf<Vector2>(ShaderNodeKind.Uv0);

    /// <summary>Returns the primary UV interpolated without perspective correction.</summary>
    public Expr<Vector2> AffineUv0() => Leaf<Vector2>(ShaderNodeKind.AffineUv0);

    /// <summary>Returns the second texture coordinate set.</summary>
    public Expr<Vector2> Uv1() => Leaf<Vector2>(ShaderNodeKind.Uv1);

    /// <summary>Returns normalized screen-space texture coordinates.</summary>
    public Expr<Vector2> ScreenUv() => Leaf<Vector2>(ShaderNodeKind.ScreenUv);

    /// <summary>Returns the current scene color for a post-process graph.</summary>
    public Expr<Vector3> SceneColor() => PostProcessLeaf<Vector3>(ShaderNodeKind.SceneColor);

    /// <summary>Returns the current target resolution in pixels for a post-process graph.</summary>
    public Expr<Vector2> ScreenResolution() => PostProcessLeaf<Vector2>(ShaderNodeKind.ScreenResolution);

    /// <summary>Adjusts saturation around perceptual luminance.</summary>
    public Expr<Vector3> Saturation(Expr<Vector3> color, Expr<float> amount) =>
        PostProcessNode(ShaderNodeKind.Saturation, Resolve(color), Resolve(amount));

    /// <summary>Adjusts contrast around middle gray.</summary>
    public Expr<Vector3> Contrast(Expr<Vector3> color, Expr<float> amount) =>
        PostProcessNode(ShaderNodeKind.Contrast, Resolve(color), Resolve(amount));

    /// <summary>Returns the current fragment's rasterized device-space depth.</summary>
    public Expr<float> FragmentDepth() => Leaf<float>(ShaderNodeKind.FragmentDepth);

    /// <summary>Returns scene depth, sampled at the current screen coordinate for surface graphs.</summary>
    public Expr<float> SceneDepth() => Domain == MaterialDomain.PostProcess
        ? PostProcessLeaf<float>(ShaderNodeKind.SceneDepth)
        : SampleSceneDepth(ScreenUv());

    /// <summary>Samples linear view depth at normalized screen coordinates (zero without a depth prepass).</summary>
    /// <param name="uv">Normalized screen coordinates.</param>
    /// <returns>Linear view depth in world units.</returns>
    public Expr<float> SampleSceneDepth(Expr<Vector2> uv) =>
        Node<float>(ShaderNodeKind.SampleSceneDepth, Resolve(uv));

    /// <summary>Returns PBR reflected radiance from point and spot lights for custom lighting.</summary>
    public Expr<Vector3> LocalLightsPbr() => Leaf<Vector3>(ShaderNodeKind.LocalLightsPbr);

    /// <summary>Returns stepped point and spot radiance for custom toon lighting.</summary>
    public Expr<Vector3> LocalLightsToon() => Leaf<Vector3>(ShaderNodeKind.LocalLightsToon);

    /// <summary>
    /// Returns the world-space position of the shaded point.
    /// </summary>
    public Expr<Vector3> WorldPos() => Leaf<Vector3>(ShaderNodeKind.WorldPos);

    /// <summary>
    /// Returns the normalized world-space geometric normal.
    /// </summary>
    public Expr<Vector3> WorldNormal() => Leaf<Vector3>(ShaderNodeKind.WorldNormal);

    /// <summary>
    /// Returns the normalized direction from the shaded point toward the camera.
    /// </summary>
    public Expr<Vector3> ViewDir() => Leaf<Vector3>(ShaderNodeKind.ViewDir);

    /// <summary>
    /// Returns the interpolated vertex color.
    /// </summary>
    public Expr<Vector4> VertexColor() => Leaf<Vector4>(ShaderNodeKind.VertexColor);

    /// <summary>
    /// Returns the elapsed time in seconds.
    /// </summary>
    public Expr<float> Time() => Leaf<float>(ShaderNodeKind.Time);

    /// <summary>Returns the direction toward the primary light.</summary>
    public Expr<Vector3> LightDir() => Lighting<Vector3>(ShaderLightingInput.LightDir);
    /// <summary>Returns the primary light radiance.</summary>
    public Expr<Vector3> LightColor() => Lighting<Vector3>(ShaderLightingInput.LightColor);
    /// <summary>Returns the primary light visibility.</summary>
    public Expr<float> ShadowFactor() => Lighting<float>(ShaderLightingInput.ShadowFactor);
    /// <summary>Returns the ambient irradiance.</summary>
    public Expr<Vector3> AmbientIrradiance() => Lighting<Vector3>(ShaderLightingInput.AmbientIrradiance);
    /// <summary>Returns the evaluated surface base color.</summary>
    public Expr<Vector3> SurfaceBaseColor() => Lighting<Vector3>(ShaderLightingInput.SurfaceBaseColor);
    /// <summary>Returns the evaluated surface shade color.</summary>
    public Expr<Vector3> SurfaceShadeColor() => Lighting<Vector3>(ShaderLightingInput.SurfaceShadeColor);
    /// <summary>Returns the evaluated surface normal.</summary>
    public Expr<Vector3> SurfaceNormal() => Lighting<Vector3>(ShaderLightingInput.SurfaceNormal);
    /// <summary>Returns the evaluated surface roughness.</summary>
    public Expr<float> SurfaceRoughness() => Lighting<float>(ShaderLightingInput.SurfaceRoughness);
    /// <summary>Returns the evaluated surface metallic factor.</summary>
    public Expr<float> SurfaceMetallic() => Lighting<float>(ShaderLightingInput.SurfaceMetallic);
    /// <summary>Returns the evaluated surface occlusion.</summary>
    public Expr<float> SurfaceOcclusion() => Lighting<float>(ShaderLightingInput.SurfaceOcclusion);
    /// <summary>Returns the evaluated surface rim color.</summary>
    public Expr<Vector3> SurfaceRimColor() => Lighting<Vector3>(ShaderLightingInput.SurfaceRimColor);
    /// <summary>Returns the evaluated surface emissive radiance.</summary>
    public Expr<Vector3> SurfaceEmissive() => Lighting<Vector3>(ShaderLightingInput.SurfaceEmissive);

    /// <summary>
    /// Adds a constant node.
    /// </summary>
    /// <typeparam name="T">The constant type.</typeparam>
    /// <param name="value">The constant value.</param>
    /// <returns>The constant expression.</returns>
    public Expr<T> Constant<T>(T value)
        where T : unmanaged
        => new(this, ConstantPort(ShaderNodeTypeRules.TypeOf<T>(), Expr<T>.ToVector4(value)));

    // ------------------------------------------------------------------ Parameters

    /// <summary>
    /// Declares a scalar material parameter.
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="defaultValue">The default value.</param>
    /// <returns>The parameter expression.</returns>
    public Expr<float> Param(string name, float defaultValue) => ParamCore<float>(name, new Vector4(defaultValue, 0f, 0f, 0f));

    /// <summary>
    /// Declares a two-component material parameter.
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="defaultValue">The default value.</param>
    /// <returns>The parameter expression.</returns>
    public Expr<Vector2> Param(string name, Vector2 defaultValue) => ParamCore<Vector2>(name, new Vector4(defaultValue, 0f, 0f));

    /// <summary>
    /// Declares a three-component material parameter.
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="defaultValue">The default value.</param>
    /// <returns>The parameter expression.</returns>
    public Expr<Vector3> Param(string name, Vector3 defaultValue) => ParamCore<Vector3>(name, new Vector4(defaultValue, 0f));

    /// <summary>
    /// Declares a four-component material parameter.
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="defaultValue">The default value.</param>
    /// <returns>The parameter expression.</returns>
    public Expr<Vector4> Param(string name, Vector4 defaultValue) => ParamCore<Vector4>(name, defaultValue);

    /// <summary>
    /// Declares a color material parameter, stored as a four-component vector.
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="defaultValue">The default color.</param>
    /// <returns>The parameter expression.</returns>
    public Expr<Vector4> Param(string name, Color4 defaultValue) =>
        ParamCore<Vector4>(name, new Vector4(defaultValue.R, defaultValue.G, defaultValue.B, defaultValue.A));

    /// <summary>
    /// Declares a texture parameter. The names <c>BaseColor</c>, <c>Normal</c>, <c>MetalRough</c> and <c>Emissive</c> bind the
    /// corresponding material texture slots; other names bind the first free slot.
    /// </summary>
    /// <param name="name">The texture parameter name.</param>
    /// <returns>The texture expression.</returns>
    public Expr<ShaderTexture2D> Texture(string name) => ParamCore<ShaderTexture2D>(name, Vector4.Zero);

    // ------------------------------------------------------------------ Textures

    /// <summary>
    /// Samples a texture parameter with the shared linear wrap sampler.
    /// </summary>
    /// <param name="textureName">The texture parameter name; see <see cref="Texture(string)"/>.</param>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled RGBA value; white when no texture is bound.</returns>
    public Expr<Vector4> Sample(string textureName, Expr<Vector2> uv) => Sample(Texture(textureName), uv);

    /// <summary>
    /// Samples a texture with the shared linear wrap sampler.
    /// </summary>
    /// <param name="texture">The texture expression.</param>
    /// <param name="uv">The texture coordinate.</param>
    /// <returns>The sampled RGBA value; white when no texture is bound.</returns>
    public Expr<Vector4> Sample(Expr<ShaderTexture2D> texture, Expr<Vector2> uv) =>
        Node<Vector4>(ShaderNodeKind.SampleTexture, Resolve(texture), Resolve(uv));

    /// <summary>
    /// Samples a material texture with mip-aware three-point filtering.
    /// </summary>
    /// <param name="texture">The material texture.</param>
    /// <param name="uv">Normalized texture coordinates.</param>
    /// <returns>Filtered RGBA, or white if no texture is bound.</returns>
    /// <param name="addressMode">Texture coordinate address mode.</param>
    public Expr<Vector4> SampleThreePoint(Expr<ShaderTexture2D> texture, Expr<Vector2> uv, RhiAddressMode addressMode = RhiAddressMode.Wrap)
    {
        if (!Enum.IsDefined(addressMode))
        {
            throw new ArgumentOutOfRangeException(nameof(addressMode));
        }

        return new Expr<Vector4>(this, AddNode(ShaderNodeKind.SampleThreePoint,
            ShaderValueType.Float4, [Resolve(texture), Resolve(uv)], payload: (uint)addressMode));
    }

    /// <summary>
    /// Samples a named material texture with mip-aware three-point filtering.
    /// </summary>
    /// <param name="textureName">Material texture parameter name.</param>
    /// <param name="uv">Normalized texture coordinates.</param>
    /// <returns>Filtered RGBA.</returns>
    /// <param name="addressMode">Texture coordinate address mode.</param>
    public Expr<Vector4> SampleThreePoint(string textureName, Expr<Vector2> uv, RhiAddressMode addressMode = RhiAddressMode.Wrap) =>
        SampleThreePoint(Texture(textureName), uv, addressMode);

    /// <summary>
    /// Perturbs the interpolated world normal with a tangent-space normal texture.
    /// </summary>
    /// <param name="textureName">The texture parameter name, usually <c>Normal</c>.</param>
    /// <param name="uv">The texture coordinate.</param>
    /// <param name="strength">The strength applied to the tangent-space XY components.</param>
    /// <returns>The perturbed world-space normal.</returns>
    public Expr<Vector3> NormalMap(string textureName, Expr<Vector2> uv, Expr<float> strength) =>
        Node<Vector3>(ShaderNodeKind.NormalMap, Resolve(Texture(textureName)), Resolve(uv), Resolve(strength));

    // ------------------------------------------------------------------ Material inputs

    /// <summary>
    /// Returns the material base color factor.
    /// </summary>
    public Expr<Vector4> MaterialBaseColor() => Material<Vector4>(ShaderMaterialInput.BaseColor);

    /// <summary>
    /// Returns the material emissive color multiplied by its strength.
    /// </summary>
    public Expr<Vector3> MaterialEmissive() => Material<Vector3>(ShaderMaterialInput.Emissive);

    /// <summary>
    /// Returns the material metallic factor.
    /// </summary>
    public Expr<float> MaterialMetallic() => Material<float>(ShaderMaterialInput.Metallic);

    /// <summary>
    /// Returns the material roughness factor.
    /// </summary>
    public Expr<float> MaterialRoughness() => Material<float>(ShaderMaterialInput.Roughness);

    /// <summary>
    /// Returns the material normal map strength (1 when unset).
    /// </summary>
    public Expr<float> MaterialNormalScale() => Material<float>(ShaderMaterialInput.NormalScale);

    /// <summary>
    /// Returns the material occlusion strength (1 when unset).
    /// </summary>
    public Expr<float> MaterialOcclusion() => Material<float>(ShaderMaterialInput.Occlusion);

    /// <summary>
    /// Returns the material toon shade color.
    /// </summary>
    public Expr<Vector3> MaterialShadeColor() => Material<Vector3>(ShaderMaterialInput.ShadeColor);

    /// <summary>
    /// Returns the material toon rim color.
    /// </summary>
    public Expr<Vector3> MaterialRimColor() => Material<Vector3>(ShaderMaterialInput.RimColor);

    /// <summary>
    /// Returns a scalar built-in material input.
    /// </summary>
    /// <param name="input">The material input; must be a scalar input.</param>
    /// <returns>The material input expression.</returns>
    /// <exception cref="ArgumentException"><paramref name="input"/> is not a scalar input.</exception>
    public Expr<float> MaterialScalar(ShaderMaterialInput input)
    {
        if (ShaderNodeTypeRules.MaterialInputType(input) != ShaderValueType.Float)
        {
            throw new ArgumentException($"Material input {input} is not a scalar.", nameof(input));
        }
        return Material<float>(input);
    }

    // ------------------------------------------------------------------ Math

    /// <summary>Linearly interpolates between two values.</summary>
    public Expr<T> Lerp<T>(Expr<T> a, Expr<T> b, Expr<T> t) where T : unmanaged => Ternary<T, T, T, T>(ShaderNodeKind.Lerp, a, b, t);

    /// <summary>Linearly interpolates between two values with a scalar factor.</summary>
    public Expr<T> Lerp<T>(Expr<T> a, Expr<T> b, Expr<float> t) where T : unmanaged => Ternary<T, T, float, T>(ShaderNodeKind.Lerp, a, b, t);

    /// <summary>Clamps a value component-wise.</summary>
    public Expr<T> Clamp<T>(Expr<T> x, Expr<T> min, Expr<T> max) where T : unmanaged => Ternary<T, T, T, T>(ShaderNodeKind.Clamp, x, min, max);

    /// <summary>Clamps a value to scalar bounds.</summary>
    public Expr<T> Clamp<T>(Expr<T> x, Expr<float> min, Expr<float> max) where T : unmanaged => Ternary<T, float, float, T>(ShaderNodeKind.Clamp, x, min, max);

    /// <summary>Clamps a value to the [0, 1] range.</summary>
    public Expr<T> Saturate<T>(Expr<T> x) where T : unmanaged => UnaryNode<T>(ShaderNodeKind.Saturate, x);

    /// <summary>Returns 1 where <paramref name="x"/> is greater than or equal to <paramref name="edge"/>; otherwise 0.</summary>
    public Expr<T> Step<T>(Expr<T> edge, Expr<T> x) where T : unmanaged => BinaryNode<T, T, T>(ShaderNodeKind.Step, edge, x);

    /// <summary>Returns 1 where <paramref name="x"/> is greater than or equal to a scalar <paramref name="edge"/>; otherwise 0.</summary>
    public Expr<T> Step<T>(Expr<float> edge, Expr<T> x) where T : unmanaged => BinaryNode<float, T, T>(ShaderNodeKind.Step, edge, x);

    /// <summary>Performs Hermite interpolation between two edges.</summary>
    public Expr<T> Smoothstep<T>(Expr<T> edge0, Expr<T> edge1, Expr<T> x) where T : unmanaged => Ternary<T, T, T, T>(ShaderNodeKind.Smoothstep, edge0, edge1, x);

    /// <summary>Performs Hermite interpolation between two scalar edges.</summary>
    public Expr<T> Smoothstep<T>(Expr<float> edge0, Expr<float> edge1, Expr<T> x) where T : unmanaged => Ternary<float, float, T, T>(ShaderNodeKind.Smoothstep, edge0, edge1, x);

    /// <summary>Raises a value to a power component-wise.</summary>
    public Expr<T> Pow<T>(Expr<T> x, Expr<T> exponent) where T : unmanaged => BinaryNode<T, T, T>(ShaderNodeKind.Pow, x, exponent);

    /// <summary>Raises a value to a scalar power.</summary>
    public Expr<T> Pow<T>(Expr<T> x, Expr<float> exponent) where T : unmanaged => BinaryNode<T, float, T>(ShaderNodeKind.Pow, x, exponent);

    /// <summary>Returns the component-wise minimum.</summary>
    public Expr<T> Min<T>(Expr<T> a, Expr<T> b) where T : unmanaged => BinaryNode<T, T, T>(ShaderNodeKind.Min, a, b);

    /// <summary>Returns the component-wise minimum with a scalar.</summary>
    public Expr<T> Min<T>(Expr<T> a, Expr<float> b) where T : unmanaged => BinaryNode<T, float, T>(ShaderNodeKind.Min, a, b);

    /// <summary>Returns the component-wise maximum.</summary>
    public Expr<T> Max<T>(Expr<T> a, Expr<T> b) where T : unmanaged => BinaryNode<T, T, T>(ShaderNodeKind.Max, a, b);

    /// <summary>Returns the component-wise maximum with a scalar.</summary>
    public Expr<T> Max<T>(Expr<T> a, Expr<float> b) where T : unmanaged => BinaryNode<T, float, T>(ShaderNodeKind.Max, a, b);

    /// <summary>Returns the sine of a value in radians.</summary>
    public Expr<T> Sin<T>(Expr<T> x) where T : unmanaged => UnaryNode<T>(ShaderNodeKind.Sin, x);

    /// <summary>Returns the cosine of a value in radians.</summary>
    public Expr<T> Cos<T>(Expr<T> x) where T : unmanaged => UnaryNode<T>(ShaderNodeKind.Cos, x);

    /// <summary>Returns the absolute value.</summary>
    public Expr<T> Abs<T>(Expr<T> x) where T : unmanaged => UnaryNode<T>(ShaderNodeKind.Abs, x);

    /// <summary>Returns the largest integer not greater than the value.</summary>
    public Expr<T> Floor<T>(Expr<T> x) where T : unmanaged => UnaryNode<T>(ShaderNodeKind.Floor, x);

    /// <summary>Returns the fractional part of the value.</summary>
    public Expr<T> Frac<T>(Expr<T> x) where T : unmanaged => UnaryNode<T>(ShaderNodeKind.Frac, x);

    /// <summary>Returns 1 minus the value.</summary>
    public Expr<T> OneMinus<T>(Expr<T> x) where T : unmanaged => UnaryNode<T>(ShaderNodeKind.OneMinus, x);

    /// <summary>Returns the square root of the value.</summary>
    public Expr<T> Sqrt<T>(Expr<T> x) where T : unmanaged => UnaryNode<T>(ShaderNodeKind.Sqrt, x);

    /// <summary>Returns the dot product of two vectors.</summary>
    public Expr<float> Dot<T>(Expr<T> a, Expr<T> b) where T : unmanaged => BinaryNode<T, T, float>(ShaderNodeKind.Dot, a, b);

    /// <summary>Returns the length of a vector.</summary>
    public Expr<float> Length<T>(Expr<T> x) where T : unmanaged => Map<T, float>(ShaderNodeKind.Length, x);

    /// <summary>Returns a unit vector in the direction of the value.</summary>
    public Expr<T> Normalize<T>(Expr<T> x) where T : unmanaged => UnaryNode<T>(ShaderNodeKind.Normalize, x);

    /// <summary>Returns the cross product of two vectors.</summary>
    public Expr<Vector3> Cross(Expr<Vector3> a, Expr<Vector3> b) => BinaryNode<Vector3, Vector3, Vector3>(ShaderNodeKind.Cross, a, b);

    /// <summary>Reflects an incident vector about a normal.</summary>
    public Expr<Vector3> Reflect(Expr<Vector3> incident, Expr<Vector3> normal) => BinaryNode<Vector3, Vector3, Vector3>(ShaderNodeKind.Reflect, incident, normal);

    /// <summary>Refracts an incident vector through a surface with the specified ratio of indices of refraction.</summary>
    public Expr<Vector3> Refract(Expr<Vector3> incident, Expr<Vector3> normal, Expr<float> eta) =>
        Ternary<Vector3, Vector3, float, Vector3>(ShaderNodeKind.Refract, incident, normal, eta);

    // ------------------------------------------------------------------ Effects

    /// <summary>
    /// Returns the facing ratio <c>pow(1 - saturate(dot(N, V)), power)</c> for the interpolated world normal and view direction.
    /// </summary>
    /// <param name="power">The falloff exponent.</param>
    public Expr<float> Fresnel(Expr<float> power) => Fresnel(WorldNormal(), ViewDir(), power);

    /// <summary>
    /// Returns the facing ratio <c>pow(1 - saturate(dot(normal, viewDir)), power)</c>.
    /// </summary>
    /// <param name="normal">The unit surface normal.</param>
    /// <param name="viewDir">The unit direction toward the viewer.</param>
    /// <param name="power">The falloff exponent.</param>
    public Expr<float> Fresnel(Expr<Vector3> normal, Expr<Vector3> viewDir, Expr<float> power) =>
        Ternary<Vector3, Vector3, float, float>(ShaderNodeKind.Fresnel, normal, viewDir, power);

    /// <summary>
    /// Returns a thin-film interference tint for a film of the specified normalized thickness viewed at the specified angle.
    /// </summary>
    /// <param name="thickness">The normalized film thickness (1 corresponds to roughly 1000 nanometers).</param>
    /// <param name="cosTheta">The cosine of the angle between the normal and the view direction.</param>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Fluent ShaderGraphBuilder instance API.")]
    public Expr<Vector3> ThinFilm(Expr<float> thickness, Expr<float> cosTheta) =>
        Binary<float, float, Vector3>(ShaderNodeKind.ThinFilm, thickness, cosTheta);

    /// <summary>
    /// Returns smooth value noise in the [0, 1] range.
    /// </summary>
    /// <param name="position">The sample position.</param>
    public Expr<float> Noise3D(Expr<Vector3> position) => Map<Vector3, float>(ShaderNodeKind.Noise3D, position);

    /// <summary>
    /// Returns fractal Brownian motion built from <see cref="Noise3D(Expr{Vector3})"/>.
    /// </summary>
    /// <param name="position">The sample position.</param>
    /// <param name="octaves">The number of octaves, from 1 to 8.</param>
    public Expr<float> Fbm3D(Expr<Vector3> position, int octaves = 4)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(octaves, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(octaves, 8);
        return new Expr<float>(this, AddNode(ShaderNodeKind.Fbm3D, ShaderValueType.Float, [Resolve(position)], payload: (uint)octaves));
    }

    // ------------------------------------------------------------------ Construction and swizzles

    /// <summary>Constructs a two-component vector.</summary>
    public Expr<Vector2> Float2(Expr<float> x, Expr<float> y) => Node<Vector2>(ShaderNodeKind.Construct, Resolve(x), Resolve(y));

    /// <summary>Constructs a three-component vector.</summary>
    public Expr<Vector3> Float3(Expr<float> x, Expr<float> y, Expr<float> z) => Node<Vector3>(ShaderNodeKind.Construct, Resolve(x), Resolve(y), Resolve(z));

    /// <summary>Constructs a three-component vector from a two-component vector and a scalar.</summary>
    public Expr<Vector3> Float3(Expr<Vector2> xy, Expr<float> z) => Node<Vector3>(ShaderNodeKind.Construct, Resolve(xy), Resolve(z));

    /// <summary>Constructs a four-component vector.</summary>
    public Expr<Vector4> Float4(Expr<float> x, Expr<float> y, Expr<float> z, Expr<float> w) =>
        Node<Vector4>(ShaderNodeKind.Construct, Resolve(x), Resolve(y), Resolve(z), Resolve(w));

    /// <summary>Constructs a four-component vector from a three-component vector and a scalar.</summary>
    public Expr<Vector4> Float4(Expr<Vector3> xyz, Expr<float> w) => Node<Vector4>(ShaderNodeKind.Construct, Resolve(xyz), Resolve(w));

    /// <summary>
    /// Selects components of a value by name.
    /// </summary>
    /// <typeparam name="TIn">The source type.</typeparam>
    /// <typeparam name="TOut">The result type; its component count must equal the length of <paramref name="mask"/>.</typeparam>
    /// <param name="value">The source value.</param>
    /// <param name="mask">One to four characters from <c>xyzw</c> or <c>rgba</c>.</param>
    /// <returns>The selected components.</returns>
    public Expr<TOut> Swizzle<TIn, TOut>(Expr<TIn> value, string mask)
        where TIn : unmanaged
        where TOut : unmanaged
    {
        ArgumentException.ThrowIfNullOrEmpty(mask);
        if (mask.Length != ShaderNodeTypeRules.Width(ShaderNodeTypeRules.TypeOf<TOut>()))
        {
            throw new ArgumentException($"Swizzle '{mask}' does not produce a {typeof(TOut).Name}.", nameof(mask));
        }
        Span<byte> components = stackalloc byte[mask.Length];
        for (int i = 0; i < mask.Length; i++)
        {
            components[i] = mask[i] switch
            {
                'x' or 'r' => 0,
                'y' or 'g' => 1,
                'z' or 'b' => 2,
                'w' or 'a' => 3,
                _ => throw new ArgumentException($"Invalid swizzle component '{mask[i]}'.", nameof(mask))
            };
        }
        if (value.Builder is not null)
        {
            _ = Resolve(value);
        }
        return SwizzleCore<TIn, TOut>(value, components);
    }

    // ------------------------------------------------------------------ Output

    /// <summary>Defines the direct and indirect RGB radiance of a custom lighting model.</summary>
    /// <param name="directColor">The direct radiance expression.</param>
    /// <param name="indirectColor">The indirect radiance expression.</param>
    public void CustomLighting(Expr<Vector3> directColor, Expr<Vector3> indirectColor)
    {
        if (_lightingOutput.IsValid)
        {
            throw new InvalidOperationException($"Shader graph '{Name}' already has custom lighting.");
        }
        _lightingOutput = AddNode(ShaderNodeKind.OutputLighting, ShaderValueType.Void,
            [Resolve(directColor), Resolve(indirectColor)]).Node;
    }

    /// <summary>
    /// Adds the <see cref="ShaderNodeKind.OutputSurface"/> root. Unset arguments keep the material defaults.
    /// </summary>
    /// <param name="albedo">The linear base color.</param>
    /// <param name="alpha">The opacity.</param>
    /// <param name="normal">The world-space shading normal; normalized by the generated code.</param>
    /// <param name="metallic">The metallic factor.</param>
    /// <param name="roughness">The perceptual roughness.</param>
    /// <param name="occlusion">The ambient occlusion.</param>
    /// <param name="emissive">The emitted linear radiance.</param>
    /// <param name="shadeColor">The toon shade color.</param>
    /// <param name="rimColor">The toon rim color.</param>
    /// <returns>The identifier of the output node.</returns>
    /// <exception cref="InvalidOperationException">The output node has already been added.</exception>
    public ShaderNodeId Surface(
        Expr<Vector3> albedo = default,
        Expr<float> alpha = default,
        Expr<Vector3> normal = default,
        Expr<float> metallic = default,
        Expr<float> roughness = default,
        Expr<float> occlusion = default,
        Expr<Vector3> emissive = default,
        Expr<Vector3> shadeColor = default,
        Expr<Vector3> rimColor = default)
    {
        if (Domain == MaterialDomain.PostProcess)
        {
            throw new InvalidOperationException("PostProcess graphs must use OutputColor.");
        }

        if (_output.IsValid)
        {
            throw new InvalidOperationException($"Shader graph '{Name}' already has an output surface.");
        }

        ReadOnlySpan<ShaderPort> inputs =
        [
            ResolveOptional(albedo),
            ResolveOptional(alpha),
            ResolveOptional(normal),
            ResolveOptional(metallic),
            ResolveOptional(roughness),
            ResolveOptional(occlusion),
            ResolveOptional(emissive),
            ResolveOptional(shadeColor),
            ResolveOptional(rimColor),
        ];
        _output = AddNode(ShaderNodeKind.OutputSurface, ShaderValueType.Void, inputs).Node;
        return _output;
    }

    /// <summary>Defines the full-screen color output of a PostProcess graph.</summary>
    public ShaderNodeId OutputColor(Expr<Vector3> color)
    {
        if (Domain != MaterialDomain.PostProcess)
        {
            throw new InvalidOperationException("OutputColor is valid only for the PostProcess domain.");
        }

        if (_output.IsValid)
        {
            throw new InvalidOperationException($"Shader graph '{Name}' already has an output.");
        }

        _output = AddNode(ShaderNodeKind.OutputColor, ShaderValueType.Void, [Resolve(color)]).Node;
        return _output;
    }

    /// <summary>
    /// Validates the nodes and creates the immutable <see cref="ShaderGraph"/>.
    /// </summary>
    /// <returns>The graph.</returns>
    /// <exception cref="InvalidOperationException"><see cref="Surface"/> has not been called.</exception>
    public ShaderGraph Build()
    {
        if (!_output.IsValid)
        {
            throw new InvalidOperationException(Domain == MaterialDomain.PostProcess
                ? $"Shader graph '{Name}' has no output color; call OutputColor before Build."
                : $"Shader graph '{Name}' has no output surface; call Surface before Build.");
        }
        return ShaderGraph.Create(Name, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_nodes), Domain);
    }

    // ------------------------------------------------------------------ Internals

    internal static Expr<TR> Binary<TA, TB, TR>(ShaderNodeKind kind, Expr<TA> a, Expr<TB> b)
        where TA : unmanaged
        where TB : unmanaged
        where TR : unmanaged
    {
        ShaderGraphBuilder? builder = a.Builder ?? b.Builder;
        if (builder is null)
        {
            if (a.IsUnset || b.IsUnset)
            {
                throw new ArgumentException($"An unset expression cannot be used as an operand of {kind}.");
            }
            return new Expr<TR>(FoldBinary(kind, a.Literal, ShaderNodeTypeRules.TypeOf<TA>(), b.Literal, ShaderNodeTypeRules.TypeOf<TB>(), ShaderNodeTypeRules.TypeOf<TR>()));
        }
        return builder.Node<TR>(kind, builder.Resolve(a), builder.Resolve(b));
    }

    internal static Expr<T> Unary<T>(ShaderNodeKind kind, Expr<T> a)
        where T : unmanaged
    {
        if (a.Builder is null)
        {
            if (kind == ShaderNodeKind.Negate && a.IsLiteral)
            {
                return new Expr<T>(-a.Literal);
            }
            throw new InvalidOperationException($"{kind} requires an expression created by a {nameof(ShaderGraphBuilder)}.");
        }
        return a.Builder.Node<T>(kind, a.Builder.Resolve(a));
    }

    internal static Expr<TOut> SwizzleCore<TIn, TOut>(Expr<TIn> value, ReadOnlySpan<byte> components)
        where TIn : unmanaged
        where TOut : unmanaged
    {
        if (value.Builder is null)
        {
            if (!value.IsLiteral)
            {
                throw new InvalidOperationException("Cannot swizzle an unset expression.");
            }
            Span<float> source = [value.Literal.X, value.Literal.Y, value.Literal.Z, value.Literal.W];
            Span<float> result = stackalloc float[4];
            for (int i = 0; i < components.Length; i++)
            {
                result[i] = source[components[i]];
            }
            return new Expr<TOut>(new Vector4(result[0], result[1], result[2], result[3]));
        }

        ShaderGraphBuilder builder = value.Builder;
        return new Expr<TOut>(builder, builder.AddNode(
            ShaderNodeKind.Swizzle,
            ShaderNodeTypeRules.TypeOf<TOut>(),
            [builder.Resolve(value)],
            payload: ShaderNode.EncodeSwizzle(components)));
    }

    private Expr<T> UnaryNode<T>(ShaderNodeKind kind, Expr<T> a)
        where T : unmanaged
        => Node<T>(kind, Resolve(a));

    private Expr<TR> BinaryNode<TA, TB, TR>(ShaderNodeKind kind, Expr<TA> a, Expr<TB> b)
        where TA : unmanaged
        where TB : unmanaged
        where TR : unmanaged
        => Node<TR>(kind, Resolve(a), Resolve(b));

    private Expr<T> Ternary<TA, TB, TC, T>(ShaderNodeKind kind, Expr<TA> a, Expr<TB> b, Expr<TC> c)
        where TA : unmanaged
        where TB : unmanaged
        where TC : unmanaged
        where T : unmanaged
        => Node<T>(kind, Resolve(a), Resolve(b), Resolve(c));

    private Expr<TR> Map<TA, TR>(ShaderNodeKind kind, Expr<TA> a)
        where TA : unmanaged
        where TR : unmanaged
        => Node<TR>(kind, Resolve(a));

    private Expr<T> Node<T>(ShaderNodeKind kind, params ReadOnlySpan<ShaderPort> inputs)
        where T : unmanaged
        => new(this, AddNode(kind, ShaderNodeTypeRules.TypeOf<T>(), inputs));

    private Expr<T> Leaf<T>(ShaderNodeKind kind, uint payload = 0)
        where T : unmanaged
    {
        if (!_leaves.TryGetValue((kind, payload), out ShaderPort port))
        {
            port = AddNode(kind, ShaderNodeTypeRules.TypeOf<T>(), [], payload: payload);
            _leaves.Add((kind, payload), port);
        }

        return new Expr<T>(this, port);
    }

    private Expr<T> PostProcessLeaf<T>(ShaderNodeKind kind) where T : unmanaged
    {
        EnsurePostProcessDomain();
        return Leaf<T>(kind);
    }

    private Expr<Vector3> PostProcessNode(ShaderNodeKind kind, ShaderPort color, ShaderPort amount)
    {
        EnsurePostProcessDomain();
        return new Expr<Vector3>(this, AddNode(kind, ShaderValueType.Float3, [color, amount]));
    }

    private void EnsurePostProcessDomain()
    {
        if (Domain != MaterialDomain.PostProcess)
        {
            throw new InvalidOperationException("Full-screen post-process nodes require the PostProcess material domain.");
        }
    }

    private Expr<T> Material<T>(ShaderMaterialInput input)
        where T : unmanaged
        => Leaf<T>(ShaderNodeKind.MaterialInput, (uint)input);

    private Expr<T> Lighting<T>(ShaderLightingInput input)
        where T : unmanaged
        => Leaf<T>(ShaderNodeKind.LightingInput, (uint)input);

    private Expr<T> ParamCore<T>(string name, Vector4 defaultValue)
        where T : unmanaged
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ShaderValueType type = ShaderNodeTypeRules.TypeOf<T>();
        if (_parameters.TryGetValue(name, out ShaderPort existing))
        {
            ShaderNode node = _nodes[existing.Node.Value];
            if (node.ValueType != type || node.InlineConstant != defaultValue)
            {
                throw new ShaderGraphException(node.Id, $"parameter '{name}' is already declared as {node.ValueType} with default {node.InlineConstant}.");
            }
            return new Expr<T>(this, existing);
        }

        ShaderPort port = AddNode(ShaderNodeKind.Parameter, type, [], defaultValue, name);
        _parameters.Add(name, port);
        return new Expr<T>(this, port);
    }

    private ShaderPort ConstantPort(ShaderValueType type, Vector4 value)
    {
        if (!_constants.TryGetValue((type, value), out ShaderPort port))
        {
            port = AddNode(ShaderNodeKind.Constant, type, [], value);
            _constants.Add((type, value), port);
        }
        return port;
    }

    private ShaderPort Resolve<T>(Expr<T> expr)
        where T : unmanaged
    {
        if (expr.IsUnset)
        {
            throw new ArgumentException($"An unset Expr<{typeof(T).Name}> cannot be used as an operand.");
        }
        if (expr.IsLiteral)
        {
            return ConstantPort(ShaderNodeTypeRules.TypeOf<T>(), expr.Literal);
        }
        if (!ReferenceEquals(expr.Builder, this))
        {
            throw new InvalidOperationException($"The expression belongs to a different {nameof(ShaderGraphBuilder)} than '{Name}'.");
        }
        return expr.Port;
    }

    private ShaderPort ResolveOptional<T>(Expr<T> expr)
        where T : unmanaged
        => expr.IsUnset ? ShaderPort.None : Resolve(expr);

    private ShaderPort AddNode(
        ShaderNodeKind kind,
        ShaderValueType type,
        ReadOnlySpan<ShaderPort> inputs,
        Vector4 constant = default,
        string? parameterName = null,
        uint payload = 0)
    {
        if (_output.IsValid && _lightingOutput.IsValid)
        {
            throw new InvalidOperationException($"Shader graph '{Name}' is complete; no nodes can be added after both outputs.");
        }

        var id = new ShaderNodeId(_nodes.Count);
        var node = new ShaderNode(id, kind, type, ImmutableArray.Create(inputs), constant, parameterName, payload);

        Span<ShaderValueType> inputTypes = stackalloc ShaderValueType[inputs.Length];
        for (int i = 0; i < inputs.Length; i++)
        {
            inputTypes[i] = inputs[i].IsConnected ? _nodes[inputs[i].Node.Value].ValueType : ShaderValueType.Void;
        }
        ShaderValueType inferred = ShaderNodeTypeRules.Infer(node, inputTypes, out string? error);
        if (error is not null)
        {
            throw new ShaderGraphException(id, error);
        }
        if (inferred != type)
        {
            throw new ShaderGraphException(id, $"{kind} produces {inferred}, not {type}.");
        }

        _nodes.Add(node);
        return node.Output;
    }

    private static Vector4 FoldBinary(ShaderNodeKind kind, Vector4 a, ShaderValueType ta, Vector4 b, ShaderValueType tb, ShaderValueType tr)
    {
        if (ta == ShaderValueType.Float)
        {
            a = new Vector4(a.X);
        }

        if (tb == ShaderValueType.Float)
        {
            b = new Vector4(b.X);
        }

        Vector4 r = kind switch
        {
            ShaderNodeKind.Add => a + b,
            ShaderNodeKind.Sub => a - b,
            ShaderNodeKind.Mul => a * b,
            ShaderNodeKind.Div => a / b,
            ShaderNodeKind.Min => Vector4.Min(a, b),
            ShaderNodeKind.Max => Vector4.Max(a, b),
            _ => throw new InvalidOperationException($"{kind} requires an expression created by a {nameof(ShaderGraphBuilder)}.")
        };
        int width = ShaderNodeTypeRules.Width(tr);
        return new Vector4(r.X, width > 1 ? r.Y : 0f, width > 2 ? r.Z : 0f, width > 3 ? r.W : 0f);
    }
}
