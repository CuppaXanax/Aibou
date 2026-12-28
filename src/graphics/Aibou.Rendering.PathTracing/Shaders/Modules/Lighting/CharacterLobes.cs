using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.PrincipledLobes;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>
/// Pure per-surface lighting responses for stylized characters, published as the
/// <c>Hlsl/Aibou/Lighting/CharacterLobes.hlsli</c> and <c>Wgsl/Aibou/Lighting/CharacterLobes.wgsli</c> includes.
/// </summary>
/// <remarks>
/// Inputs are shading-space directions; normal, view, light, and hair tangent should be unit length. These routines
/// read no renderer state and share their arithmetic between CPU callers and generated GPU shaders.
/// </remarks>
[ShaderModule("Aibou/Lighting/CharacterLobes")]
internal static partial class CharacterLobes
{
    /// <summary>Evaluates a wrapped diffuse and back-scatter response for skin.</summary>
    /// <param name="normal">The unit surface normal.</param>
    /// <param name="viewDir">The unit direction toward the viewer.</param>
    /// <param name="lightDir">The unit direction toward the light.</param>
    /// <param name="albedo">The diffuse skin color.</param>
    /// <param name="scatterColor">The color of light scattered through the skin.</param>
    /// <param name="wrap">The terminator wrap amount in [0, 1].</param>
    /// <param name="scatterStrength">The back-scatter scale in [0, 1].</param>
    /// <param name="shadow">The light visibility in [0, 1].</param>
    /// <returns>The skin response before multiplication by incident light radiance.</returns>
    internal static Float3 SkinResponse(
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        Float3 albedo,
        Float3 scatterColor,
        float wrap,
        float scatterStrength,
        float shadow)
    {
        float nDotL = Dot(normal, lightDir);
        float wrappedDiffuse = Saturate((nDotL + Saturate(wrap)) / (1.0f + Saturate(wrap)));
        float backScatter = Pow(Saturate(Dot(viewDir, -lightDir)), 4.0f)
            * Saturate(-nDotL / (1.0f + Saturate(wrap)))
            * Saturate(scatterStrength);
        return (albedo * wrappedDiffuse + scatterColor * backScatter) * Saturate(shadow);
    }

    /// <summary>Evaluates diffuse iris lighting and a roughness-controlled corneal highlight.</summary>
    /// <param name="normal">The unit eye-surface normal.</param>
    /// <param name="viewDir">The unit direction toward the viewer.</param>
    /// <param name="lightDir">The unit direction toward the light.</param>
    /// <param name="irisColor">The iris or sclera diffuse color.</param>
    /// <param name="corneaColor">The corneal reflection color.</param>
    /// <param name="roughness">The corneal roughness in [0, 1].</param>
    /// <returns>The eye response before multiplication by incident light radiance.</returns>
    internal static Float3 EyeResponse(
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        Float3 irisColor,
        Float3 corneaColor,
        float roughness)
    {
        Float3 halfSum = viewDir + lightDir;
        Float3 halfVector = Dot(halfSum, halfSum) > 1e-8f ? Normalize(halfSum) : normal;
        float nDotL = Saturate(Dot(normal, lightDir));
        float exponent = Lerp(128.0f, 12.0f, Saturate(roughness) * Saturate(roughness));
        float cornea = Pow(Saturate(Dot(normal, halfVector)), exponent) * nDotL;
        return irisColor * nDotL + corneaColor * cornea;
    }

