using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.BrdfModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.CharacterLobes;
using static Aibou.Rendering.Shaders.Modules.Lighting.ClusterModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.LocalShadowModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// Declares clustered and fallback point, spot, and area light accumulation with optional local-light shadows.
/// </summary>
[ShaderModule("Aibou/Lighting/LocalLights")]
internal static partial class LocalLightsModule
{
    /// <summary>The maximum number of local lights supported per frame.</summary>
    internal const uint MaxLocalLights = 1024u;

    private static bool IsSpotLight(LocalLightData light)
    {
        float type = light.DirectionAndType.w;
        return type == 1.0f || type == 3.0f || type == 5.0f;
    }

    private static bool IsAreaLight(LocalLightData light)
    {
        float type = light.DirectionAndType.w;
        return type == 6.0f || type == 7.0f;
    }

    private static bool IsRectangleAreaPatch(LocalLightData light)
    {
        float encoded = light.Controls.w;
        if (encoded < 2.0f)
        {
            return encoded == 1.0f;
        }

        float shapeBit = encoded - 2.0f * Floor(encoded * 0.5f);
        return shapeBit >= 0.5f;
    }

    private static float SampleAreaLightShadow(LocalLightData light, Float3 worldPos, Float3 n, Float3 l)
    {
        if (light.Controls.w < 2.0f)
        {
            return 1.0f;
        }

        int slot = (int)((light.Controls.w - 2.0f) * 0.5f);
        if (light.DirectionAndType.w == 7.0f && Dot(light.DirectionAndType.xyz, -l) < 0.0f)
        {
            slot++;
        }

        return SampleLocalSpotShadow(worldPos, n, l, slot);
    }

    private static float EvaluateLocalAttenuation(LocalLightData light, float dist)
    {
        float range = Max(light.PositionAndRange.w, 0.001f);
        if (dist >= range)
        {
            return 0.0f;
        }

        float type = light.DirectionAndType.w;
        if (type >= 2.0f)
        {
            float sourceRadius = type == 2.0f || type == 4.0f
                ? light.DirectionAndType.x
                : light.SpotAngles.w;
            float effectiveDistance = Max(dist, sourceRadius);
            float attenuation = 1.0f / (effectiveDistance * effectiveDistance);
            if (type >= 4.0f)
            {
                float ratio = dist / range;
                float fade = Saturate(1.0f - ratio * ratio);
                attenuation *= fade * fade;
            }

            return attenuation;
        }

        float legacyRatio = dist / range;
        float legacyFade = Saturate(1.0f - legacyRatio * legacyRatio);
        return (legacyFade * legacyFade) / Max(dist * dist + 1.0f, 1.0f);
    }

