using System.Globalization;
using System.Runtime.InteropServices;

namespace Aibou.Shaders;

/// <summary>
/// Represents a blittable three-component 32-bit unsigned integer vector that maps to HLSL <c>uint3</c> and WGSL <c>vec3&lt;u32&gt;</c>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="UInt3"/> is laid out sequentially with no padding so it can be copied directly into GPU buffers. Instances of this type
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
public struct UInt3 : IEquatable<UInt3>
{
    /// <summary>
    /// The first (<c>x</c>) component of the vector.
    /// </summary>
    public uint x;

    /// <summary>
    /// The second (<c>y</c>) component of the vector.
    /// </summary>
    public uint y;

    /// <summary>
    /// The third (<c>z</c>) component of the vector.
    /// </summary>
    public uint z;

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt3"/> structure with the specified components.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="y">The value of the <c>y</c> component.</param>
    /// <param name="z">The value of the <c>z</c> component.</param>
    public UInt3(uint x, uint y, uint z)
    {
        this.x = x;
        this.y = y;
        this.z = z;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt3"/> structure with every component set to the same value.
    /// </summary>
    /// <param name="value">The value assigned to every component.</param>
    public UInt3(uint value)
    {
        x = value;
        y = value;
        z = value;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt3"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="xy">The values of the <c>xy</c> components.</param>
    /// <param name="z">The value of the <c>z</c> component.</param>
    public UInt3(UInt2 xy, uint z)
    {
        this.x = xy.x;
        this.y = xy.y;
        this.z = z;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt3"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="yz">The values of the <c>yz</c> components.</param>
    public UInt3(uint x, UInt2 yz)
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
    public uint this[int index]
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
    /// Gets the <c>xx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt2 xx => new(x, x);

    /// <summary>
    /// Gets or sets the <c>xy</c> swizzle of this vector.
    /// </summary>
    public UInt2 xy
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
    public UInt2 xz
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
    public UInt2 yx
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
    public readonly UInt2 yy => new(y, y);

    /// <summary>
    /// Gets or sets the <c>yz</c> swizzle of this vector.
    /// </summary>
    public UInt2 yz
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
    public UInt2 zx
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
    public UInt2 zy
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
    public readonly UInt2 zz => new(z, z);

    /// <summary>
    /// Gets the <c>xxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xxx => new(x, x, x);

    /// <summary>
    /// Gets the <c>xxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xxy => new(x, x, y);

    /// <summary>
    /// Gets the <c>xxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xxz => new(x, x, z);

    /// <summary>
    /// Gets the <c>xyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xyx => new(x, y, x);

    /// <summary>
    /// Gets the <c>xyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xyy => new(x, y, y);

    /// <summary>
    /// Gets or sets the <c>xyz</c> swizzle of this vector.
    /// </summary>
    public UInt3 xyz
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
    public readonly UInt3 xzx => new(x, z, x);

    /// <summary>
    /// Gets or sets the <c>xzy</c> swizzle of this vector.
    /// </summary>
    public UInt3 xzy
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
    public readonly UInt3 xzz => new(x, z, z);

    /// <summary>
    /// Gets the <c>yxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yxx => new(y, x, x);

    /// <summary>
    /// Gets the <c>yxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yxy => new(y, x, y);

    /// <summary>
    /// Gets or sets the <c>yxz</c> swizzle of this vector.
    /// </summary>
    public UInt3 yxz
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
    public readonly UInt3 yyx => new(y, y, x);

    /// <summary>
    /// Gets the <c>yyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yyy => new(y, y, y);

    /// <summary>
    /// Gets the <c>yyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yyz => new(y, y, z);

    /// <summary>
    /// Gets or sets the <c>yzx</c> swizzle of this vector.
    /// </summary>
    public UInt3 yzx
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
    public readonly UInt3 yzy => new(y, z, y);

    /// <summary>
    /// Gets the <c>yzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yzz => new(y, z, z);

    /// <summary>
    /// Gets the <c>zxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 zxx => new(z, x, x);

    /// <summary>
    /// Gets or sets the <c>zxy</c> swizzle of this vector.
    /// </summary>
    public UInt3 zxy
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
    public readonly UInt3 zxz => new(z, x, z);

    /// <summary>
    /// Gets or sets the <c>zyx</c> swizzle of this vector.
    /// </summary>
    public UInt3 zyx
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
    public readonly UInt3 zyy => new(z, y, y);

    /// <summary>
    /// Gets the <c>zyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 zyz => new(z, y, z);

    /// <summary>
    /// Gets the <c>zzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 zzx => new(z, z, x);

    /// <summary>
    /// Gets the <c>zzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 zzy => new(z, z, y);

    /// <summary>
    /// Gets the <c>zzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 zzz => new(z, z, z);

    /// <summary>
    /// Gets the <c>xxxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxxx => new(x, x, x, x);

    /// <summary>
    /// Gets the <c>xxxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxxy => new(x, x, x, y);

    /// <summary>
    /// Gets the <c>xxxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxxz => new(x, x, x, z);

    /// <summary>
    /// Gets the <c>xxyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxyx => new(x, x, y, x);

    /// <summary>
    /// Gets the <c>xxyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxyy => new(x, x, y, y);

    /// <summary>
    /// Gets the <c>xxyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxyz => new(x, x, y, z);

    /// <summary>
    /// Gets the <c>xxzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxzx => new(x, x, z, x);

    /// <summary>
    /// Gets the <c>xxzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxzy => new(x, x, z, y);

    /// <summary>
    /// Gets the <c>xxzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxzz => new(x, x, z, z);

    /// <summary>
    /// Gets the <c>xyxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyxx => new(x, y, x, x);

    /// <summary>
    /// Gets the <c>xyxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyxy => new(x, y, x, y);

    /// <summary>
    /// Gets the <c>xyxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyxz => new(x, y, x, z);

    /// <summary>
    /// Gets the <c>xyyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyyx => new(x, y, y, x);

    /// <summary>
    /// Gets the <c>xyyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyyy => new(x, y, y, y);

    /// <summary>
    /// Gets the <c>xyyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyyz => new(x, y, y, z);

    /// <summary>
    /// Gets the <c>xyzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyzx => new(x, y, z, x);

    /// <summary>
    /// Gets the <c>xyzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyzy => new(x, y, z, y);

    /// <summary>
    /// Gets the <c>xyzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyzz => new(x, y, z, z);

    /// <summary>
    /// Gets the <c>xzxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzxx => new(x, z, x, x);

    /// <summary>
    /// Gets the <c>xzxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzxy => new(x, z, x, y);

    /// <summary>
    /// Gets the <c>xzxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzxz => new(x, z, x, z);

    /// <summary>
    /// Gets the <c>xzyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzyx => new(x, z, y, x);

    /// <summary>
    /// Gets the <c>xzyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzyy => new(x, z, y, y);

    /// <summary>
    /// Gets the <c>xzyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzyz => new(x, z, y, z);

    /// <summary>
    /// Gets the <c>xzzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzzx => new(x, z, z, x);

    /// <summary>
    /// Gets the <c>xzzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzzy => new(x, z, z, y);

    /// <summary>
    /// Gets the <c>xzzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzzz => new(x, z, z, z);

    /// <summary>
    /// Gets the <c>yxxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxxx => new(y, x, x, x);

    /// <summary>
    /// Gets the <c>yxxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxxy => new(y, x, x, y);

    /// <summary>
    /// Gets the <c>yxxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxxz => new(y, x, x, z);

    /// <summary>
    /// Gets the <c>yxyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxyx => new(y, x, y, x);

    /// <summary>
    /// Gets the <c>yxyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxyy => new(y, x, y, y);

    /// <summary>
    /// Gets the <c>yxyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxyz => new(y, x, y, z);

    /// <summary>
    /// Gets the <c>yxzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxzx => new(y, x, z, x);

    /// <summary>
    /// Gets the <c>yxzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxzy => new(y, x, z, y);

    /// <summary>
    /// Gets the <c>yxzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxzz => new(y, x, z, z);

    /// <summary>
    /// Gets the <c>yyxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyxx => new(y, y, x, x);

    /// <summary>
    /// Gets the <c>yyxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyxy => new(y, y, x, y);

    /// <summary>
    /// Gets the <c>yyxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyxz => new(y, y, x, z);

    /// <summary>
    /// Gets the <c>yyyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyyx => new(y, y, y, x);

    /// <summary>
    /// Gets the <c>yyyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyyy => new(y, y, y, y);

    /// <summary>
    /// Gets the <c>yyyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyyz => new(y, y, y, z);

    /// <summary>
    /// Gets the <c>yyzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyzx => new(y, y, z, x);

    /// <summary>
    /// Gets the <c>yyzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyzy => new(y, y, z, y);

    /// <summary>
    /// Gets the <c>yyzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyzz => new(y, y, z, z);

    /// <summary>
    /// Gets the <c>yzxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzxx => new(y, z, x, x);

    /// <summary>
    /// Gets the <c>yzxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzxy => new(y, z, x, y);

    /// <summary>
    /// Gets the <c>yzxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzxz => new(y, z, x, z);

    /// <summary>
    /// Gets the <c>yzyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzyx => new(y, z, y, x);

    /// <summary>
    /// Gets the <c>yzyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzyy => new(y, z, y, y);

    /// <summary>
    /// Gets the <c>yzyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzyz => new(y, z, y, z);

    /// <summary>
    /// Gets the <c>yzzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzzx => new(y, z, z, x);

    /// <summary>
    /// Gets the <c>yzzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzzy => new(y, z, z, y);

    /// <summary>
    /// Gets the <c>yzzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzzz => new(y, z, z, z);

    /// <summary>
    /// Gets the <c>zxxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxxx => new(z, x, x, x);

    /// <summary>
    /// Gets the <c>zxxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxxy => new(z, x, x, y);

    /// <summary>
    /// Gets the <c>zxxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxxz => new(z, x, x, z);

    /// <summary>
    /// Gets the <c>zxyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxyx => new(z, x, y, x);

    /// <summary>
    /// Gets the <c>zxyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxyy => new(z, x, y, y);

    /// <summary>
    /// Gets the <c>zxyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxyz => new(z, x, y, z);

    /// <summary>
    /// Gets the <c>zxzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxzx => new(z, x, z, x);

    /// <summary>
    /// Gets the <c>zxzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxzy => new(z, x, z, y);

    /// <summary>
    /// Gets the <c>zxzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxzz => new(z, x, z, z);

    /// <summary>
    /// Gets the <c>zyxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyxx => new(z, y, x, x);

    /// <summary>
    /// Gets the <c>zyxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyxy => new(z, y, x, y);

    /// <summary>
    /// Gets the <c>zyxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyxz => new(z, y, x, z);

    /// <summary>
    /// Gets the <c>zyyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyyx => new(z, y, y, x);

    /// <summary>
    /// Gets the <c>zyyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyyy => new(z, y, y, y);

    /// <summary>
    /// Gets the <c>zyyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyyz => new(z, y, y, z);

    /// <summary>
    /// Gets the <c>zyzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyzx => new(z, y, z, x);

    /// <summary>
    /// Gets the <c>zyzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyzy => new(z, y, z, y);

    /// <summary>
    /// Gets the <c>zyzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyzz => new(z, y, z, z);

    /// <summary>
    /// Gets the <c>zzxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzxx => new(z, z, x, x);

    /// <summary>
    /// Gets the <c>zzxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzxy => new(z, z, x, y);

    /// <summary>
    /// Gets the <c>zzxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzxz => new(z, z, x, z);

    /// <summary>
    /// Gets the <c>zzyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzyx => new(z, z, y, x);

    /// <summary>
    /// Gets the <c>zzyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzyy => new(z, z, y, y);

    /// <summary>
    /// Gets the <c>zzyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzyz => new(z, z, y, z);

    /// <summary>
    /// Gets the <c>zzzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzzx => new(z, z, z, x);

    /// <summary>
    /// Gets the <c>zzzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzzy => new(z, z, z, y);

    /// <summary>
    /// Gets the <c>zzzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzzz => new(z, z, z, z);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator +(UInt3 left, UInt3 right) => new((uint)(left.x + right.x), (uint)(left.y + right.y), (uint)(left.z + right.z));

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator +(UInt3 left, uint right) => new((uint)(left.x + right), (uint)(left.y + right), (uint)(left.z + right));

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator +(uint left, UInt3 right) => new((uint)(left + right.x), (uint)(left + right.y), (uint)(left + right.z));

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator -(UInt3 left, UInt3 right) => new((uint)(left.x - right.x), (uint)(left.y - right.y), (uint)(left.z - right.z));

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator -(UInt3 left, uint right) => new((uint)(left.x - right), (uint)(left.y - right), (uint)(left.z - right));

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator -(uint left, UInt3 right) => new((uint)(left - right.x), (uint)(left - right.y), (uint)(left - right.z));

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator *(UInt3 left, UInt3 right) => new((uint)(left.x * right.x), (uint)(left.y * right.y), (uint)(left.z * right.z));

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator *(UInt3 left, uint right) => new((uint)(left.x * right), (uint)(left.y * right), (uint)(left.z * right));

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator *(uint left, UInt3 right) => new((uint)(left * right.x), (uint)(left * right.y), (uint)(left * right.z));

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator /(UInt3 left, UInt3 right) => new((uint)(left.x / right.x), (uint)(left.y / right.y), (uint)(left.z / right.z));

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator /(UInt3 left, uint right) => new((uint)(left.x / right), (uint)(left.y / right), (uint)(left.z / right));

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator /(uint left, UInt3 right) => new((uint)(left / right.x), (uint)(left / right.y), (uint)(left / right.z));

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator %(UInt3 left, UInt3 right) => new((uint)(left.x % right.x), (uint)(left.y % right.y), (uint)(left.z % right.z));

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator %(UInt3 left, uint right) => new((uint)(left.x % right), (uint)(left.y % right), (uint)(left.z % right));

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator %(uint left, UInt3 right) => new((uint)(left % right.x), (uint)(left % right.y), (uint)(left % right.z));

    /// <summary>
    /// Computes the component-wise bitwise AND of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator &(UInt3 left, UInt3 right) => new((uint)(left.x & right.x), (uint)(left.y & right.y), (uint)(left.z & right.z));

    /// <summary>
    /// Computes the component-wise bitwise AND of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator &(UInt3 left, uint right) => new((uint)(left.x & right), (uint)(left.y & right), (uint)(left.z & right));

    /// <summary>
    /// Computes the component-wise bitwise AND of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator &(uint left, UInt3 right) => new((uint)(left & right.x), (uint)(left & right.y), (uint)(left & right.z));

    /// <summary>
    /// Computes the component-wise bitwise OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator |(UInt3 left, UInt3 right) => new((uint)(left.x | right.x), (uint)(left.y | right.y), (uint)(left.z | right.z));

    /// <summary>
    /// Computes the component-wise bitwise OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator |(UInt3 left, uint right) => new((uint)(left.x | right), (uint)(left.y | right), (uint)(left.z | right));

    /// <summary>
    /// Computes the component-wise bitwise OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator |(uint left, UInt3 right) => new((uint)(left | right.x), (uint)(left | right.y), (uint)(left | right.z));

    /// <summary>
    /// Computes the component-wise bitwise exclusive OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator ^(UInt3 left, UInt3 right) => new((uint)(left.x ^ right.x), (uint)(left.y ^ right.y), (uint)(left.z ^ right.z));

    /// <summary>
    /// Computes the component-wise bitwise exclusive OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator ^(UInt3 left, uint right) => new((uint)(left.x ^ right), (uint)(left.y ^ right), (uint)(left.z ^ right));

    /// <summary>
    /// Computes the component-wise bitwise exclusive OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt3 operator ^(uint left, UInt3 right) => new((uint)(left ^ right.x), (uint)(left ^ right.y), (uint)(left ^ right.z));

    /// <summary>
    /// Computes the component-wise bitwise complement of a vector.
    /// </summary>
    /// <param name="value">The vector to complement.</param>
    /// <returns>The component-wise bitwise complement of <paramref name="value"/>.</returns>
    public static UInt3 operator ~(UInt3 value) => new(~value.x, ~value.y, ~value.z);

    /// <summary>
    /// Shifts every component left by the specified number of bits.
    /// </summary>
    /// <param name="value">The vector whose components are shifted.</param>
    /// <param name="shift">The number of bits to shift.</param>
    /// <returns>The shifted vector.</returns>
    public static UInt3 operator <<(UInt3 value, int shift) => new((uint)(value.x << shift), (uint)(value.y << shift), (uint)(value.z << shift));

    /// <summary>
    /// Shifts every component right by the specified number of bits.
    /// </summary>
    /// <param name="value">The vector whose components are shifted.</param>
    /// <param name="shift">The number of bits to shift.</param>
    /// <returns>The shifted vector.</returns>
    public static UInt3 operator >>(UInt3 value, int shift) => new((uint)(value.x >> shift), (uint)(value.y >> shift), (uint)(value.z >> shift));

    /// <summary>
    /// Converts a scalar to a <see cref="UInt3"/> by replicating it into every component (HLSL scalar splat).
    /// </summary>
    /// <param name="value">The scalar to replicate.</param>
    public static implicit operator UInt3(uint value) => new(value);

    /// <summary>
    /// Converts a <see cref="Float3"/> to a <see cref="UInt3"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator UInt3(Float3 value) => new((uint)value.x, (uint)value.y, (uint)value.z);

    /// <summary>
    /// Converts a <see cref="Int3"/> to a <see cref="UInt3"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator UInt3(Int3 value) => new((uint)value.x, (uint)value.y, (uint)value.z);

    /// <summary>
    /// Determines whether this vector is equal to another <see cref="UInt3"/>.
    /// </summary>
    /// <param name="other">The vector to compare with.</param>
    /// <returns><see langword="true"/> if every component is equal; otherwise, <see langword="false"/>.</returns>
    public readonly bool Equals(UInt3 other) => x.Equals(other.x) && y.Equals(other.y) && z.Equals(other.z);

    /// <summary>
    /// Determines whether this vector is equal to the specified object.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="UInt3"/> equal to this vector; otherwise, <see langword="false"/>.</returns>
    public override readonly bool Equals(object? obj) => obj is UInt3 other && Equals(other);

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