    /// <summary>Evaluates diffuse hair lighting and two offset, anisotropic strand highlights.</summary>
    /// <param name="normal">The unit hair-surface normal.</param>
    /// <param name="tangent">The unit direction along the hair strands.</param>
    /// <param name="viewDir">The unit direction toward the viewer.</param>
    /// <param name="lightDir">The unit direction toward the light.</param>
    /// <param name="baseColor">The diffuse hair color.</param>
    /// <param name="specularColor">The strand highlight color.</param>
    /// <param name="roughness">The strand roughness in [0, 1].</param>
    /// <returns>The hair response before multiplication by incident light radiance.</returns>
    internal static Float3 HairResponse(
        Float3 normal,
        Float3 tangent,
        Float3 viewDir,
        Float3 lightDir,
        Float3 baseColor,
        Float3 specularColor,
        float roughness)
    {
        Float3 halfSum = viewDir + lightDir;
        Float3 halfVector = Dot(halfSum, halfSum) > 1e-8f ? Normalize(halfSum) : normal;
        float nDotL = Saturate(Dot(normal, lightDir));
        float strandAlignment = Dot(tangent, halfVector);
        float sharpness = Lerp(48.0f, 8.0f, Saturate(roughness));
        float primary = Pow(Saturate(1.0f - Abs(strandAlignment - 0.22f)), sharpness);
        float secondary = Pow(Saturate(1.0f - Abs(strandAlignment + 0.38f)), sharpness * 0.45f);
        return (baseColor + specularColor * (primary + secondary)) * nDotL;
    }

    /// <summary>Maps a light-facing cosine into a soft, two-color stylized lighting ramp.</summary>
    /// <param name="nDotL">The cosine between the unit normal and light direction.</param>
    /// <param name="threshold">The center of the transition in cosine space.</param>
    /// <param name="softness">The transition half-width; values at or below zero become a crisp step.</param>
    /// <param name="shadowColor">The color on the shadow side of the ramp.</param>
    /// <param name="lightColor">The color on the lit side of the ramp.</param>
    /// <returns>The interpolated ramp color.</returns>
    internal static Float3 StylizedRamp(
        float nDotL,
        float threshold,
        float softness,
        Float3 shadowColor,
        Float3 lightColor)
    {
        float halfWidth = Max(softness, 1e-4f);
        float lit = Smoothstep(threshold - halfWidth, threshold + halfWidth, nDotL);
        return Lerp(shadowColor, lightColor, lit);
    }

    /// <summary>Returns a soft silhouette weight for an outline drawn around a surface.</summary>
    /// <param name="normal">The unit surface normal.</param>
    /// <param name="viewDir">The unit direction toward the viewer.</param>
    /// <param name="threshold">The maximum absolute normal/view cosine that receives an outline.</param>
    /// <param name="softness">The silhouette transition half-width.</param>
    /// <returns>One at a grazing silhouette and zero on a face-on surface.</returns>
    internal static float OutlineCoverage(Float3 normal, Float3 viewDir, float threshold, float softness)
    {
        float halfWidth = Max(softness, 1e-4f);
        float facing = Abs(Dot(normal, viewDir));
        return 1.0f - Smoothstep(threshold - halfWidth, threshold + halfWidth, facing);
    }

    private static float SkinGgxSpecular(float nDotV, float nDotL, float nDotH, float vDotH, float roughness, float f0)
    {
        float r = Clamp(roughness, 0.04f, 1.0f);
        float alpha = r * r;
        float a2 = alpha * alpha;
        float denom = nDotH * nDotH * (a2 - 1.0f) + 1.0f;
        float d = a2 / (3.14159265f * denom * denom + 1e-6f);
        float gv = (2.0f * nDotV) / (nDotV + Sqrt(a2 + (1.0f - a2) * nDotV * nDotV) + 1e-6f);
        float gl = (2.0f * nDotL) / (nDotL + Sqrt(a2 + (1.0f - a2) * nDotL * nDotL) + 1e-6f);
        float fresnel = f0 + (1.0f - f0) * Pow(1.0f - vDotH, 5.0f);
        return d * gv * gl * fresnel / Max(4.0f * nDotV * nDotL, 1e-5f);
    }

