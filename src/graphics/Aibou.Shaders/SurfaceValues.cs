namespace Aibou.Shaders;

/// <summary>Material values after standard texture sampling and before lighting. Coverage is renderer-owned.</summary>
public struct SurfaceValues
{
    /// <summary>Primary mesh UV. Changes to this input are not written back.</summary>
    public Float2 TexCoord;

    /// <summary>Secondary mesh UV.</summary>
    public Float2 TexCoord1;

    /// <summary>Interpolated vertex color, including alpha.</summary>
    public Float4 VertexColor;

    /// <summary>World-space position after deformation and skinning.</summary>
    public Float3 WorldPosition;

    /// <summary>Object-space mesh position before morphing and vertex modification.</summary>
    public Float3 RestPosition;

    /// <summary>Object-space position after morphing and vertex modification, before skinning.</summary>
    public Float3 ObjectPosition;

    /// <summary>Object-space mesh normal before morphing and skinning.</summary>
    public Float3 RestNormal;

    /// <summary>The first per-object custom material vector.</summary>
    public Float4 Custom0;

    /// <summary>The second per-object custom material vector.</summary>
    public Float4 Custom1;

    /// <summary>The third per-object custom material vector.</summary>
    public Float4 Custom2;

    /// <summary>The fourth per-object custom material vector.</summary>
    public Float4 Custom3;

    /// <summary>Linear diffuse and metallic base color.</summary>
    public Float3 BaseColor;

    /// <summary>World-space unit shading normal.</summary>
    public Float3 Normal;

    /// <summary>Perceptual roughness, in the range zero to one.</summary>
    public float Roughness;
}
