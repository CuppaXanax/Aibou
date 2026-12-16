using System.Globalization;
using System.Runtime.InteropServices;

namespace Aibou.Shaders;

/// <summary>
/// Represents a blittable three-component single-precision floating-point vector that maps to HLSL <c>float3</c> and WGSL <c>vec3&lt;f32&gt;</c>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Float3"/> is laid out sequentially with no padding so it can be copied directly into GPU buffers. Instances of this type
/// can be used both in ordinary CPU code and inside methods of classes marked with <see cref="AibouShaderAttribute"/>, where the
/// Aibou shader generator translates them to the corresponding HLSL and WGSL vector types.
/// </para>
/// <para>
/// Swizzle properties such as <c>xy</c> and <c>zyx</c> mirror HLSL swizzles. Swizzles with distinct components are writable.
/// Comparison operators are intentionally not provided because HLSL and WGSL produce component-wise Boolean vectors; use
/// <see cref="ShaderMath.Step(float, float)"/> or <see cref="ShaderMath.Select{T}(bool, T, T)"/> instead.
/// </para>
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
public struct Float3 : IEquatable<Float3>
{
    /// <summary>
    /// The first (<c>x</c>) component of the vector.
    /// </summary>
    public float x;

    /// <summary>
    /// The second (<c>y</c>) component of the vector.
    /// </summary>
    public float y;

    /// <summary>
    /// The third (<c>z</c>) component of the vector.
    /// </summary>
    public float z;