    /// <summary>
    /// Evaluates physical skin with a 3-channel RGB diffusion profile, dual-lobe dielectric GGX specular, and
    /// Beer-Lambert back-lit transmission.
    /// </summary>
    internal static Float3 SkinDiffusionDualLobeResponse(
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        Float3 albedo,
        Float3 scatterColor,
        Float3 diffusionRadiusMm,
        float scatterStrength,
        float falloff,
        float primaryRoughness,
        float dualLobeRoughness,
        float dualLobeWeight,
        float transmission,
        float thickness,
        float backlightBoost)
    {
        float invPi = 0.318309886f;
        float nDotL = Dot(normal, lightDir);
        float nDotV = Max(Dot(normal, viewDir), 0.001f);
        Float3 safeRadius = Max(diffusionRadiusMm, new Float3(0.05f));
        float rWrap = Saturate(safeRadius.x * 0.14f);
        float gWrap = Saturate(safeRadius.y * 0.14f);
        float bWrap = Saturate(safeRadius.z * 0.14f);
        float expPower = Max(falloff, 0.25f) * 0.65f + 0.35f;

        Float3 wrapped = new Float3(
            Pow(Saturate((nDotL + rWrap) / (1.0f + rWrap)), expPower) / (1.0f + rWrap),
            Pow(Saturate((nDotL + gWrap) / (1.0f + gWrap)), expPower) / (1.0f + gWrap),
            Pow(Saturate((nDotL + bWrap) / (1.0f + bWrap)), expPower) / (1.0f + bWrap));
        float lambert = Saturate(nDotL);
        float sssBlend = Saturate(scatterStrength * 0.65f);
        Float3 diffusionTerm = Lerp(new Float3(lambert), wrapped, sssBlend);

        // Warm subsurface terminator ring where longer red radius bleeds past the geometric shadow line.
        float terminatorBand = Saturate(1.0f - Abs(nDotL) * 2.2f);
        Float3 redBleed = Max(wrapped - new Float3(lambert), new Float3(0.0f));
        Float3 diffuse = albedo * (diffusionTerm + scatterColor * redBleed * (terminatorBand * Max(scatterStrength, 0.0f) * 0.45f)) * invPi;

        Float3 specular = new Float3(0.0f);
        if (nDotL > 0.0f)
        {
            Float3 halfSum = viewDir + lightDir;
            Float3 h = Dot(halfSum, halfSum) > 1e-8f ? Normalize(halfSum) : normal;
            float nDotH = Saturate(Dot(normal, h));
            float vDotH = Saturate(Dot(viewDir, h));
            float w2 = Saturate(dualLobeWeight);
            float f0Skin = 0.028f;
            float spec1 = SkinGgxSpecular(nDotV, nDotL, nDotH, vDotH, primaryRoughness, f0Skin);
            float spec2 = SkinGgxSpecular(nDotV, nDotL, nDotH, vDotH, dualLobeRoughness, f0Skin);
            float specCombined = ((1.0f - w2) * spec1 + w2 * spec2) * nDotL;
            specular = new Float3(specCombined);
            float fresnelVis = f0Skin + (1.0f - f0Skin) * Pow(1.0f - vDotH, 5.0f);
            diffuse *= (1.0f - fresnelVis);
        }

        // Back-lit Beer-Lambert transmission through thin cartilage (ears, nostrils, eyelids).
        float backDot = Saturate(Dot(viewDir, -lightDir));
        float backLobe = Pow(backDot, 4.0f) * Saturate(-nDotL * 0.5f + 0.5f);
        float safeThickness = Max(thickness, 0.001f);
        Float3 transmittance = Exp(new Float3(
            -safeThickness * 35.0f / safeRadius.x,
            -safeThickness * 35.0f / safeRadius.y,
            -safeThickness * 35.0f / safeRadius.z));
        Float3 backTrans = scatterColor * transmittance * (backLobe * Max(transmission, 0.0f) * (1.0f + Max(backlightBoost, 0.0f)) * invPi);

        return Max(diffuse + specular + backTrans, new Float3(0.0f));
    }

