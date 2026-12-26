using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Materials;

/// <summary>
/// Immutable transport-facing summary of a character or principled surface, shared with GI transport and Reference
/// integrators without coupling them to raster shader internals.
/// </summary>
public readonly record struct CharacterSurfaceTransportDescriptor(
    CharacterSurfaceKind Kind,
    float BlendWeight,
    Vector3 BaseColor,
    float Metallic,
    float PrimaryRoughness,
    float SecondaryRoughness,
    float SecondaryLobeWeight,
    float DielectricF0,
    Vector3 SubsurfaceRadiusMillimeters,
    Vector3 SubsurfaceScatterColor,
    float SubsurfaceStrength,
    float TransmissionStrength,
    float ThicknessMeters,
    float IndirectScale,
    float SelfShadowStrength,
    float CuticleShiftRadians,
    float CorneaIor,
    float IrisDepth,
    float LimbusDarkening)
{
    /// <summary>Layered physical response for transport integrators.</summary>
    public PhysicalMaterialProfile PhysicalProfile { get; init; } = PhysicalMaterialProfile.Default;

    /// <summary>Film thickness in nanometres.</summary>
    public float FilmNm { get; init; } = 420f;

    /// <summary>Builds a transport descriptor from an authored <see cref="AibouMaterial"/>.</summary>
    public static CharacterSurfaceTransportDescriptor FromMaterial(AibouMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        Vector4 baseVec = material.GetVector(MaterialParameterNames.BaseColor, Vector4.One);
        Vector3 baseColor = new(baseVec.X, baseVec.Y, baseVec.Z);
        float metallic = Math.Clamp(material.GetScalar(MaterialParameterNames.Metallic), 0f, 1f);
        float roughness = Math.Clamp(material.GetScalar(MaterialParameterNames.Roughness, 0.8f), 0.04f, 1f);
        int rawMode = (int)MathF.Floor(material.GetScalar(MaterialParameterNames.PrincipledMode));
        CharacterSurfaceKind kind = rawMode is >= 0 and <= 9 or 11
            ? (CharacterSurfaceKind)rawMode
            : CharacterSurfaceKind.Standard;
        float weight = Math.Clamp(material.GetScalar(MaterialParameterNames.PrincipledWeight, 1f), 0f, 1f);
        float thickness = MathF.Max(0f, material.GetScalar(MaterialParameterNames.PrincipledThickness, 1f));
        CharacterLightControls controls = CharacterLightControls.FromMaterial(material);

        return kind switch
        {
            CharacterSurfaceKind.Skin => BuildSkin(baseColor, metallic, roughness, weight, SkinDiffusionProfile.FromMaterial(material), controls),
            CharacterSurfaceKind.EyeCornea => BuildEye(baseColor, metallic, roughness, weight, EyeOpticsProfile.FromMaterial(material), controls),
            CharacterSurfaceKind.HairFiber => BuildHair(baseColor, metallic, roughness, weight, HairFiberProfile.FromMaterial(material), controls),
            CharacterSurfaceKind.Fabric => BuildFabric(baseColor, metallic, roughness, weight, FabricMaterialProfile.FromMaterial(material), controls),
            _ => new CharacterSurfaceTransportDescriptor(
                Kind: kind,
                BlendWeight: kind == CharacterSurfaceKind.Standard ? 0f : weight,
                BaseColor: baseColor,
                Metallic: metallic,
                PrimaryRoughness: roughness,
                SecondaryRoughness: roughness,
                SecondaryLobeWeight: 0f,
                DielectricF0: 0.04f,
                SubsurfaceRadiusMillimeters: Vector3.Zero,
                SubsurfaceScatterColor: Vector3.Zero,
                SubsurfaceStrength: 0f,
                TransmissionStrength: kind == CharacterSurfaceKind.ThinTransmission ? 1f : 0f,
                ThicknessMeters: thickness,
                IndirectScale: controls.IndirectScale,
                SelfShadowStrength: 0f,
                CuticleShiftRadians: 0f,
                CorneaIor: 1.5f,
                IrisDepth: 0f,
                LimbusDarkening: 0f)
            {
                PhysicalProfile = PhysicalMaterialProfile.FromMaterial(material),
                FilmNm = material.GetScalar(MaterialParameterNames.PrincipledFilmNm, 420f)
            }
        };
    }

    /// <summary>Builds a transport descriptor from a live <see cref="MaterialInstance"/> without allocating.</summary>
    public static CharacterSurfaceTransportDescriptor FromInstance(MaterialInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        Vector3 baseColor = new(instance.Params.BaseColor.X, instance.Params.BaseColor.Y, instance.Params.BaseColor.Z);
        float metallic = Math.Clamp(instance.Params.Surface.X, 0f, 1f);
        float roughness = Math.Clamp(instance.Params.Surface.Y, 0.04f, 1f);
        CharacterSurfaceKind kind = instance.PrincipledMode;
        float weight = instance.PrincipledWeight;
        CharacterLightControls controls = instance.CharacterLightControls.Sanitized();

        return kind switch
        {
            CharacterSurfaceKind.Skin => BuildSkin(baseColor, metallic, roughness, weight, instance.SkinProfile.Sanitized(), controls),
            CharacterSurfaceKind.EyeCornea => BuildEye(baseColor, metallic, roughness, weight, instance.EyeOptics.Sanitized(), controls),
            CharacterSurfaceKind.HairFiber => BuildHair(baseColor, metallic, roughness, weight, instance.HairFiber.Sanitized(), controls),
            CharacterSurfaceKind.Fabric => BuildFabric(baseColor, metallic, roughness, weight, instance.FabricProfile.Sanitized(), controls),
            _ => new CharacterSurfaceTransportDescriptor(
                Kind: kind,
                BlendWeight: kind == CharacterSurfaceKind.Standard ? 0f : weight,
                BaseColor: baseColor,
                Metallic: metallic,
                PrimaryRoughness: roughness,
                SecondaryRoughness: roughness,
                SecondaryLobeWeight: 0f,
                DielectricF0: 0.04f,
                SubsurfaceRadiusMillimeters: Vector3.Zero,
                SubsurfaceScatterColor: Vector3.Zero,
                SubsurfaceStrength: 0f,
                TransmissionStrength: kind == CharacterSurfaceKind.ThinTransmission ? 1f : 0f,
                ThicknessMeters: instance.PrincipledThickness,
                IndirectScale: controls.IndirectScale,
                SelfShadowStrength: 0f,
                CuticleShiftRadians: 0f,
                CorneaIor: 1.5f,
                IrisDepth: 0f,
                LimbusDarkening: 0f)
            {
                PhysicalProfile = instance.PhysicalProfile,
                FilmNm = instance.PrincipledFilmNm
            }
        };
    }

    private static CharacterSurfaceTransportDescriptor BuildSkin(
        Vector3 baseColor, float metallic, float roughness, float weight, SkinDiffusionProfile skin, CharacterLightControls controls) =>
        new(
            Kind: CharacterSurfaceKind.Skin,
            BlendWeight: weight,
            BaseColor: baseColor,
            Metallic: metallic,
            PrimaryRoughness: roughness,
            SecondaryRoughness: skin.DualLobeRoughness,
            SecondaryLobeWeight: skin.DualLobeWeight,
            DielectricF0: 0.028f,
            SubsurfaceRadiusMillimeters: skin.DiffusionRadiusMillimeters,
            SubsurfaceScatterColor: skin.ScatterColor,
            SubsurfaceStrength: skin.ScatterStrength,
            TransmissionStrength: skin.Transmission,
            ThicknessMeters: skin.ThicknessMeters,
            IndirectScale: controls.IndirectScale,
            SelfShadowStrength: 0f,
            CuticleShiftRadians: 0f,
            CorneaIor: 1.4f,
            IrisDepth: 0f,
            LimbusDarkening: 0f);

    private static CharacterSurfaceTransportDescriptor BuildEye(
        Vector3 baseColor, float metallic, float roughness, float weight, EyeOpticsProfile eye, CharacterLightControls controls)
    {
        float f0Sqrt = (eye.CorneaIor - 1f) / (eye.CorneaIor + 1f);
        return new CharacterSurfaceTransportDescriptor(
            Kind: CharacterSurfaceKind.EyeCornea,
            BlendWeight: weight,
            BaseColor: baseColor,
            Metallic: metallic,
            PrimaryRoughness: eye.CorneaRoughness,
            SecondaryRoughness: roughness,
            SecondaryLobeWeight: 0f,
            DielectricF0: f0Sqrt * f0Sqrt,
            SubsurfaceRadiusMillimeters: Vector3.Zero,
            SubsurfaceScatterColor: eye.IrisColor,
            SubsurfaceStrength: eye.CausticsStrength,
            TransmissionStrength: 0f,
            ThicknessMeters: 0f,
            IndirectScale: controls.IndirectScale,
            SelfShadowStrength: 0f,
            CuticleShiftRadians: 0f,
            CorneaIor: eye.CorneaIor,
            IrisDepth: eye.IrisDepth,
            LimbusDarkening: eye.LimbusDarkening);
    }

    private static CharacterSurfaceTransportDescriptor BuildHair(
        Vector3 baseColor, float metallic, float roughness, float weight, HairFiberProfile hair, CharacterLightControls controls) =>
        new(
            Kind: CharacterSurfaceKind.HairFiber,
            BlendWeight: weight,
            BaseColor: baseColor,
            Metallic: metallic,
            PrimaryRoughness: hair.LongitudinalRoughness,
            SecondaryRoughness: hair.AzimuthalRoughness,
            SecondaryLobeWeight: 0.5f,
            DielectricF0: 0.0465f,
            SubsurfaceRadiusMillimeters: Vector3.Zero,
            SubsurfaceScatterColor: hair.SecondaryTint,
            SubsurfaceStrength: 1f,
            TransmissionStrength: hair.Transmission,
            ThicknessMeters: 0f,
            IndirectScale: controls.IndirectScale,
            SelfShadowStrength: hair.SelfShadowStrength,
            CuticleShiftRadians: hair.CuticleShiftRadians,
            CorneaIor: 1.55f,
            IrisDepth: 0f,
            LimbusDarkening: 0f);

    private static CharacterSurfaceTransportDescriptor BuildFabric(
        Vector3 baseColor, float metallic, float roughness, float weight, FabricMaterialProfile fabric, CharacterLightControls controls) =>
        new(
            Kind: CharacterSurfaceKind.Fabric,
            BlendWeight: weight,
            BaseColor: baseColor,
            Metallic: metallic,
            PrimaryRoughness: roughness,
            SecondaryRoughness: fabric.SheenRoughness,
            SecondaryLobeWeight: 1f,
            DielectricF0: 0.04f,
            SubsurfaceRadiusMillimeters: Vector3.Zero,
            SubsurfaceScatterColor: fabric.SheenColor,
            SubsurfaceStrength: fabric.SubsurfaceWrap,
            TransmissionStrength: fabric.Transmission,
            ThicknessMeters: 0f,
            IndirectScale: controls.IndirectScale,
            SelfShadowStrength: 0f,
            CuticleShiftRadians: 0f,
            CorneaIor: 1.5f,
            IrisDepth: 0f,
            LimbusDarkening: 0f);
}
