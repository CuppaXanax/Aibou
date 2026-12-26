using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Materials;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Represents a mutable render-side material instance supporting zero-allocation parameter updates and precomputed permutation keys.
/// </summary>
public sealed class MaterialInstance
{
    [InlineArray(8)]
    private struct BoundTextureVersionArray
    {
        private uint _e0;
    }

    private readonly AssetHandle<AibouTexture>[] _assetTextures = new AssetHandle<AibouTexture>[8];
    private BoundTextureVersionArray _boundTextureVersions;
    private uint _customOverrideMask;

    /// <summary>
    /// Gets the content texture handle cached at material creation.
    /// </summary>
    /// <param name="slot">The texture slot.</param>
    /// <returns>The content texture handle.</returns>
    public AssetHandle<AibouTexture> GetAssetTexture(MaterialTextureSlot slot) => _assetTextures[(int)slot];

    /// <summary>
    /// Caches a content texture handle at material creation.
    /// </summary>
    /// <param name="slot">The texture slot.</param>
    /// <param name="handle">The content texture handle.</param>
    public void SetAssetTexture(MaterialTextureSlot slot, AssetHandle<AibouTexture> handle) => _assetTextures[(int)slot] = handle;

    /// <summary>
    /// Gets the content version of the texture currently bound to the specified slot.
    /// </summary>
    /// <param name="slot">The texture slot.</param>
    /// <returns>The bound texture's content version, or zero when unbound.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint GetBoundTextureVersion(MaterialTextureSlot slot) => _boundTextureVersions[(int)slot];

    /// <summary>
    /// Records the content version of the texture bound to the specified slot without allocating.
    /// </summary>
    /// <param name="slot">The texture slot.</param>
    /// <param name="version">The bound texture's content version.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetBoundTextureVersion(MaterialTextureSlot slot, uint version) => _boundTextureVersions[(int)slot] = version;

    internal void SetFeaturesInPlace(ShaderFeatureFlags features)
    {
        Features = features & Template.SupportedFeatures;
        RecomputePassKeys();
    }

    internal void BumpVersion() => Version++;
    private readonly ShaderPermutationKey[] _passKeys = new ShaderPermutationKey[(int)ShaderPassId.Count];
    private uint _drawFlags;
    private float _depthRimWidth = 0.025f;
    private float _depthRimThreshold = 0.03f;
    private ToonSubsurfaceSettings _subsurface = ToonSubsurfaceSettings.Default;
    private SkinDiffusionProfile _skinProfile = SkinDiffusionProfile.Default;
    private EyeOpticsProfile _eyeOptics = EyeOpticsProfile.Default;
    private HairFiberProfile _hairFiber = HairFiberProfile.Default;
    private FabricMaterialProfile _fabricProfile = FabricMaterialProfile.Default;
    private PhysicalMaterialProfile _physicalProfile = PhysicalMaterialProfile.Default;
    private CharacterLightControls _characterLightControls = CharacterLightControls.Neutral;
    internal Vector4 PrincipledProfile { get; set; }
    private float _toonUnlitExposure = 1f;
    private float _toonUnlitShade;
    private float _outlineMinPixelWidth;

    /// <summary>
    /// Backing GPU parameter block uploaded into per-draw root constants.
    /// </summary>
    public MaterialGpuParams Params;

    /// <summary>
    /// Backing custom scalar buffer uploaded into <c>FrameConstants.MaterialCustom</c>.
    /// </summary>
    public MaterialCustomArray CustomData;

    internal uint CustomOverrideMask => _customOverrideMask;

    internal void ClearCustomOverrides() => _customOverrideMask = 0;

    /// <summary>
    /// Gets the parent material template.
    /// </summary>
    public MaterialTemplate Template { get; }

    /// <summary>
    /// Gets or sets the base render state for this material instance.
    /// </summary>
    public RenderStateKey RenderState { get; set; }

    /// <summary>
    /// Gets the active material-level shader feature flags.
    /// </summary>
    public ShaderFeatureFlags Features { get; private set; }

    /// <summary>
    /// Gets the monotonically incremented mutation counter for this instance.
    /// </summary>
    public uint Version { get; private set; }

    /// <summary>
    /// Gets the bound base color texture handle.
    /// </summary>
    public RhiTextureHandle BaseColorTexture { get; private set; }

    /// <summary>
    /// Gets the bound tangent-space normal map texture handle.
    /// </summary>
    public RhiTextureHandle NormalTexture { get; private set; }