    /// <summary>
    /// Evaluates anatomical eye optics: Snell-refracted recessed iris, limbus darkening, internal corneal caustics,
    /// and wet corneal GGX specular.
    /// </summary>
    internal static Float3 EyeCorneaResponse(
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        Float3 baseColor,
        Float3 irisColor,
        float corneaIor,
        float irisDepth,
        float limbusDarkening,
        float corneaRoughness,
        float causticsStrength)
    {
        float invPi = 0.318309886f;
        float ior = Clamp(corneaIor, 1.0f, 2.0f);
        float f0Sqrt = (ior - 1.0f) / (ior + 1.0f);
        float f0 = f0Sqrt * f0Sqrt;
        float nDotV = Max(Dot(normal, viewDir), 0.001f);
        float nDotL = Dot(normal, lightDir);

        // Refract view and light vectors through the cornea to evaluate the recessed iris plane.
        float eta = 1.0f / ior;
        Float3 viewTangent = viewDir - normal * nDotV;
        Float3 irisNormal = Normalize(normal - viewTangent * (eta * Saturate(irisDepth) * 0.65f));
        float irisNDotL = Saturate(Dot(irisNormal, lightDir));

        // Limbus darkening around the iris perimeter increases at oblique view angles.
        float limbus = 1.0f - Saturate(limbusDarkening) * Pow(1.0f - nDotV, 2.5f);

        // Internal corneal caustic concentrates light on the opposite iris crescent under side lighting.
        Float3 causticDir = Normalize(-normal + lightDir * 0.65f);
        float caustic = Pow(Saturate(Dot(causticDir, viewDir)), 6.0f)
            * Max(causticsStrength, 0.0f)
            * (1.0f - Saturate(nDotL) * 0.4f)
            * Saturate(nDotL + 0.35f);

        Float3 irisAlbedo = Lerp(baseColor, irisColor, 0.65f);
        Float3 specular = new Float3(0.0f);
        float fresnel = f0 + (1.0f - f0) * Pow(1.0f - nDotV, 5.0f);
        if (nDotL > 0.0f)
        {
            Float3 halfSum = viewDir + lightDir;
            Float3 h = Dot(halfSum, halfSum) > 1e-8f ? Normalize(halfSum) : normal;
            float nDotH = Saturate(Dot(normal, h));
            float vDotH = Saturate(Dot(viewDir, h));
            fresnel = f0 + (1.0f - f0) * Pow(1.0f - vDotH, 5.0f);
            float spec = SkinGgxSpecular(nDotV, nDotL, nDotH, vDotH, Clamp(corneaRoughness, 0.02f, 0.5f), f0) * nDotL;
            specular = new Float3(spec);
        }

        Float3 irisDiffuse = irisAlbedo * ((1.0f - fresnel) * limbus * (irisNDotL + caustic) * invPi);
        return Max(irisDiffuse + specular, new Float3(0.0f));
    }