    private static Float3 EvaluateAreaLightPbrSample(LocalLightData light, Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, bool useLightEvaluator)
    {
        Float3 toLight = light.PositionAndRange.xyz - worldPos;
        float dist = Length(toLight);
        float att = EvaluateLocalAttenuation(light, dist);
        if (att <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 l = toLight / Max(dist, 0.0001f);
        float emitterFacing = Dot(Normalize(light.DirectionAndType.xyz), -l);
        att *= light.DirectionAndType.w == 7.0f ? Abs(emitterFacing) : Max(emitterFacing, 0.0f);
        att *= SampleAreaLightShadow(light, worldPos, n, l);
        Float3 response = useLightEvaluator
            ? EvaluatePbrLight(n, v, l, baseColor, metallic, roughness)
            : EvaluateBrdf(n, v, l, baseColor, metallic, roughness);
        return response * light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att;
    }

    private static Float3 EvaluateCharacterPbrSample(
        Float3 n,
        Float3 tangent,
        Float3 v,
        Float3 l,
        Float3 baseColor,
        float metallic,
        float roughness,
        Float4 layerMask,
        uint objectIndex)
    {
        Float3 baseResponse = EvaluatePbrLight(n, v, l, baseColor, metallic, roughness);
        Float4 profile = objectData[objectIndex].ToonSubsurfaceProfile;
        if (profile.w == -11.0f)
        {
            return PrincipledLobes.LayeredResponse(n, tangent, v, l, baseColor, metallic, roughness, profile,
                objectData[objectIndex].ToonSubsurfaceColor, objectData[objectIndex].ToonSubsurfaceParams,
                objectData[objectIndex].DepthRimParams, objectData[objectIndex].FaceLightDirection, layerMask, baseResponse);
        }
        if (profile.w >= 0.0f || profile.w <= -10.0f || profile.x <= 0.0f)
        {
            return baseResponse;
        }

        Float3 t = tangent - n * Dot(n, tangent);
        if (Dot(t, t) < 1e-6f)
        {
            t = Cross(Abs(n.y) < 0.99f ? new Float3(0.0f, 1.0f, 0.0f) : new Float3(1.0f, 0.0f, 0.0f), n);
        }
        t = Normalize(t);
        Float3 b = Cross(n, t);
        return EvaluateCharacterOrPrincipledResponse(
            n, t, b, v, l, baseColor, metallic, roughness,
            profile,
            objectData[objectIndex].ToonSubsurfaceColor,
            objectData[objectIndex].ToonSubsurfaceParams,
            objectData[objectIndex].DepthRimParams,
            objectData[objectIndex].ToonShadingParams.y,
            baseResponse);
    }

    private static Float3 EvaluateAreaLightToonSample(LocalLightData light, Float3 worldPos, Float3 n, Float3 baseColor, float shift, float toony)
    {
        Float3 toLight = light.PositionAndRange.xyz - worldPos;
        float dist = Length(toLight);
        float att = EvaluateLocalAttenuation(light, dist);
        if (att <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 l = toLight / Max(dist, 0.0001f);
        float emitterFacing = Dot(Normalize(light.DirectionAndType.xyz), -l);
        att *= light.DirectionAndType.w == 7.0f ? Abs(emitterFacing) : Max(emitterFacing, 0.0f);
        att *= SampleAreaLightShadow(light, worldPos, n, l);
        float feather = Max(1.0f - toony, 0.01f);
        float nDotL = Dot(n, l);
        float lit = Smoothstep(shift - feather, shift + feather, nDotL);
        return baseColor * lit * light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att / 3.14159265f;
    }

    private static Float3 EvaluateSingleLocalLightPbr(LocalLightData light, Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, bool useLightEvaluator, uint objectIndex)
    {
        if (!LightLinkModule.ReceivesLocalLight(light.Controls.x) &&
            !LightLinkModule.LightMasksIntersect(light.Controls.x, objectIndex))
        {
            return new Float3(0.0f);
        }

        if (light.ColorAndIntensity.w <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 toLight = light.PositionAndRange.xyz - worldPos;
        float dist = Length(toLight);
        float att = EvaluateLocalAttenuation(light, dist);
        if (att <= 0.0f)
        {
            return new Float3(0.0f);
        }

        if (IsAreaLight(light))
        {
            if (IsRectangleAreaPatch(light))
            {
                if (!useLightEvaluator)
                {
                    return RectangleLtcModule.EvaluateRectangleLtc(light, worldPos, n, v, baseColor, metallic, roughness) *
                        SampleAreaLightShadow(light, worldPos, n, Normalize(light.PositionAndRange.xyz - worldPos));
                }

                if (ShaderDefines.IsDefined("AIBOU_LIGHT_EVALUATOR"))
                {
                    return EvaluateAreaLightPbrSample(light, worldPos, n, v, baseColor, metallic, roughness, useLightEvaluator);
                }

                return RectangleLtcModule.EvaluateRectangleLtc(light, worldPos, n, v, baseColor, metallic, roughness) *
                    SampleAreaLightShadow(light, worldPos, n, Normalize(light.PositionAndRange.xyz - worldPos));
            }

            return EvaluateAreaLightPbrSample(light, worldPos, n, v, baseColor, metallic, roughness, useLightEvaluator);
        }

        Float3 lLoc = toLight / Max(dist, 0.0001f);
        if (IsSpotLight(light))
        {
            float spotCos = Dot(-lLoc, Normalize(light.DirectionAndType.xyz));
            att *= Smoothstep(light.SpotAngles.y, light.SpotAngles.x, spotCos);
            if (att > 0.0f && light.SpotAngles.z >= 0.0f)
            {
                att *= SampleLocalSpotShadow(worldPos, n, lLoc, (int)(light.SpotAngles.z + 0.5f));
            }
        }
        else if (!IsAreaLight(light) && light.SpotAngles.z >= 0.0f)
        {
            att *= SampleLocalPointShadow(worldPos, n, lLoc, (int)(light.SpotAngles.z + 0.5f));
        }

        Float3 radiance = light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att *
            LightProfileModule.SampleLightProfile(light, lLoc);
        Float3 response = useLightEvaluator
            ? EvaluatePbrLight(n, v, lLoc, baseColor, metallic, roughness)
            : EvaluateBrdf(n, v, lLoc, baseColor, metallic, roughness);
        return response * radiance;
    }

    private static Float3 EvaluateSingleLocalLightToon(LocalLightData light, Float3 worldPos, Float3 n, Float3 baseColor, float shift, float toony, uint objectIndex)
    {
        if (!LightLinkModule.ReceivesLocalLight(light.Controls.x) &&
            !LightLinkModule.LightMasksIntersect(light.Controls.x, objectIndex))
        {
            return new Float3(0.0f);
        }

        if (light.ColorAndIntensity.w <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 delta = light.PositionAndRange.xyz - worldPos;
        float dist = Length(delta);
        float att = EvaluateLocalAttenuation(light, dist);
        if (att <= 0.0f)
        {
            return new Float3(0.0f);
        }

        if (IsAreaLight(light))
        {
            return EvaluateAreaLightToonSample(light, worldPos, n, baseColor, shift, toony);
        }

        Float3 l = delta / Max(dist, 0.0001f);
        if (IsSpotLight(light))
        {
            att *= Smoothstep(light.SpotAngles.y, light.SpotAngles.x,
                Dot(-l, Normalize(light.DirectionAndType.xyz)));
            if (att > 0.0f && light.SpotAngles.z >= 0.0f)
            {
                att *= SampleLocalSpotShadow(worldPos, n, l, (int)(light.SpotAngles.z + 0.5f));
            }
        }
        else if (!IsAreaLight(light) && light.SpotAngles.z >= 0.0f)
        {
            att *= SampleLocalPointShadow(worldPos, n, l, (int)(light.SpotAngles.z + 0.5f));
        }

        float feather = Max(1.0f - toony, 0.01f);
        float nDotL = Dot(n, l);
        float lit = Smoothstep(shift - feather, shift + feather, nDotL);
        return baseColor * lit *
            light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att *
            LightProfileModule.SampleLightProfile(light, l) / 3.14159265f;
    }

    /// <summary>
    /// Accumulates local-light contributions with the shared GGX BRDF or the optional material light evaluator.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded point.</param>
    /// <param name="n">The unit world-space normal.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="baseColor">The linear base color.</param>
    /// <param name="metallic">The metalness.</param>
    /// <param name="roughness">The perceptual roughness.</param>
    /// <param name="objectIndex">The receiver's object-buffer index for local-light linking.</param>
    /// <returns>The accumulated reflected radiance.</returns>
    internal static Float3 EvaluateLocalLights(Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, uint objectIndex)
    {
        return EvaluateLocalLightsCore(
            worldPos, n, v, baseColor, metallic, roughness,
            useLightEvaluator: true, toonMode: false, shift: 0.0f, toony: 0.0f, objectIndex: objectIndex);
    }

    /// <summary>Accumulates local lights with the built-in BRDF for MToon compatibility.</summary>
    internal static Float3 EvaluateLocalLightsBrdf(Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, uint objectIndex)
    {
        return EvaluateLocalLightsCore(
            worldPos, n, v, baseColor, metallic, roughness,
            useLightEvaluator: false, toonMode: false, shift: 0.0f, toony: 0.0f, objectIndex: objectIndex);
    }

    private static Float3 EvaluateSingleLocalLightCharacter(
        LocalLightData light,
        Float3 worldPos,
        Float3 n,
        Float3 tangent,
        Float3 v,
        Float3 baseColor,
        float metallic,
        float roughness,
        Float4 layerMask,
        uint objectIndex)
    {
        if (!LightLinkModule.ReceivesLocalLight(light.Controls.x) &&
            !LightLinkModule.LightMasksIntersect(light.Controls.x, objectIndex))
        {
            return new Float3(0.0f);
        }

        if (light.ColorAndIntensity.w <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 toLight = light.PositionAndRange.xyz - worldPos;
        float dist = Length(toLight);
        float att = EvaluateLocalAttenuation(light, dist);
        if (att <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 lLoc = toLight / Max(dist, 0.0001f);
        if (IsAreaLight(light))
        {
            float emitterFacing = Dot(Normalize(light.DirectionAndType.xyz), -lLoc);
            att *= light.DirectionAndType.w == 7.0f ? Abs(emitterFacing) : Max(emitterFacing, 0.0f);
            att *= SampleAreaLightShadow(light, worldPos, n, lLoc);
            Float3 areaResp = EvaluateCharacterPbrSample(n, tangent, v, lLoc, baseColor, metallic, roughness, layerMask, objectIndex);
            return areaResp * light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att;
        }

        if (IsSpotLight(light))
        {
            float spotCos = Dot(-lLoc, Normalize(light.DirectionAndType.xyz));
            att *= Smoothstep(light.SpotAngles.y, light.SpotAngles.x, spotCos);
            if (att > 0.0f && light.SpotAngles.z >= 0.0f)
            {
                att *= SampleLocalSpotShadow(worldPos, n, lLoc, (int)(light.SpotAngles.z + 0.5f));
            }
        }
        else if (light.SpotAngles.z >= 0.0f)
        {
            att *= SampleLocalPointShadow(worldPos, n, lLoc, (int)(light.SpotAngles.z + 0.5f));
        }

        Float3 radiance = light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att *
            LightProfileModule.SampleLightProfile(light, lLoc);
        Float3 response = EvaluateCharacterPbrSample(n, tangent, v, lLoc, baseColor, metallic, roughness, layerMask, objectIndex);
        return response * radiance;
    }

    /// <summary>
    /// Accumulates local point, spot, and area lights using the active character/principled surface response when
    /// present, falling back to the standard PBR local-light path for non-character materials.
    /// </summary>
    internal static Float3 EvaluateLocalLightsCharacter(
        Float3 worldPos,
        Float3 n,
        Float3 tangent,
        Float3 v,
        Float3 baseColor,
        float metallic,
        float roughness,
        Float4 layerMask,
        uint objectIndex)
    {
        Float4 profile = objectData[objectIndex].ToonSubsurfaceProfile;
        if (profile.w >= 0.0f || profile.w == -10.0f || profile.x <= 0.0f)
        {
            return EvaluateLocalLights(worldPos, n, v, baseColor, metallic, roughness, objectIndex);
        }

        if (lightingConst.ClusterBuffers.x == InvalidTextureIndex)
        {
            return new Float3(0.0f);
        }

        Float3 accum = new Float3(0.0f);
        if (!ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            if (frameConst.FrameOptions.x > 0.5f &&
                lightingConst.ClusterBuffers.y != InvalidTextureIndex &&
                lightingConst.ClusterBuffers.z != InvalidTextureIndex)
            {
                uint ci = ComputeClusterIndex(worldPos);
                UInt2 grid = lightGrid[ci];
                uint count = Min(grid.y, MaxLocalLights);
                for (uint i = 0u; i < count; i++)
                {
                    uint li = ReadPackedLightIndex(grid.x, i);
                    if (OutsideLightRange(localLights[li].PositionAndRange, worldPos))
                    {
                        continue;
                    }
                    accum += EvaluateSingleLocalLightCharacter(
                        localLights[li], worldPos, n, tangent, v, baseColor, metallic, roughness, layerMask, objectIndex);
                }

                return accum;
            }
        }

        uint localCount = Min((uint)frameConst.LocalLightCounts.x, MaxLocalLights);
        for (uint li = 0u; li < localCount; li++)
        {
            if (OutsideLightRange(localLights[li].PositionAndRange, worldPos))
            {
                continue;
            }
            accum += EvaluateSingleLocalLightCharacter(
                localLights[li], worldPos, n, tangent, v, baseColor, metallic, roughness, layerMask, objectIndex);
        }

        return accum;
    }

    // Reject on the first 16 bytes before loading masks, profiles and shadow data.
    private static bool OutsideLightRange(Float4 positionAndRange, Float3 worldPos)
    {
        Float3 delta = positionAndRange.xyz - worldPos;
        float range = Max(positionAndRange.w, 0.001f);
        return Dot(delta, delta) > range * range;
    }

    private static uint ReadPackedLightIndex(uint baseOffset, uint ordinal)
    {
        uint wordOffset = ordinal / 2u;
        int bitShift = (int)((ordinal % 2u) * 16u);
        uint packed = clusterLightIndices[baseOffset + wordOffset] >> bitShift;
        return packed & 0x3FFu;
    }

    private static Float3 EvaluateLocalLightForModel(
        LocalLightData light,
        Float3 worldPos,
        Float3 n,
        Float3 v,
        Float3 baseColor,
        float metallic,
        float roughness,
        bool useLightEvaluator,
        bool toonMode,
        float shift,
        float toony,
        uint objectIndex)
    {
        if (toonMode)
        {
            return EvaluateSingleLocalLightToon(light, worldPos, n, baseColor, shift, toony, objectIndex);
        }

        return EvaluateSingleLocalLightPbr(
            light, worldPos, n, v, baseColor, metallic, roughness,
            useLightEvaluator: useLightEvaluator, objectIndex: objectIndex);
    }

    private static Float3 EvaluateSimplePoint(uint index, Float3 worldPos, Float3 n, Float3 v,
        Float3 baseColor, float metallic, float roughness, bool useLightEvaluator, bool toonMode,
        float shift, float toony)
    {
        Float4 position = localLights[index].PositionAndRange;
        Float3 delta = position.xyz - worldPos;
        float range = Max(position.w, 0.001f);
        float distanceSquared = Dot(delta, delta);
        if (distanceSquared > range * range)
        {
            return new Float3(0.0f);
        }
        if (!ShaderDefines.IsDefined("AIBOU_LIGHT_EVALUATOR"))
        {
            if (!toonMode && Dot(n, delta) <= 0.0f)
            {
                return new Float3(0.0f);
            }
        }
        float dist = Sqrt(distanceSquared);
        Float3 l = delta / Max(dist, 0.0001f);
        float ratio = dist / range;
        float fade = Saturate(1.0f - ratio * ratio);
        float att = fade * fade / Max(dist * dist + 1.0f, 1.0f);
        Float4 color = localLights[index].ColorAndIntensity;
        if (toonMode)
        {
            float feather = Max(1.0f - toony, 0.01f);
            float lit = Smoothstep(shift - feather, shift + feather, Dot(n, l));
            return baseColor * lit * color.xyz * color.w * att / 3.14159265f;
        }
        Float3 response = useLightEvaluator
            ? EvaluatePbrLight(n, v, l, baseColor, metallic, roughness)
            : EvaluateBrdf(n, v, l, baseColor, metallic, roughness);
        return response * (color.xyz * color.w * att);
    }

    private static Float3 EvaluateLocalLightsCore(
        Float3 worldPos,
        Float3 n,
        Float3 v,
        Float3 baseColor,
        float metallic,
        float roughness,
        bool useLightEvaluator,
        bool toonMode,
        float shift,
        float toony,
        uint objectIndex)
    {
        if (lightingConst.ClusterBuffers.x == InvalidTextureIndex)
        {
            return new Float3(0.0f);
        }

        Float3 accum = new Float3(0.0f);
        uint simpleCount = (uint)frameConst.FrameOptions.z;
        if (!ShaderDefines.IsDefined("AIBOU_RAY_SURFACE"))
        {
            if (frameConst.FrameOptions.x > 0.5f &&
                lightingConst.ClusterBuffers.y != InvalidTextureIndex &&
                lightingConst.ClusterBuffers.z != InvalidTextureIndex)
            {
                uint ci = ComputeClusterIndex(worldPos);
                UInt2 grid = lightGrid[ci];
                uint count = Min(grid.y, MaxLocalLights);
                uint firstComplex = 0u;
                // Each word contains two ascending indices. Keep the odd tail on the general path.
                for (uint j = 0u; j < count / 2u; j++)
                {
                    uint pair = clusterLightIndices[grid.x + j];
                    uint second = pair >> 16;
                    if (second >= simpleCount)
                    {
                        break;
                    }
                    accum += EvaluateSimplePoint(pair & 0x3FFu, worldPos, n, v, baseColor, metallic, roughness,
                        useLightEvaluator, toonMode, shift, toony);
                    accum += EvaluateSimplePoint(second, worldPos, n, v, baseColor, metallic, roughness,
                        useLightEvaluator, toonMode, shift, toony);
                    firstComplex += 2u;
                }
                for (uint i = firstComplex; i < count; i++)
                {
                    uint li = ReadPackedLightIndex(grid.x, i);
                    if (OutsideLightRange(localLights[li].PositionAndRange, worldPos))
                    {
                        continue;
                    }
                    accum += EvaluateLocalLightForModel(
                        localLights[li], worldPos, n, v, baseColor, metallic, roughness,
                        useLightEvaluator: useLightEvaluator, toonMode: toonMode, shift: shift, toony: toony, objectIndex: objectIndex);
                }

                return accum;
            }
        }

        uint localCount = Min((uint)frameConst.LocalLightCounts.x, MaxLocalLights);
        uint simpleEnd = Min(simpleCount, localCount);
        for (uint j = 0u; j < simpleEnd; j++)
        {
            accum += EvaluateSimplePoint(j, worldPos, n, v, baseColor, metallic, roughness,
                useLightEvaluator, toonMode, shift, toony);
        }
        for (uint li = simpleEnd; li < localCount; li++)
        {
            if (OutsideLightRange(localLights[li].PositionAndRange, worldPos))
            {
                continue;
            }
            accum += EvaluateLocalLightForModel(
                localLights[li], worldPos, n, v, baseColor, metallic, roughness,
                useLightEvaluator: useLightEvaluator, toonMode: toonMode,
                shift: shift, toony: toony, objectIndex: objectIndex);
        }

        return accum;
    }

    /// <summary>Accumulates stepped diffuse local lighting for toon materials.</summary>
    /// <param name="worldPos">The shaded point.</param>
    /// <param name="n">The surface normal.</param>
    /// <param name="baseColor">The lit albedo.</param>
    /// <param name="shift">The terminator shift.</param>
    /// <param name="toony">The terminator sharpness.</param>
    /// <param name="objectIndex">The receiver's object-buffer index for local-light linking.</param>
    /// <returns>The accumulated local-light radiance.</returns>
    internal static Float3 EvaluateLocalLightsToon(Float3 worldPos, Float3 n, Float3 baseColor, float shift, float toony, uint objectIndex)
    {
        return EvaluateLocalLightsCore(
            worldPos, n, new Float3(0.0f), baseColor, 0.0f, 1.0f,
            useLightEvaluator: false, toonMode: true, shift: shift, toony: toony, objectIndex: objectIndex);
    }
}