    /// <summary>
    /// Gets the bound emissive texture handle.
    /// </summary>
    public RhiTextureHandle EmissiveTexture { get; private set; }

    /// <summary>
    /// Gets the bound metallic-roughness texture handle.
    /// </summary>
    public RhiTextureHandle MetalRoughTexture { get; private set; }

    /// <summary>
    /// Gets the bound toon ramp texture.
    /// </summary>
    public RhiTextureHandle RampTexture { get; private set; }

    /// <summary>
    /// Gets the bound illustration lighting map.
    /// </summary>
    public RhiTextureHandle IlmTexture { get; private set; }

    /// <summary>
    /// Gets the bound face shadow distance field.
    /// </summary>
    public RhiTextureHandle SdfFaceTexture { get; private set; }

    /// <summary>
    /// Gets the bound custom material texture.
    /// </summary>
    public RhiTextureHandle Custom0Texture { get; private set; }

    /// <summary>
    /// Gets the material's packed draw flags.
    /// </summary>
    public uint DrawFlags => _drawFlags;

    /// <summary>Gets or sets the interpretation of illustration lighting map channels.</summary>
    public IlmChannelLayout IlmChannelLayout
    {
        get => (IlmChannelLayout)((_drawFlags & (uint)MaterialDrawFlags.IlmLayoutMask) >> 8);
        set
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)value, (uint)IlmChannelLayout.Custom);
            uint next = (_drawFlags & ~(uint)MaterialDrawFlags.IlmLayoutMask) | ((uint)value << 8);
            if (next == _drawFlags)
            {
                return;
            }

            _drawFlags = next;
            Version++;
        }
    }

    /// <summary>
    /// Gets or sets how an <c>Aibou/MToon</c> material responds to light; other templates ignore the mode.
    /// </summary>
    public MaterialToonLighting ToonLighting
    {
        get => (MaterialToonLighting)((_drawFlags & (uint)MaterialDrawFlags.ToonLightingMask) >> 12);
        set
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)value, (uint)MaterialToonLighting.SubsurfaceProfile);
            uint next = (_drawFlags & ~(uint)MaterialDrawFlags.ToonLightingMask) | ((uint)value << 12);
            if (next == _drawFlags)
            {
                return;
            }

            _drawFlags = next;
            Version++;
        }
    }

    /// <summary>Gets or sets the subsurface controls used by the toon subsurface modes.</summary>
    public ToonSubsurfaceSettings Subsurface
    {
        get => _subsurface;
        set
        {
            _subsurface = value;
            Version++;
        }
    }

    /// <summary>Gets or sets the active principled/character response mode for <c>Aibou/Standard</c> materials.</summary>
    public CharacterSurfaceKind PrincipledMode
    {
        get
        {
            int raw = PrincipledProfile.W < 0f ? (int)(-PrincipledProfile.W) : 0;
            return raw is >= 0 and <= 9 or 11 ? (CharacterSurfaceKind)raw : CharacterSurfaceKind.Standard;
        }
        set
        {
            float mode = (float)value;
            float weight = PrincipledProfile.W < 0f ? PrincipledProfile.X : 1f;
            float thickness = PrincipledProfile.W < 0f ? PrincipledProfile.Y : 1f;
            float film = PrincipledProfile.W < 0f ? PrincipledProfile.Z : 420f;
            PrincipledProfile = value == CharacterSurfaceKind.Standard
                ? default
                : new Vector4(weight, thickness, film, -mode);
            Version++;
        }
    }

    /// <summary>Gets or sets the blend weight in [0, 1] for the active principled/character response.</summary>
    public float PrincipledWeight
    {
        get => PrincipledProfile.W < 0f ? Math.Clamp(PrincipledProfile.X, 0f, 1f) : 0f;
        set
        {
            if (PrincipledProfile.W < 0f)
            {
                float w = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
                PrincipledProfile = new Vector4(w, PrincipledProfile.Y, PrincipledProfile.Z, PrincipledProfile.W);
                Version++;
            }
        }
    }

    /// <summary>Gets or sets the optical thickness in metres for transmission and skin subsurface attenuation.</summary>
    public float PrincipledThickness
    {
        get => PrincipledProfile.W < 0f ? MathF.Max(0f, PrincipledProfile.Y) : 1f;
        set
        {
            if (PrincipledProfile.W < 0f)
            {
                float t = float.IsFinite(value) ? MathF.Max(0f, value) : 1f;
                PrincipledProfile = new Vector4(PrincipledProfile.X, t, PrincipledProfile.Z, PrincipledProfile.W);
                Version++;
            }
        }
    }

    /// <summary>Gets or sets the thin-film thickness in nanometres for iridescence, in [0, 2000].</summary>
    public float PrincipledFilmNm
    {
        get => PrincipledProfile.W < 0f ? Math.Clamp(PrincipledProfile.Z, 0f, 2000f) : 420f;
        set
        {
            if (PrincipledProfile.W < 0f)
            {
                float nm = float.IsFinite(value) ? Math.Clamp(value, 0f, 2000f) : 420f;
                PrincipledProfile = new Vector4(PrincipledProfile.X, PrincipledProfile.Y, nm, PrincipledProfile.W);
                Version++;
            }
        }
    }

    /// <summary>Gets or sets the physical skin diffusion profile and dual-lobe specular settings (live-editable, zero-alloc).</summary>
    public SkinDiffusionProfile SkinProfile
    {
        get => _skinProfile;
        set
        {
            _skinProfile = value.Sanitized();
            Version++;
        }
    }

    /// <summary>Gets or sets the anatomical eye and cornea optics settings (live-editable, zero-alloc).</summary>
    public EyeOpticsProfile EyeOptics
    {
        get => _eyeOptics;
        set
        {
            _eyeOptics = value.Sanitized();
            Version++;
        }
    }

    /// <summary>Gets or sets the hair/fur fiber scattering and self-shadowing settings (live-editable, zero-alloc).</summary>
    public HairFiberProfile HairFiber
    {
        get => _hairFiber;
        set
        {
            _hairFiber = value.Sanitized();
            Version++;
        }
    }

    /// <summary>Gets or sets the live layered physical response for <see cref="CharacterSurfaceKind.Layered"/>.</summary>
    public PhysicalMaterialProfile PhysicalProfile
    {
        get => _physicalProfile;
        set
        {
            _physicalProfile = value.Sanitized();
            Version++;
        }
    }

    /// <summary>Gets or sets the woven fabric sheen and wrap settings (live-editable, zero-alloc).</summary>
    public FabricMaterialProfile FabricProfile
    {
        get => _fabricProfile;
        set
        {
            _fabricProfile = value.Sanitized();
            Version++;
        }
    }

    /// <summary>Gets or sets the per-material character lighting controls (rim, backlight, indirect scale, shadow tint).</summary>
    public CharacterLightControls CharacterLightControls
    {
        get => _characterLightControls;
        set
        {
            _characterLightControls = value.Sanitized();
            Version++;
        }
    }

    /// <summary>Builds an immutable transport-facing descriptor for GI and Reference consumers without allocating.</summary>
    public CharacterSurfaceTransportDescriptor BuildTransportDescriptor() =>
        CharacterSurfaceTransportDescriptor.FromInstance(this);

    /// <summary>Gets or sets the exposure of <see cref="MaterialToonLighting.Unlit"/>; 1 outputs the authored colors.</summary>
    public float ToonUnlitExposure
    {
        get => _toonUnlitExposure;
        set
        {
            _toonUnlitExposure = float.IsFinite(value) ? Math.Clamp(value, 0f, 16f) : 1f;
            Version++;
        }
    }

    /// <summary>Gets or sets how much view-keyed shade banding <see cref="MaterialToonLighting.Unlit"/> applies, in [0, 1].</summary>
    public float ToonUnlitShade
    {
        get => _toonUnlitShade;
        set
        {
            _toonUnlitShade = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
            Version++;
        }
    }

    /// <summary>Gets or sets whether cast shadows are quantized.</summary>
    public bool ThresholdShadows
    {
        get => (_drawFlags & (uint)MaterialDrawFlags.ThresholdShadows) != 0;
        set => SetDrawFlag(MaterialDrawFlags.ThresholdShadows, value);
    }

    /// <summary>Gets or sets whether local lights use the stepped toon model.</summary>
    public bool ToonLocalLights
    {
        get => (_drawFlags & (uint)MaterialDrawFlags.ToonLocalLights) != 0;
        set => SetDrawFlag(MaterialDrawFlags.ToonLocalLights, value);
    }

    /// <summary>Gets or sets whether ambient lighting uses only its constant term.</summary>
    public bool FlatAmbient
    {
        get => (_drawFlags & (uint)MaterialDrawFlags.FlatAmbient) != 0;
        set => SetDrawFlag(MaterialDrawFlags.FlatAmbient, value);
    }

    /// <summary>Gets or sets whether screen-space outlines are disabled for this material.</summary>
    public bool DisableScreenSpaceOutline
    {
        get => (_drawFlags & (uint)MaterialDrawFlags.DisableScreenSpaceOutline) != 0;
        set => SetDrawFlag(MaterialDrawFlags.DisableScreenSpaceOutline, value);
    }

    /// <summary>Gets or sets the dedicated hair highlight color, independent of the rim color.</summary>
    public Vector3 HairSpecColor { get; set; } = new(1.0f, 0.92f, 0.76f);

    /// <summary>Gets or sets outline ink color; null uses a quarter of the shade color.</summary>
    public Vector3? OutlineColor { get; set; }

    /// <summary>Gets or sets how much scene lighting modulates the outline ink.</summary>
    public float OutlineLightingMix { get; set; }

    /// <summary>
    /// Gets or sets the minimum on-screen width of the inverted-hull outline in render-target pixels, clamped to [0, 16].
    /// Zero, the default, keeps the world-space width only. It never adds an outline where
    /// <see cref="OutlineWidth"/> or the vertex outline scale is zero, so eyes and other edge-free parts stay clean.
    /// </summary>
    public float OutlineMinPixelWidth
    {
        get => _outlineMinPixelWidth;
        set
        {
            float next = float.IsFinite(value) ? Math.Clamp(value, 0f, 16f) : 0f;
            if (next == _outlineMinPixelWidth)
            {
                return;
            }

            _outlineMinPixelWidth = next;
            Version++;
        }
    }

    /// <summary>
    /// Gets or sets whether screen-space ambient occlusion affects this material.
    /// </summary>
    public bool ReceiveSsao
    {
        get => (_drawFlags & (uint)MaterialDrawFlags.DisableSsao) == 0;
        set => SetDrawFlag(MaterialDrawFlags.DisableSsao, !value);
    }

    /// <summary>
    /// Gets or sets whether the stylized anisotropic hair ring is enabled.
    /// </summary>
    public bool HairAnisotropicHighlight
    {
        get => (_drawFlags & (uint)MaterialDrawFlags.HairAnisotropicHighlight) != 0;
        set => SetDrawFlag(MaterialDrawFlags.HairAnisotropicHighlight, value);
    }

    /// <summary>Gets or sets whether this material casts screen-space shadows on anime faces.</summary>
    public bool CastsHairShadow
    {
        get => (_drawFlags & (uint)MaterialDrawFlags.HairShadowCaster) != 0;
        set => SetDrawFlag(MaterialDrawFlags.HairShadowCaster, value);
    }

    /// <summary>Gets or sets whether this material receives screen-space hair shadows.</summary>
    public bool ReceivesHairShadow
    {
        get => (_drawFlags & (uint)MaterialDrawFlags.ReceiveHairShadow) != 0;
        set => SetDrawFlag(MaterialDrawFlags.ReceiveHairShadow, value);
    }

    /// <summary>Light-direction hair-shadow offset in metres.</summary>
    public float HairShadowOffset { get; set; } = 0.02f;

    /// <summary>Maximum separation between a face and the hair casting its shadow, in metres.</summary>
    public float MaxHairShadowDistance { get; set; } = 0.15f;

    /// <summary>Proportion of the face's lit color replaced by the shade color under hair.</summary>
    public float HairShadowStrength { get; set; } = 1f;

    /// <summary>Overlay opacity of eyes visible through front hair, independent of the base color opacity.</summary>
    public float ThroughHairAlpha { get; set; } = 0.5f;

    /// <summary>Allowed eye-to-opaque-surface depth separation, in metres, when testing the eye overlay.</summary>
    public float EyeOcclusionBias { get; set; } = 0.015f;

    /// <summary>
    /// Gets or sets whether the stylized crisp rim is enabled.
    /// </summary>
    public bool CrispRim
    {
        get => (_drawFlags & (uint)MaterialDrawFlags.CrispRim) != 0;
        set => SetDrawFlag(MaterialDrawFlags.CrispRim, value);
    }

    /// <summary>World-space depth-rim normal offset factor; values at or below zero use 0.025.</summary>
    public float DepthRimWidth
    {
        get => _depthRimWidth;
        set
        {
            _depthRimWidth = value;
            Version++;
        }
    }

    /// <summary>World-space depth-rim discontinuity threshold; values at or below zero use 0.03.</summary>
    public float DepthRimThreshold
    {
        get => _depthRimThreshold;
        set
        {
            _depthRimThreshold = value;
            Version++;
        }
    }

    /// <summary>
    /// Gets or sets the stencil reference used with a stencil-enabled render state.
    /// </summary>
    public byte StencilRef { get; set; }

    /// <summary>Configures opaque hair to mark its visible pixels in the scene depth stencil.</summary>
    /// <param name="stencilRef">The stencil reference and write mask for the hair.</param>
    public void ConfigureHairMask(byte stencilRef = 0x80)
    {
        RenderState = RenderState.WithStencil(RenderStateKey.StencilPresetWrite, writeMask: stencilRef);
        StencilRef = stencilRef;
        Version++;
    }

    /// <summary>Draws eyes or brows over hair in the transparent forward pass only where the hair stencil is present.</summary>
    /// <param name="stencilRef">The stencil value written by the hair.</param>
    /// <param name="throughHairAlpha">Opacity of the eyes visible through hair.</param>
    /// <remarks>Enable the depth pre-pass for occlusion against opaque surfaces other than hair; without it, the stencil mask still limits the overlay.</remarks>
    public void ConfigureEyesThroughHair(byte stencilRef = 0x80, float throughHairAlpha = 0.5f)
    {
        RenderState = RenderStateKey.Create(RenderState.CullMode, RhiBlendMode.AlphaBlend,
            RhiDepthMode.Disabled, colorWrite: RenderState.ColorWriteEnabled,
            topology: RenderState.Topology).WithStencil(RenderStateKey.StencilPresetTest,
                readMask: stencilRef, compare: RhiCompareFunc.Equal);
        StencilRef = stencilRef;
        ThroughHairAlpha = Math.Clamp(throughHairAlpha, 0f, 1f);
        SetDrawFlag(MaterialDrawFlags.EyesThroughHairOverlay, true);
        Version++;
    }

    /// <summary>
    /// Gets or sets the inverted-hull outline extrusion width; zero disables the pass.
    /// </summary>
    public float OutlineWidth
    {
        get => Params.Npr.W;
        set
        {
            if (Params.Npr.W == value)
            {
                return;
            }

            Params.Npr.W = MathF.Max(0.0f, value);
            Version++;
        }
    }

    private void SetDrawFlag(MaterialDrawFlags flag, bool enabled)
    {
        uint next = enabled ? _drawFlags | (uint)flag : _drawFlags & ~(uint)flag;
        if (next == _drawFlags)
        {
            return;
        }

        _drawFlags = next;
        Version++;
    }

    /// <summary>
    /// Initializes a new <see cref="MaterialInstance"/> from the specified template.
    /// </summary>
    /// <param name="template">The parent material template.</param>
    /// <param name="features">Initial material-level feature flags.</param>
    /// <param name="renderState">Initial render state key.</param>
    public MaterialInstance(
        MaterialTemplate template,
        ShaderFeatureFlags features = ShaderFeatureFlags.None,
        RenderStateKey? renderState = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        Template = template;
        Params = template.DefaultParams;
        CustomData = template.DefaultCustomData;
        Features = features & template.SupportedFeatures;
        RenderState = renderState ?? RenderStateKey.Create(
            RhiCullMode.None,
            RhiBlendMode.Opaque,
            RhiDepthMode.ReadWriteLessEqual);
        RecomputePassKeys();
    }

    /// <summary>
    /// Sets a scalar parameter in place without managed allocations.
    /// </summary>
    /// <param name="id">The parameter identifier resolved via <see cref="MaterialTemplate.TryGetParameterId"/>.</param>
    /// <param name="value">The new floating-point value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetScalar(MaterialParamId id, float value)
    {
        if (!id.IsValid)
        {
            return;
        }

        if (id.Kind == MaterialParamKind.Scalar)
        {
            ref byte baseRef = ref Unsafe.As<MaterialGpuParams, byte>(ref Params);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref baseRef, id.ByteOffset), value);
            Version++;
        }
        else if (id.Kind == MaterialParamKind.CustomScalar && (uint)id.Index < 16u)
        {
            ref byte baseRef = ref Unsafe.As<MaterialCustomArray, byte>(ref CustomData);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref baseRef, id.ByteOffset), value);
            _customOverrideMask |= 1u << id.Index;
            Version++;
        }
    }

    /// <summary>
    /// Sets a 4-component color or vector parameter in place without managed allocations.
    /// </summary>
    /// <param name="id">The parameter identifier resolved via <see cref="MaterialTemplate.TryGetParameterId"/>.</param>
    /// <param name="value">The new color or vector value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetColor(MaterialParamId id, Vector4 value)
    {
        if (id.Kind == MaterialParamKind.CustomVector && (uint)id.Index < 4u)
        {
            CustomData[id.Index] = value;
            _customOverrideMask |= 0xFu << (id.Index * 4);
            Version++;
            return;
        }

        if (!id.IsValid || id.Kind != MaterialParamKind.Color)
        {
            return;
        }

        ref byte baseRef = ref Unsafe.As<MaterialGpuParams, byte>(ref Params);
        if (id.Index == 1)
        {
            // Preserve alphaCutoff in W when setting RGB emissive unless caller explicitly targets EmissiveCutoff
            float existingCutoff = Params.EmissiveCutoff.W;
            var merged = new Vector4(value.X, value.Y, value.Z, existingCutoff);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref baseRef, id.ByteOffset), merged);
        }
        else
        {
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref baseRef, id.ByteOffset), value);
        }
        Version++;
    }

    /// <summary>
    /// Binds a texture handle and its bindless descriptor index to the specified material slot without managed allocations.
    /// </summary>
    /// <param name="slot">The target texture slot.</param>
    /// <param name="texture">The RHI texture handle.</param>
    /// <param name="bindlessIndex">The bindless SRV index, or <see cref="uint.MaxValue"/> when unbound.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetTexture(MaterialTextureSlot slot, RhiTextureHandle texture, uint bindlessIndex)
    {
        switch (slot)
        {
            case MaterialTextureSlot.BaseColor:
                BaseColorTexture = texture;
                Params.BaseTex = bindlessIndex;
                break;
            case MaterialTextureSlot.Normal:
                NormalTexture = texture;
                Params.NormalTex = bindlessIndex;
                break;
            case MaterialTextureSlot.Emissive:
                EmissiveTexture = texture;
                Params.EmissiveTex = bindlessIndex;
                break;
            case MaterialTextureSlot.MetalRough:
                MetalRoughTexture = texture;
                Params.MetalRoughTex = bindlessIndex;
                break;
            case MaterialTextureSlot.Ramp:
                RampTexture = texture;
                Params.RampTex = bindlessIndex;
                break;
            case MaterialTextureSlot.Ilm:
                IlmTexture = texture;
                Params.IlmTex = bindlessIndex;
                break;
            case MaterialTextureSlot.SdfFace:
                SdfFaceTexture = texture;
                Params.SdfFaceTex = bindlessIndex;
                break;
            case MaterialTextureSlot.Custom0:
                Custom0Texture = texture;
                Params.CustomTex0 = bindlessIndex;
                break;
        }
        Version++;
    }

    /// <summary>
    /// Enables or disables a material-level shader feature and recomputes cached pass permutation keys.
    /// </summary>
    /// <param name="feature">The feature bit(s) to toggle.</param>
    /// <param name="enabled"><see langword="true"/> to enable the feature; <see langword="false"/> to disable it.</param>
    public void SetFeature(ShaderFeatureFlags feature, bool enabled)
    {
        ShaderFeatureFlags next = enabled
            ? (Features | feature) & Template.SupportedFeatures
            : Features & ~feature;

        if (next == Features)
        {
            return;
        }

        Features = next;
        RecomputePassKeys();
        Version++;
    }

    /// <summary>
    /// Returns the normalized <see cref="ShaderPermutationKey"/> for the requested pass and per-draw feature flags without allocating.
    /// </summary>
    /// <param name="pass">The rendering pass.</param>
    /// <param name="drawFeatures">Additional per-draw features (for example <see cref="ShaderFeatureFlags.Skinned"/>).</param>
    /// <returns>The normalized permutation key.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ShaderPermutationKey GetPermutationKey(ShaderPassId pass, ShaderFeatureFlags drawFeatures = ShaderFeatureFlags.None)
    {
        if (drawFeatures == ShaderFeatureFlags.None)
        {
            return _passKeys[(int)pass];
        }

        return ShaderPermutationKey.Normalize(
            Features | drawFeatures,
            Template.ShadingModel,
            Template.SupportedFeatures,
            pass);
    }

    private void RecomputePassKeys()
    {
        for (int i = 0; i < _passKeys.Length; i++)
        {
            _passKeys[i] = ShaderPermutationKey.Normalize(
                Features,
                Template.ShadingModel,
                Template.SupportedFeatures,
                (ShaderPassId)i);
        }
    }
}