    /// <summary>
    /// Evaluates Marschner-inspired cylindrical hair fiber scattering (R, TT, TRT) with cuticle tilt, backlit
    /// transmission, and dual-scattering clump self-shadowing.
    /// </summary>
    internal static Float3 HairFiberResponse(
        Float3 normal,
        Float3 tangent,
        Float3 viewDir,
        Float3 lightDir,
        Float3 baseColor,
        Float3 secondaryTint,
        float cuticleShift,
        float transmission,
        float selfShadowStrength,
        float longitudinalRoughness,
        float azimuthalRoughness,
        float backlightBoost)
    {
        float invPi = 0.318309886f;
        float sinThetaI = Clamp(Dot(lightDir, tangent), -0.999f, 0.999f);
        float sinThetaO = Clamp(Dot(viewDir, tangent), -0.999f, 0.999f);
        float cosThetaI = Sqrt(Max(1.0f - sinThetaI * sinThetaI, 1e-4f));
        float cosThetaO = Sqrt(Max(1.0f - sinThetaO * sinThetaO, 1e-4f));
        float sinThetaH = (sinThetaI + sinThetaO) * 0.5f;

        Float3 lPerp = lightDir - tangent * sinThetaI;
        Float3 vPerp = viewDir - tangent * sinThetaO;
        float lPerpLen = Max(Sqrt(Dot(lPerp, lPerp)), 1e-4f);
        float vPerpLen = Max(Sqrt(Dot(vPerp, vPerp)), 1e-4f);
        float cosPhi = Clamp(Dot(lPerp / lPerpLen, vPerp / vPerpLen), -1.0f, 1.0f);

        float betaL = Clamp(longitudinalRoughness, 0.04f, 1.0f);
        float betaA = Clamp(azimuthalRoughness, 0.04f, 1.0f);
        float shift = Clamp(cuticleShift, -0.35f, 0.35f);

        // Longitudinal Gaussian lobes M_R, M_TT, M_TRT.
        float rDiff = sinThetaH - shift;
        float ttDiff = sinThetaH + shift * 0.5f;
        float trtDiff = sinThetaH + shift * 1.5f;
        float invVarR = 0.5f / Max(betaL * betaL, 0.002f);
        float mR = Exp(-rDiff * rDiff * invVarR) / (Sqrt(2.0f * 3.14159265f) * betaL);
        float mTt = Exp(-ttDiff * ttDiff * (invVarR * 1.4f)) / (Sqrt(2.0f * 3.14159265f) * betaL * 0.85f);
        float mTrt = Exp(-trtDiff * trtDiff * (invVarR * 0.35f)) / (Sqrt(2.0f * 3.14159265f) * betaL * 1.7f);

        // Azimuthal distributions N_R, N_TT, N_TRT.
        float nR = Sqrt(Max((1.0f + cosPhi) * 0.5f, 0.0f));
        float backAlign = Saturate((-cosPhi - 0.1f) / 0.9f);
        float nTt = Pow(backAlign, Lerp(6.0f, 1.5f, betaA));
        float nTrt = Lerp(0.35f, 1.0f, nR);

        // Fresnel at cylindrical longitudinal half-difference angle (hair cuticle IOR ~1.55 -> F0 ~0.0465).
        float cosThetaD = Sqrt(Max((1.0f + cosThetaI * cosThetaO + sinThetaI * sinThetaO) * 0.5f, 0.0f));
        float fresnel = 0.0465f + (1.0f - 0.0465f) * Pow(1.0f - cosThetaD, 5.0f);

        float nDotL = Dot(normal, lightDir);
        float frontFacing = Saturate(nDotL * 0.75f + 0.25f);
        float selfShadow = Lerp(1.0f, Saturate(nDotL * 0.65f + 0.35f), Saturate(selfShadowStrength));

        // R (primary cuticle reflection), TT (forward backlit transmission), TRT (colored secondary reflection).
        Float3 lobeR = new Float3(fresnel * mR * nR * 0.28f * frontFacing * selfShadow);
        Float3 ttTint = Sqrt(Max(baseColor, new Float3(0.01f)));
        Float3 lobeTt = ttTint * ((1.0f - fresnel) * mTt * nTt * Max(transmission, 0.0f) * (1.0f + Max(backlightBoost, 0.0f)) * 0.45f);
        Float3 lobeTrt = baseColor * secondaryTint * ((1.0f - fresnel) * mTrt * nTrt * 0.30f * frontFacing * selfShadow);

        // Multiple-scattering diffuse bed (dual-scattering approximation) to keep hair readable under soft lights.
        Float3 multiScatter = baseColor * (Saturate(nDotL * 0.5f + 0.5f) * cosThetaI * cosThetaO * selfShadow * invPi * 0.55f);

        return Max(lobeR + lobeTt + lobeTrt + multiScatter, new Float3(0.0f));
    }