    /// <summary>
    /// Initializes a new instance of the <see cref="Float3"/> structure with the specified components.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="y">The value of the <c>y</c> component.</param>
    /// <param name="z">The value of the <c>z</c> component.</param>
    public Float3(float x, float y, float z)
    {
        this.x = x;
        this.y = y;
        this.z = z;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float3"/> structure with every component set to the same value.
    /// </summary>
    /// <param name="value">The value assigned to every component.</param>
    public Float3(float value)
    {
        x = value;
        y = value;
        z = value;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float3"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="xy">The values of the <c>xy</c> components.</param>
    /// <param name="z">The value of the <c>z</c> component.</param>
    public Float3(Float2 xy, float z)
    {
        this.x = xy.x;
        this.y = xy.y;
        this.z = z;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float3"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="yz">The values of the <c>yz</c> components.</param>
    public Float3(float x, Float2 yz)
    {
        this.x = x;
        this.y = yz.x;
        this.z = yz.y;
    }

    /// <summary>
    /// Gets or sets the component at the specified index.
    /// </summary>
    /// <param name="index">The zero-based component index, from 0 to 2.</param>
    /// <returns>The value of the component at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is less than 0 or greater than 2.</exception>
    public float this[int index]
    {
        readonly get => index switch
        {
            0 => x,
            1 => y,
            2 => z,
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };
        set
        {
            switch (index)
            {
                case 0:
                    x = value;
                    break;
                case 1:
                    y = value;
                    break;
                case 2:
                    z = value;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }

    /// <summary>
    /// Gets or sets the <c>r</c> color component, which aliases <see cref="x"/>.
    /// </summary>
    public float r
    {
        readonly get => x;
        set => x = value;
    }

    /// <summary>
    /// Gets or sets the <c>g</c> color component, which aliases <see cref="y"/>.
    /// </summary>
    public float g
    {
        readonly get => y;
        set => y = value;
    }

    /// <summary>
    /// Gets or sets the <c>b</c> color component, which aliases <see cref="z"/>.
    /// </summary>
    public float b
    {
        readonly get => z;
        set => z = value;
    }

    /// <summary>
    /// Gets the <c>xx</c> swizzle of this vector.
    /// </summary>
    public readonly Float2 xx => new(x, x);

    /// <summary>
    /// Gets or sets the <c>xy</c> swizzle of this vector.
    /// </summary>
    public Float2 xy
    {
        readonly get => new(x, y);
        set
        {
            x = value.x;
            y = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>xz</c> swizzle of this vector.
    /// </summary>
    public Float2 xz
    {
        readonly get => new(x, z);
        set
        {
            x = value.x;
            z = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>yx</c> swizzle of this vector.
    /// </summary>
    public Float2 yx
    {
        readonly get => new(y, x);
        set
        {
            y = value.x;
            x = value.y;
        }
    }

    /// <summary>
    /// Gets the <c>yy</c> swizzle of this vector.
    /// </summary>
    public readonly Float2 yy => new(y, y);

    /// <summary>
    /// Gets or sets the <c>yz</c> swizzle of this vector.
    /// </summary>
    public Float2 yz
    {
        readonly get => new(y, z);
        set
        {
            y = value.x;
            z = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>zx</c> swizzle of this vector.
    /// </summary>
    public Float2 zx
    {
        readonly get => new(z, x);
        set
        {
            z = value.x;
            x = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>zy</c> swizzle of this vector.
    /// </summary>
    public Float2 zy
    {
        readonly get => new(z, y);
        set
        {
            z = value.x;
            y = value.y;
        }
    }

    /// <summary>
    /// Gets the <c>zz</c> swizzle of this vector.
    /// </summary>
    public readonly Float2 zz => new(z, z);

    /// <summary>
    /// Gets the <c>xxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xxx => new(x, x, x);

    /// <summary>
    /// Gets the <c>xxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xxy => new(x, x, y);

    /// <summary>
    /// Gets the <c>xxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xxz => new(x, x, z);

    /// <summary>
    /// Gets the <c>xyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xyx => new(x, y, x);

    /// <summary>
    /// Gets the <c>xyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xyy => new(x, y, y);

    /// <summary>
    /// Gets or sets the <c>xyz</c> swizzle of this vector.
    /// </summary>
    public Float3 xyz
    {
        readonly get => new(x, y, z);
        set
        {
            x = value.x;
            y = value.y;
            z = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>xzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xzx => new(x, z, x);

    /// <summary>
    /// Gets or sets the <c>xzy</c> swizzle of this vector.
    /// </summary>
    public Float3 xzy
    {
        readonly get => new(x, z, y);
        set
        {
            x = value.x;
            z = value.y;
            y = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>xzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xzz => new(x, z, z);

    /// <summary>
    /// Gets the <c>yxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yxx => new(y, x, x);

    /// <summary>
    /// Gets the <c>yxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yxy => new(y, x, y);

    /// <summary>
    /// Gets or sets the <c>yxz</c> swizzle of this vector.
    /// </summary>
    public Float3 yxz
    {
        readonly get => new(y, x, z);
        set
        {
            y = value.x;
            x = value.y;
            z = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>yyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yyx => new(y, y, x);

    /// <summary>
    /// Gets the <c>yyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yyy => new(y, y, y);

    /// <summary>
    /// Gets the <c>yyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yyz => new(y, y, z);

    /// <summary>
    /// Gets or sets the <c>yzx</c> swizzle of this vector.
    /// </summary>
    public Float3 yzx
    {
        readonly get => new(y, z, x);
        set
        {
            y = value.x;
            z = value.y;
            x = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>yzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yzy => new(y, z, y);

    /// <summary>
    /// Gets the <c>yzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yzz => new(y, z, z);

    /// <summary>
    /// Gets the <c>zxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 zxx => new(z, x, x);

    /// <summary>
    /// Gets or sets the <c>zxy</c> swizzle of this vector.
    /// </summary>
    public Float3 zxy
    {
        readonly get => new(z, x, y);
        set
        {
            z = value.x;
            x = value.y;
            y = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>zxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 zxz => new(z, x, z);

    /// <summary>
    /// Gets or sets the <c>zyx</c> swizzle of this vector.
    /// </summary>
    public Float3 zyx
    {
        readonly get => new(z, y, x);
        set
        {
            z = value.x;
            y = value.y;
            x = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>zyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 zyy => new(z, y, y);

    /// <summary>
    /// Gets the <c>zyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 zyz => new(z, y, z);

    /// <summary>
    /// Gets the <c>zzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 zzx => new(z, z, x);

    /// <summary>
    /// Gets the <c>zzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 zzy => new(z, z, y);

    /// <summary>
    /// Gets the <c>zzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 zzz => new(z, z, z);

    /// <summary>
    /// Gets the <c>xxxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxxx => new(x, x, x, x);

    /// <summary>
    /// Gets the <c>xxxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxxy => new(x, x, x, y);

    /// <summary>
    /// Gets the <c>xxxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxxz => new(x, x, x, z);

    /// <summary>
    /// Gets the <c>xxyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxyx => new(x, x, y, x);

    /// <summary>
    /// Gets the <c>xxyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxyy => new(x, x, y, y);

    /// <summary>
    /// Gets the <c>xxyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxyz => new(x, x, y, z);

    /// <summary>
    /// Gets the <c>xxzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxzx => new(x, x, z, x);

    /// <summary>
    /// Gets the <c>xxzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxzy => new(x, x, z, y);

    /// <summary>
    /// Gets the <c>xxzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxzz => new(x, x, z, z);

    /// <summary>
    /// Gets the <c>xyxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyxx => new(x, y, x, x);

    /// <summary>
    /// Gets the <c>xyxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyxy => new(x, y, x, y);

    /// <summary>
    /// Gets the <c>xyxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyxz => new(x, y, x, z);

    /// <summary>
    /// Gets the <c>xyyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyyx => new(x, y, y, x);

    /// <summary>
    /// Gets the <c>xyyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyyy => new(x, y, y, y);

    /// <summary>
    /// Gets the <c>xyyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyyz => new(x, y, y, z);

    /// <summary>
    /// Gets the <c>xyzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyzx => new(x, y, z, x);

    /// <summary>
    /// Gets the <c>xyzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyzy => new(x, y, z, y);

    /// <summary>
    /// Gets the <c>xyzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyzz => new(x, y, z, z);

    /// <summary>
    /// Gets the <c>xzxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzxx => new(x, z, x, x);

    /// <summary>
    /// Gets the <c>xzxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzxy => new(x, z, x, y);

    /// <summary>
    /// Gets the <c>xzxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzxz => new(x, z, x, z);

    /// <summary>
    /// Gets the <c>xzyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzyx => new(x, z, y, x);

    /// <summary>
    /// Gets the <c>xzyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzyy => new(x, z, y, y);

    /// <summary>
    /// Gets the <c>xzyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzyz => new(x, z, y, z);

    /// <summary>
    /// Gets the <c>xzzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzzx => new(x, z, z, x);

    /// <summary>
    /// Gets the <c>xzzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzzy => new(x, z, z, y);

    /// <summary>
    /// Gets the <c>xzzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzzz => new(x, z, z, z);

    /// <summary>
    /// Gets the <c>yxxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxxx => new(y, x, x, x);

    /// <summary>
    /// Gets the <c>yxxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxxy => new(y, x, x, y);

    /// <summary>
    /// Gets the <c>yxxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxxz => new(y, x, x, z);

    /// <summary>
    /// Gets the <c>yxyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxyx => new(y, x, y, x);

    /// <summary>
    /// Gets the <c>yxyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxyy => new(y, x, y, y);

    /// <summary>
    /// Gets the <c>yxyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxyz => new(y, x, y, z);

    /// <summary>
    /// Gets the <c>yxzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxzx => new(y, x, z, x);

    /// <summary>
    /// Gets the <c>yxzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxzy => new(y, x, z, y);

    /// <summary>
    /// Gets the <c>yxzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxzz => new(y, x, z, z);

    /// <summary>
    /// Gets the <c>yyxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyxx => new(y, y, x, x);

    /// <summary>
    /// Gets the <c>yyxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyxy => new(y, y, x, y);

    /// <summary>
    /// Gets the <c>yyxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyxz => new(y, y, x, z);

    /// <summary>
    /// Gets the <c>yyyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyyx => new(y, y, y, x);

    /// <summary>
    /// Gets the <c>yyyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyyy => new(y, y, y, y);

    /// <summary>
    /// Gets the <c>yyyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyyz => new(y, y, y, z);

    /// <summary>
    /// Gets the <c>yyzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyzx => new(y, y, z, x);

    /// <summary>
    /// Gets the <c>yyzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyzy => new(y, y, z, y);

    /// <summary>
    /// Gets the <c>yyzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyzz => new(y, y, z, z);

    /// <summary>
    /// Gets the <c>yzxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzxx => new(y, z, x, x);

    /// <summary>
    /// Gets the <c>yzxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzxy => new(y, z, x, y);

    /// <summary>
    /// Gets the <c>yzxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzxz => new(y, z, x, z);

    /// <summary>
    /// Gets the <c>yzyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzyx => new(y, z, y, x);

    /// <summary>
    /// Gets the <c>yzyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzyy => new(y, z, y, y);

    /// <summary>
    /// Gets the <c>yzyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzyz => new(y, z, y, z);

    /// <summary>
    /// Gets the <c>yzzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzzx => new(y, z, z, x);

    /// <summary>
    /// Gets the <c>yzzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzzy => new(y, z, z, y);

    /// <summary>
    /// Gets the <c>yzzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzzz => new(y, z, z, z);

    /// <summary>
    /// Gets the <c>zxxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxxx => new(z, x, x, x);

    /// <summary>
    /// Gets the <c>zxxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxxy => new(z, x, x, y);

    /// <summary>
    /// Gets the <c>zxxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxxz => new(z, x, x, z);

    /// <summary>
    /// Gets the <c>zxyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxyx => new(z, x, y, x);

    /// <summary>
    /// Gets the <c>zxyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxyy => new(z, x, y, y);

    /// <summary>
    /// Gets the <c>zxyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxyz => new(z, x, y, z);

    /// <summary>
    /// Gets the <c>zxzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxzx => new(z, x, z, x);

    /// <summary>
    /// Gets the <c>zxzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxzy => new(z, x, z, y);

    /// <summary>
    /// Gets the <c>zxzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxzz => new(z, x, z, z);

    /// <summary>
    /// Gets the <c>zyxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyxx => new(z, y, x, x);

    /// <summary>
    /// Gets the <c>zyxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyxy => new(z, y, x, y);

    /// <summary>
    /// Gets the <c>zyxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyxz => new(z, y, x, z);

    /// <summary>
    /// Gets the <c>zyyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyyx => new(z, y, y, x);

    /// <summary>
    /// Gets the <c>zyyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyyy => new(z, y, y, y);

    /// <summary>
    /// Gets the <c>zyyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyyz => new(z, y, y, z);

    /// <summary>
    /// Gets the <c>zyzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyzx => new(z, y, z, x);

    /// <summary>
    /// Gets the <c>zyzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyzy => new(z, y, z, y);

    /// <summary>
    /// Gets the <c>zyzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyzz => new(z, y, z, z);

    /// <summary>
    /// Gets the <c>zzxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzxx => new(z, z, x, x);

    /// <summary>
    /// Gets the <c>zzxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzxy => new(z, z, x, y);

    /// <summary>
    /// Gets the <c>zzxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzxz => new(z, z, x, z);

    /// <summary>
    /// Gets the <c>zzyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzyx => new(z, z, y, x);

    /// <summary>
    /// Gets the <c>zzyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzyy => new(z, z, y, y);

    /// <summary>
    /// Gets the <c>zzyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzyz => new(z, z, y, z);

    /// <summary>
    /// Gets the <c>zzzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzzx => new(z, z, z, x);

    /// <summary>
    /// Gets the <c>zzzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzzy => new(z, z, z, y);

    /// <summary>
    /// Gets the <c>zzzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzzz => new(z, z, z, z);

    /// <summary>
    /// Gets the <c>rr</c> swizzle of this vector.
    /// </summary>
    public readonly Float2 rr => new(x, x);

    /// <summary>
    /// Gets or sets the <c>rg</c> swizzle of this vector.
    /// </summary>
    public Float2 rg
    {
        readonly get => new(x, y);
        set
        {
            x = value.x;
            y = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>rb</c> swizzle of this vector.
    /// </summary>
    public Float2 rb
    {
        readonly get => new(x, z);
        set
        {
            x = value.x;
            z = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>gr</c> swizzle of this vector.
    /// </summary>
    public Float2 gr
    {
        readonly get => new(y, x);
        set
        {
            y = value.x;
            x = value.y;
        }
    }

    /// <summary>
    /// Gets the <c>gg</c> swizzle of this vector.
    /// </summary>
    public readonly Float2 gg => new(y, y);

    /// <summary>
    /// Gets or sets the <c>gb</c> swizzle of this vector.
    /// </summary>
    public Float2 gb
    {
        readonly get => new(y, z);
        set
        {
            y = value.x;
            z = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>br</c> swizzle of this vector.
    /// </summary>
    public Float2 br
    {
        readonly get => new(z, x);
        set
        {
            z = value.x;
            x = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>bg</c> swizzle of this vector.
    /// </summary>
    public Float2 bg
    {
        readonly get => new(z, y);
        set
        {
            z = value.x;
            y = value.y;
        }
    }

    /// <summary>
    /// Gets the <c>bb</c> swizzle of this vector.
    /// </summary>
    public readonly Float2 bb => new(z, z);

    /// <summary>
    /// Gets the <c>rrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rrr => new(x, x, x);

    /// <summary>
    /// Gets the <c>rrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rrg => new(x, x, y);

    /// <summary>
    /// Gets the <c>rrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rrb => new(x, x, z);

    /// <summary>
    /// Gets the <c>rgr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rgr => new(x, y, x);

    /// <summary>
    /// Gets the <c>rgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rgg => new(x, y, y);

    /// <summary>
    /// Gets or sets the <c>rgb</c> swizzle of this vector.
    /// </summary>
    public Float3 rgb
    {
        readonly get => new(x, y, z);
        set
        {
            x = value.x;
            y = value.y;
            z = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>rbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rbr => new(x, z, x);

    /// <summary>
    /// Gets or sets the <c>rbg</c> swizzle of this vector.
    /// </summary>
    public Float3 rbg
    {
        readonly get => new(x, z, y);
        set
        {
            x = value.x;
            z = value.y;
            y = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>rbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rbb => new(x, z, z);

    /// <summary>
    /// Gets the <c>grr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 grr => new(y, x, x);

    /// <summary>
    /// Gets the <c>grg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 grg => new(y, x, y);

    /// <summary>
    /// Gets or sets the <c>grb</c> swizzle of this vector.
    /// </summary>
    public Float3 grb
    {
        readonly get => new(y, x, z);
        set
        {
            y = value.x;
            x = value.y;
            z = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>ggr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 ggr => new(y, y, x);

    /// <summary>
    /// Gets the <c>ggg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 ggg => new(y, y, y);

    /// <summary>
    /// Gets the <c>ggb</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 ggb => new(y, y, z);

    /// <summary>
    /// Gets or sets the <c>gbr</c> swizzle of this vector.
    /// </summary>
    public Float3 gbr
    {
        readonly get => new(y, z, x);
        set
        {
            y = value.x;
            z = value.y;
            x = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>gbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 gbg => new(y, z, y);

    /// <summary>
    /// Gets the <c>gbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 gbb => new(y, z, z);

    /// <summary>
    /// Gets the <c>brr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 brr => new(z, x, x);

    /// <summary>
    /// Gets or sets the <c>brg</c> swizzle of this vector.
    /// </summary>
    public Float3 brg
    {
        readonly get => new(z, x, y);
        set
        {
            z = value.x;
            x = value.y;
            y = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>brb</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 brb => new(z, x, z);

    /// <summary>
    /// Gets or sets the <c>bgr</c> swizzle of this vector.
    /// </summary>
    public Float3 bgr
    {
        readonly get => new(z, y, x);
        set
        {
            z = value.x;
            y = value.y;
            x = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>bgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 bgg => new(z, y, y);

    /// <summary>
    /// Gets the <c>bgb</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 bgb => new(z, y, z);

    /// <summary>
    /// Gets the <c>bbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 bbr => new(z, z, x);

    /// <summary>
    /// Gets the <c>bbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 bbg => new(z, z, y);

    /// <summary>
    /// Gets the <c>bbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 bbb => new(z, z, z);

    /// <summary>
    /// Gets the <c>rrrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrrr => new(x, x, x, x);

    /// <summary>
    /// Gets the <c>rrrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrrg => new(x, x, x, y);

    /// <summary>
    /// Gets the <c>rrrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrrb => new(x, x, x, z);

    /// <summary>
    /// Gets the <c>rrgr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrgr => new(x, x, y, x);

    /// <summary>
    /// Gets the <c>rrgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrgg => new(x, x, y, y);

    /// <summary>
    /// Gets the <c>rrgb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrgb => new(x, x, y, z);

    /// <summary>
    /// Gets the <c>rrbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrbr => new(x, x, z, x);

    /// <summary>
    /// Gets the <c>rrbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrbg => new(x, x, z, y);

    /// <summary>
    /// Gets the <c>rrbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrbb => new(x, x, z, z);

    /// <summary>
    /// Gets the <c>rgrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgrr => new(x, y, x, x);

    /// <summary>
    /// Gets the <c>rgrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgrg => new(x, y, x, y);

    /// <summary>
    /// Gets the <c>rgrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgrb => new(x, y, x, z);

    /// <summary>
    /// Gets the <c>rggr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rggr => new(x, y, y, x);

    /// <summary>
    /// Gets the <c>rggg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rggg => new(x, y, y, y);

    /// <summary>
    /// Gets the <c>rggb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rggb => new(x, y, y, z);

    /// <summary>
    /// Gets the <c>rgbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgbr => new(x, y, z, x);

    /// <summary>
    /// Gets the <c>rgbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgbg => new(x, y, z, y);

    /// <summary>
    /// Gets the <c>rgbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgbb => new(x, y, z, z);

    /// <summary>
    /// Gets the <c>rbrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbrr => new(x, z, x, x);

    /// <summary>
    /// Gets the <c>rbrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbrg => new(x, z, x, y);

    /// <summary>
    /// Gets the <c>rbrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbrb => new(x, z, x, z);

    /// <summary>
    /// Gets the <c>rbgr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbgr => new(x, z, y, x);

    /// <summary>
    /// Gets the <c>rbgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbgg => new(x, z, y, y);

    /// <summary>
    /// Gets the <c>rbgb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbgb => new(x, z, y, z);

    /// <summary>
    /// Gets the <c>rbbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbbr => new(x, z, z, x);

    /// <summary>
    /// Gets the <c>rbbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbbg => new(x, z, z, y);

    /// <summary>
    /// Gets the <c>rbbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbbb => new(x, z, z, z);

    /// <summary>
    /// Gets the <c>grrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grrr => new(y, x, x, x);

    /// <summary>
    /// Gets the <c>grrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grrg => new(y, x, x, y);

    /// <summary>
    /// Gets the <c>grrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grrb => new(y, x, x, z);

    /// <summary>
    /// Gets the <c>grgr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grgr => new(y, x, y, x);

    /// <summary>
    /// Gets the <c>grgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grgg => new(y, x, y, y);

    /// <summary>
    /// Gets the <c>grgb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grgb => new(y, x, y, z);

    /// <summary>
    /// Gets the <c>grbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grbr => new(y, x, z, x);

    /// <summary>
    /// Gets the <c>grbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grbg => new(y, x, z, y);

    /// <summary>
    /// Gets the <c>grbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grbb => new(y, x, z, z);

    /// <summary>
    /// Gets the <c>ggrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggrr => new(y, y, x, x);

    /// <summary>
    /// Gets the <c>ggrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggrg => new(y, y, x, y);

    /// <summary>
    /// Gets the <c>ggrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggrb => new(y, y, x, z);

    /// <summary>
    /// Gets the <c>gggr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gggr => new(y, y, y, x);

    /// <summary>
    /// Gets the <c>gggg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gggg => new(y, y, y, y);

    /// <summary>
    /// Gets the <c>gggb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gggb => new(y, y, y, z);

    /// <summary>
    /// Gets the <c>ggbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggbr => new(y, y, z, x);

    /// <summary>
    /// Gets the <c>ggbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggbg => new(y, y, z, y);

    /// <summary>
    /// Gets the <c>ggbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggbb => new(y, y, z, z);

    /// <summary>
    /// Gets the <c>gbrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbrr => new(y, z, x, x);

    /// <summary>
    /// Gets the <c>gbrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbrg => new(y, z, x, y);

    /// <summary>
    /// Gets the <c>gbrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbrb => new(y, z, x, z);

    /// <summary>
    /// Gets the <c>gbgr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbgr => new(y, z, y, x);

    /// <summary>
    /// Gets the <c>gbgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbgg => new(y, z, y, y);

    /// <summary>
    /// Gets the <c>gbgb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbgb => new(y, z, y, z);

    /// <summary>
    /// Gets the <c>gbbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbbr => new(y, z, z, x);

    /// <summary>
    /// Gets the <c>gbbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbbg => new(y, z, z, y);

    /// <summary>
    /// Gets the <c>gbbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbbb => new(y, z, z, z);

    /// <summary>
    /// Gets the <c>brrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brrr => new(z, x, x, x);

    /// <summary>
    /// Gets the <c>brrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brrg => new(z, x, x, y);

    /// <summary>
    /// Gets the <c>brrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brrb => new(z, x, x, z);

    /// <summary>
    /// Gets the <c>brgr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brgr => new(z, x, y, x);

    /// <summary>
    /// Gets the <c>brgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brgg => new(z, x, y, y);

    /// <summary>
    /// Gets the <c>brgb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brgb => new(z, x, y, z);

    /// <summary>
    /// Gets the <c>brbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brbr => new(z, x, z, x);

    /// <summary>
    /// Gets the <c>brbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brbg => new(z, x, z, y);

    /// <summary>
    /// Gets the <c>brbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brbb => new(z, x, z, z);

    /// <summary>
    /// Gets the <c>bgrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgrr => new(z, y, x, x);

    /// <summary>
    /// Gets the <c>bgrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgrg => new(z, y, x, y);

    /// <summary>
    /// Gets the <c>bgrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgrb => new(z, y, x, z);

    /// <summary>
    /// Gets the <c>bggr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bggr => new(z, y, y, x);

    /// <summary>
    /// Gets the <c>bggg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bggg => new(z, y, y, y);

    /// <summary>
    /// Gets the <c>bggb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bggb => new(z, y, y, z);

    /// <summary>
    /// Gets the <c>bgbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgbr => new(z, y, z, x);

    /// <summary>
    /// Gets the <c>bgbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgbg => new(z, y, z, y);

    /// <summary>
    /// Gets the <c>bgbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgbb => new(z, y, z, z);

    /// <summary>
    /// Gets the <c>bbrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbrr => new(z, z, x, x);

    /// <summary>
    /// Gets the <c>bbrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbrg => new(z, z, x, y);

    /// <summary>
    /// Gets the <c>bbrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbrb => new(z, z, x, z);

    /// <summary>
    /// Gets the <c>bbgr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbgr => new(z, z, y, x);

    /// <summary>
    /// Gets the <c>bbgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbgg => new(z, z, y, y);

    /// <summary>
    /// Gets the <c>bbgb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbgb => new(z, z, y, z);

    /// <summary>
    /// Gets the <c>bbbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbbr => new(z, z, z, x);

    /// <summary>
    /// Gets the <c>bbbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbbg => new(z, z, z, y);

    /// <summary>
    /// Gets the <c>bbbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbbb => new(z, z, z, z);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator +(Float3 left, Float3 right) => new(left.x + right.x, left.y + right.y, left.z + right.z);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator +(Float3 left, float right) => new(left.x + right, left.y + right, left.z + right);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator +(float left, Float3 right) => new(left + right.x, left + right.y, left + right.z);

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator -(Float3 left, Float3 right) => new(left.x - right.x, left.y - right.y, left.z - right.z);

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator -(Float3 left, float right) => new(left.x - right, left.y - right, left.z - right);

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator -(float left, Float3 right) => new(left - right.x, left - right.y, left - right.z);

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator *(Float3 left, Float3 right) => new(left.x * right.x, left.y * right.y, left.z * right.z);

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator *(Float3 left, float right) => new(left.x * right, left.y * right, left.z * right);

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator *(float left, Float3 right) => new(left * right.x, left * right.y, left * right.z);

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator /(Float3 left, Float3 right) => new(left.x / right.x, left.y / right.y, left.z / right.z);

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator /(Float3 left, float right) => new(left.x / right, left.y / right, left.z / right);

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator /(float left, Float3 right) => new(left / right.x, left / right.y, left / right.z);

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator %(Float3 left, Float3 right) => new(left.x % right.x, left.y % right.y, left.z % right.z);

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator %(Float3 left, float right) => new(left.x % right, left.y % right, left.z % right);

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float3 operator %(float left, Float3 right) => new(left % right.x, left % right.y, left % right.z);

    /// <summary>
    /// Negates every component of a vector.
    /// </summary>
    /// <param name="value">The vector to negate.</param>
    /// <returns>The component-wise negation of <paramref name="value"/>.</returns>
    public static Float3 operator -(Float3 value) => new(-value.x, -value.y, -value.z);

    /// <summary>
    /// Converts a scalar to a <see cref="Float3"/> by replicating it into every component (HLSL scalar splat).
    /// </summary>
    /// <param name="value">The scalar to replicate.</param>
    public static implicit operator Float3(float value) => new(value);

    /// <summary>
    /// Converts a <see cref="Int3"/> to a <see cref="Float3"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator Float3(Int3 value) => new((float)value.x, (float)value.y, (float)value.z);

    /// <summary>
    /// Converts a <see cref="UInt3"/> to a <see cref="Float3"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator Float3(UInt3 value) => new((float)value.x, (float)value.y, (float)value.z);

    /// <summary>
    /// Determines whether this vector is equal to another <see cref="Float3"/>.
    /// </summary>
    /// <param name="other">The vector to compare with.</param>
    /// <returns><see langword="true"/> if every component is equal; otherwise, <see langword="false"/>.</returns>
    public readonly bool Equals(Float3 other) => x.Equals(other.x) && y.Equals(other.y) && z.Equals(other.z);

    /// <summary>
    /// Determines whether this vector is equal to the specified object.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="Float3"/> equal to this vector; otherwise, <see langword="false"/>.</returns>
    public override readonly bool Equals(object? obj) => obj is Float3 other && Equals(other);

    /// <summary>
    /// Returns the hash code for this vector.
    /// </summary>
    /// <returns>A 32-bit signed integer hash code.</returns>
    public override readonly int GetHashCode() => HashCode.Combine(x, y, z);

    /// <summary>
    /// Returns a string that represents this vector.
    /// </summary>
    /// <returns>A string of the form <c>(x, y, ...)</c> formatted with the invariant culture.</returns>
    public override readonly string ToString() => string.Create(CultureInfo.InvariantCulture, $"({x}, {y}, {z})");
}