    /// <summary>
    /// Evaluates woven fabric with Charlie grazing sheen, energy-conserving wrapped diffuse, and thin-cloth transmission.
    /// </summary>
    internal static Float3 FabricResponse(
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        Float3 baseColor,
        Float3 sheenColor,
        float roughness,
        float sheenRoughness,
        float subsurfaceWrap,
        float transmission,
        float backlightBoost)
    {
        float invPi = 0.318309886f;
        float nDotL = Dot(normal, lightDir);
        float nDotV = Max(Dot(normal, viewDir), 0.001f);
        float wrap = Saturate(subsurfaceWrap);
        float wrappedDiff = Saturate((nDotL + wrap) / (1.0f + wrap)) / (1.0f + wrap);

        Float3 sheen = EvaluateFabric(normal, viewDir, lightDir, sheenColor, 1.0f, Clamp(sheenRoughness, 0.1f, 1.0f));
        float sheenScale = Max(Max(sheenColor.x, sheenColor.y), sheenColor.z) * Pow(1.0f - nDotV, 3.0f) * 0.35f;
        Float3 diffuse = baseColor * (Max(1.0f - sheenScale, 0.25f) * wrappedDiff * invPi);

        float backLobe = Pow(Saturate(Dot(viewDir, -lightDir)), 3.0f) * Saturate(-nDotL * 0.5f + 0.5f);
        Float3 backTrans = baseColor * (backLobe * Max(transmission, 0.0f) * (1.0f + Max(backlightBoost, 0.0f)) * invPi);

        return Max(diffuse + sheen + backTrans, new Float3(0.0f));
    }

    /// <summary>
    /// Evaluates art-directed character rim boost and optional shadow tinting from packed object controls.
    /// </summary>
    internal static Float3 EvaluateCharacterLightControlsDirect(
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        Float3 lightRadiance,
        Float3 baseColor,
        Float3 rimColor,
        float rimBoost,
        float shadowFactor,
        uint packedShadowTint)
    {
        Float3 extra = new Float3(0.0f);
        float nDotV = Saturate(Dot(normal, viewDir));
        if (rimBoost > 0.0f)
        {
            float fresnelRim = Pow(1.0f - nDotV, 3.5f);
            float rimAlign = Saturate(Dot(viewDir, -lightDir) * 0.5f + 0.5f);
            extra += rimColor * lightRadiance * (fresnelRim * rimAlign * rimBoost * shadowFactor * 0.35f);
        }

        if (packedShadowTint != 0u)
        {
            float r = (float)(packedShadowTint & 0xFFu) / 255.0f;
            float g = (float)((packedShadowTint >> 8) & 0xFFu) / 255.0f;
            float b = (float)((packedShadowTint >> 16) & 0xFFu) / 255.0f;
            float weight = (float)((packedShadowTint >> 24) & 0xFFu) / 255.0f;
            float shadowAmount = Saturate(1.0f - shadowFactor);
            extra += baseColor * new Float3(r, g, b) * (shadowAmount * weight * 0.25f);
        }

        return extra;
    }

    /// <summary>
    /// Unified principled and character direct light dispatcher shared by directional sun and local point/spot/area
    /// lights so every light type produces consistent material responses.
    /// </summary>
    internal static Float3 EvaluateCharacterOrPrincipledResponse(
        Float3 n,
        Float3 t,
        Float3 b,
        Float3 v,
        Float3 l,
        Float3 baseColor,
        float metallic,
        float roughness,
        Float4 profile,
        Float4 subColor,
        Float4 subParams,
        Float4 depthRim,
        float backlightBoost,
        Float3 baseResponse)
    {
        if (profile.w >= 0.0f || profile.w <= -10.0f || profile.x <= 0.0f)
        {
            return baseResponse;
        }

        Float3 f0 = Lerp(new Float3(0.04f), baseColor, metallic);
        float nDotV = Max(Dot(n, v), 0.001f);
        Float3 layer = baseResponse;
        int mode = (int)(-profile.w);
        if (mode == 1)
        {
            layer = baseResponse * 0.92f + EvaluateCoat(n, v, l, 1.0f, roughness * 0.5f, 1.5f);
        }
        else if (mode == 2)
        {
            Float3 sheenColor = Dot(subColor.xyz, subColor.xyz) > 1e-6f ? subColor.xyz : baseColor;
            float sheenRough = subColor.w > 0.0f ? subColor.w : roughness;
            layer = FabricResponse(n, v, l, baseColor, sheenColor, roughness, sheenRough,
                subParams.x, subParams.y, backlightBoost);
        }
        else if (mode == 3)
        {
            layer = EvaluateAnisotropicGgx(n, t, b, v, l, f0, roughness, 0.8f)
                + baseColor * ((1.0f - metallic) * Saturate(Dot(n, l)) / 3.14159265f) * (1.0f - f0);
        }
        else if (mode == 4)
        {
            Float3 tr = EvaluateAbsorption(new Float3(1.0f) - baseColor, profile.y);
            layer = EvaluateTransmission(n, v, l, tr) + EvaluateCoat(n, v, l, 1.0f, roughness, 1.5f);
        }
        else if (mode == 5)
        {
            Float3 film = EvaluateIridescence(f0, nDotV, 1.45f, profile.z);
            layer = EvaluateAnisotropicGgx(n, t, b, v, l, film, roughness, 0.0f)
                + baseColor * ((1.0f - metallic) * Saturate(Dot(n, l)) / 3.14159265f) * (1.0f - film);
        }
        else if (mode == 6)
        {
            Float3 scatterColor = Dot(subColor.xyz, subColor.xyz) > 1e-6f ? subColor.xyz : new Float3(1.0f, 0.24f, 0.12f);
            float scatterStrength = subColor.w > 0.0f ? subColor.w : 0.55f;
            Float3 diffRadius = Dot(depthRim.xyz, depthRim.xyz) > 1e-6f ? depthRim.xyz : new Float3(3.2f, 1.25f, 0.6f);
            float dualRough = subParams.x > 0.0f ? subParams.x : 0.7f;
            float dualWeight = subParams.y;
            float trans = subParams.z;
            float falloff = subParams.w > 0.0f ? subParams.w : 1.25f;
            layer = SkinDiffusionDualLobeResponse(n, v, l, baseColor, scatterColor, diffRadius,
                scatterStrength, falloff, roughness, dualRough, dualWeight, trans, profile.y, backlightBoost);
        }
        else if (mode == 7)
        {
            Float3 irisColor = Dot(subColor.xyz, subColor.xyz) > 1e-6f ? subColor.xyz : baseColor;
            float corneaIor = subColor.w > 0.5f ? subColor.w : 1.376f;
            float irisDepth = subParams.x;
            float limbus = subParams.y;
            float corneaRough = subParams.z > 0.0f ? subParams.z : roughness;
            float caustics = subParams.w;
            layer = EyeCorneaResponse(n, v, l, baseColor, irisColor, corneaIor, irisDepth, limbus, corneaRough, caustics);
        }
        else if (mode == 8)
        {
            Float3 secTint = Dot(subColor.xyz, subColor.xyz) > 1e-6f ? subColor.xyz : new Float3(0.82f, 0.58f, 0.36f);
            float cuticleShift = subColor.w;
            float hairTrans = subParams.x;
            float selfShadow = subParams.y;
            float longRough = subParams.z > 0.0f ? subParams.z : roughness;
            float azRough = subParams.w > 0.0f ? subParams.w : roughness;
            layer = HairFiberResponse(n, t, v, l, baseColor, secTint, cuticleShift, hairTrans, selfShadow,
                longRough, azRough, backlightBoost);
        }
        else if (mode == 9)
        {
            layer = StylizedRamp(Dot(n, l), 0.3f, 0.025f, baseColor * 0.12f, baseColor);
        }

        return Lerp(baseResponse, layer, Saturate(profile.x));
    }
}
