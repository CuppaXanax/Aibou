using System.Globalization;
using System.Runtime.InteropServices;

namespace Aibou.Shaders;

/// <summary>
/// Represents a blittable four-component 32-bit unsigned integer vector that maps to HLSL <c>uint4</c> and WGSL <c>vec4&lt;u32&gt;</c>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="UInt4"/> is laid out sequentially with no padding so it can be copied directly into GPU buffers. Instances of this type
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
public struct UInt4 : IEquatable<UInt4>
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
    /// The fourth (<c>w</c>) component of the vector.
    /// </summary>
    public uint w;

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt4"/> structure with the specified components.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="y">The value of the <c>y</c> component.</param>
    /// <param name="z">The value of the <c>z</c> component.</param>
    /// <param name="w">The value of the <c>w</c> component.</param>
    public UInt4(uint x, uint y, uint z, uint w)
    {
        this.x = x;
        this.y = y;
        this.z = z;
        this.w = w;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt4"/> structure with every component set to the same value.
    /// </summary>
    /// <param name="value">The value assigned to every component.</param>
    public UInt4(uint value)
    {
        x = value;
        y = value;
        z = value;
        w = value;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="xyz">The values of the <c>xyz</c> components.</param>
    /// <param name="w">The value of the <c>w</c> component.</param>
    public UInt4(UInt3 xyz, uint w)
    {
        this.x = xyz.x;
        this.y = xyz.y;
        this.z = xyz.z;
        this.w = w;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="yzw">The values of the <c>yzw</c> components.</param>
    public UInt4(uint x, UInt3 yzw)
    {
        this.x = x;
        this.y = yzw.x;
        this.z = yzw.y;
        this.w = yzw.z;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="xy">The values of the <c>xy</c> components.</param>
    /// <param name="zw">The values of the <c>zw</c> components.</param>
    public UInt4(UInt2 xy, UInt2 zw)
    {
        this.x = xy.x;
        this.y = xy.y;
        this.z = zw.x;
        this.w = zw.y;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="xy">The values of the <c>xy</c> components.</param>
    /// <param name="z">The value of the <c>z</c> component.</param>
    /// <param name="w">The value of the <c>w</c> component.</param>
    public UInt4(UInt2 xy, uint z, uint w)
    {
        this.x = xy.x;
        this.y = xy.y;
        this.z = z;
        this.w = w;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="yz">The values of the <c>yz</c> components.</param>
    /// <param name="w">The value of the <c>w</c> component.</param>
    public UInt4(uint x, UInt2 yz, uint w)
    {
        this.x = x;
        this.y = yz.x;
        this.z = yz.y;
        this.w = w;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UInt4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="y">The value of the <c>y</c> component.</param>
    /// <param name="zw">The values of the <c>zw</c> components.</param>
    public UInt4(uint x, uint y, UInt2 zw)
    {
        this.x = x;
        this.y = y;
        this.z = zw.x;
        this.w = zw.y;
    }

    /// <summary>
    /// Gets or sets the component at the specified index.
    /// </summary>
    /// <param name="index">The zero-based component index, from 0 to 3.</param>
    /// <returns>The value of the component at <paramref name="index"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is less than 0 or greater than 3.</exception>
    public uint this[int index]
    {
        readonly get => index switch
        {
            0 => x,
            1 => y,
            2 => z,
            3 => w,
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
                case 3:
                    w = value;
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
    /// Gets or sets the <c>xw</c> swizzle of this vector.
    /// </summary>
    public UInt2 xw
    {
        readonly get => new(x, w);
        set
        {
            x = value.x;
            w = value.y;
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
    /// Gets or sets the <c>yw</c> swizzle of this vector.
    /// </summary>
    public UInt2 yw
    {
        readonly get => new(y, w);
        set
        {
            y = value.x;
            w = value.y;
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
    /// Gets or sets the <c>zw</c> swizzle of this vector.
    /// </summary>
    public UInt2 zw
    {
        readonly get => new(z, w);
        set
        {
            z = value.x;
            w = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>wx</c> swizzle of this vector.
    /// </summary>
    public UInt2 wx
    {
        readonly get => new(w, x);
        set
        {
            w = value.x;
            x = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>wy</c> swizzle of this vector.
    /// </summary>
    public UInt2 wy
    {
        readonly get => new(w, y);
        set
        {
            w = value.x;
            y = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>wz</c> swizzle of this vector.
    /// </summary>
    public UInt2 wz
    {
        readonly get => new(w, z);
        set
        {
            w = value.x;
            z = value.y;
        }
    }

    /// <summary>
    /// Gets the <c>ww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt2 ww => new(w, w);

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
    /// Gets the <c>xxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xxw => new(x, x, w);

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
    /// Gets or sets the <c>xyw</c> swizzle of this vector.
    /// </summary>
    public UInt3 xyw
    {
        readonly get => new(x, y, w);
        set
        {
            x = value.x;
            y = value.y;
            w = value.z;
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
    /// Gets or sets the <c>xzw</c> swizzle of this vector.
    /// </summary>
    public UInt3 xzw
    {
        readonly get => new(x, z, w);
        set
        {
            x = value.x;
            z = value.y;
            w = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>xwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xwx => new(x, w, x);

    /// <summary>
    /// Gets or sets the <c>xwy</c> swizzle of this vector.
    /// </summary>
    public UInt3 xwy
    {
        readonly get => new(x, w, y);
        set
        {
            x = value.x;
            w = value.y;
            y = value.z;
        }
    }

    /// <summary>
    /// Gets or sets the <c>xwz</c> swizzle of this vector.
    /// </summary>
    public UInt3 xwz
    {
        readonly get => new(x, w, z);
        set
        {
            x = value.x;
            w = value.y;
            z = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>xww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 xww => new(x, w, w);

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
    /// Gets or sets the <c>yxw</c> swizzle of this vector.
    /// </summary>
    public UInt3 yxw
    {
        readonly get => new(y, x, w);
        set
        {
            y = value.x;
            x = value.y;
            w = value.z;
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
    /// Gets the <c>yyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yyw => new(y, y, w);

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
    /// Gets or sets the <c>yzw</c> swizzle of this vector.
    /// </summary>
    public UInt3 yzw
    {
        readonly get => new(y, z, w);
        set
        {
            y = value.x;
            z = value.y;
            w = value.z;
        }
    }

    /// <summary>
    /// Gets or sets the <c>ywx</c> swizzle of this vector.
    /// </summary>
    public UInt3 ywx
    {
        readonly get => new(y, w, x);
        set
        {
            y = value.x;
            w = value.y;
            x = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>ywy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 ywy => new(y, w, y);

    /// <summary>
    /// Gets or sets the <c>ywz</c> swizzle of this vector.
    /// </summary>
    public UInt3 ywz
    {
        readonly get => new(y, w, z);
        set
        {
            y = value.x;
            w = value.y;
            z = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>yww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 yww => new(y, w, w);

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
    /// Gets or sets the <c>zxw</c> swizzle of this vector.
    /// </summary>
    public UInt3 zxw
    {
        readonly get => new(z, x, w);
        set
        {
            z = value.x;
            x = value.y;
            w = value.z;
        }
    }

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
    /// Gets or sets the <c>zyw</c> swizzle of this vector.
    /// </summary>
    public UInt3 zyw
    {
        readonly get => new(z, y, w);
        set
        {
            z = value.x;
            y = value.y;
            w = value.z;
        }
    }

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
    /// Gets the <c>zzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 zzw => new(z, z, w);

    /// <summary>
    /// Gets or sets the <c>zwx</c> swizzle of this vector.
    /// </summary>
    public UInt3 zwx
    {
        readonly get => new(z, w, x);
        set
        {
            z = value.x;
            w = value.y;
            x = value.z;
        }
    }

    /// <summary>
    /// Gets or sets the <c>zwy</c> swizzle of this vector.
    /// </summary>
    public UInt3 zwy
    {
        readonly get => new(z, w, y);
        set
        {
            z = value.x;
            w = value.y;
            y = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>zwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 zwz => new(z, w, z);

    /// <summary>
    /// Gets the <c>zww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 zww => new(z, w, w);

    /// <summary>
    /// Gets the <c>wxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 wxx => new(w, x, x);

    /// <summary>
    /// Gets or sets the <c>wxy</c> swizzle of this vector.
    /// </summary>
    public UInt3 wxy
    {
        readonly get => new(w, x, y);
        set
        {
            w = value.x;
            x = value.y;
            y = value.z;
        }
    }

    /// <summary>
    /// Gets or sets the <c>wxz</c> swizzle of this vector.
    /// </summary>
    public UInt3 wxz
    {
        readonly get => new(w, x, z);
        set
        {
            w = value.x;
            x = value.y;
            z = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>wxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 wxw => new(w, x, w);

    /// <summary>
    /// Gets or sets the <c>wyx</c> swizzle of this vector.
    /// </summary>
    public UInt3 wyx
    {
        readonly get => new(w, y, x);
        set
        {
            w = value.x;
            y = value.y;
            x = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>wyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 wyy => new(w, y, y);

    /// <summary>
    /// Gets or sets the <c>wyz</c> swizzle of this vector.
    /// </summary>
    public UInt3 wyz
    {
        readonly get => new(w, y, z);
        set
        {
            w = value.x;
            y = value.y;
            z = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>wyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 wyw => new(w, y, w);

    /// <summary>
    /// Gets or sets the <c>wzx</c> swizzle of this vector.
    /// </summary>
    public UInt3 wzx
    {
        readonly get => new(w, z, x);
        set
        {
            w = value.x;
            z = value.y;
            x = value.z;
        }
    }

    /// <summary>
    /// Gets or sets the <c>wzy</c> swizzle of this vector.
    /// </summary>
    public UInt3 wzy
    {
        readonly get => new(w, z, y);
        set
        {
            w = value.x;
            z = value.y;
            y = value.z;
        }
    }

    /// <summary>
    /// Gets the <c>wzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 wzz => new(w, z, z);

    /// <summary>
    /// Gets the <c>wzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 wzw => new(w, z, w);

    /// <summary>
    /// Gets the <c>wwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 wwx => new(w, w, x);

    /// <summary>
    /// Gets the <c>wwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 wwy => new(w, w, y);

    /// <summary>
    /// Gets the <c>wwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 wwz => new(w, w, z);

    /// <summary>
    /// Gets the <c>www</c> swizzle of this vector.
    /// </summary>
    public readonly UInt3 www => new(w, w, w);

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
    /// Gets the <c>xxxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxxw => new(x, x, x, w);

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
    /// Gets the <c>xxyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxyw => new(x, x, y, w);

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
    /// Gets the <c>xxzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxzw => new(x, x, z, w);

    /// <summary>
    /// Gets the <c>xxwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxwx => new(x, x, w, x);

    /// <summary>
    /// Gets the <c>xxwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxwy => new(x, x, w, y);

    /// <summary>
    /// Gets the <c>xxwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxwz => new(x, x, w, z);

    /// <summary>
    /// Gets the <c>xxww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xxww => new(x, x, w, w);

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
    /// Gets the <c>xyxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyxw => new(x, y, x, w);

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
    /// Gets the <c>xyyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyyw => new(x, y, y, w);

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
    /// Gets or sets the <c>xyzw</c> swizzle of this vector.
    /// </summary>
    public UInt4 xyzw
    {
        readonly get => new(x, y, z, w);
        set
        {
            x = value.x;
            y = value.y;
            z = value.z;
            w = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>xywx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xywx => new(x, y, w, x);

    /// <summary>
    /// Gets the <c>xywy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xywy => new(x, y, w, y);

    /// <summary>
    /// Gets or sets the <c>xywz</c> swizzle of this vector.
    /// </summary>
    public UInt4 xywz
    {
        readonly get => new(x, y, w, z);
        set
        {
            x = value.x;
            y = value.y;
            w = value.z;
            z = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>xyww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xyww => new(x, y, w, w);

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
    /// Gets the <c>xzxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzxw => new(x, z, x, w);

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
    /// Gets or sets the <c>xzyw</c> swizzle of this vector.
    /// </summary>
    public UInt4 xzyw
    {
        readonly get => new(x, z, y, w);
        set
        {
            x = value.x;
            z = value.y;
            y = value.z;
            w = value.w;
        }
    }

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
    /// Gets the <c>xzzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzzw => new(x, z, z, w);

    /// <summary>
    /// Gets the <c>xzwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzwx => new(x, z, w, x);

    /// <summary>
    /// Gets or sets the <c>xzwy</c> swizzle of this vector.
    /// </summary>
    public UInt4 xzwy
    {
        readonly get => new(x, z, w, y);
        set
        {
            x = value.x;
            z = value.y;
            w = value.z;
            y = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>xzwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzwz => new(x, z, w, z);

    /// <summary>
    /// Gets the <c>xzww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xzww => new(x, z, w, w);

    /// <summary>
    /// Gets the <c>xwxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwxx => new(x, w, x, x);

    /// <summary>
    /// Gets the <c>xwxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwxy => new(x, w, x, y);

    /// <summary>
    /// Gets the <c>xwxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwxz => new(x, w, x, z);

    /// <summary>
    /// Gets the <c>xwxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwxw => new(x, w, x, w);

    /// <summary>
    /// Gets the <c>xwyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwyx => new(x, w, y, x);

    /// <summary>
    /// Gets the <c>xwyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwyy => new(x, w, y, y);

    /// <summary>
    /// Gets or sets the <c>xwyz</c> swizzle of this vector.
    /// </summary>
    public UInt4 xwyz
    {
        readonly get => new(x, w, y, z);
        set
        {
            x = value.x;
            w = value.y;
            y = value.z;
            z = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>xwyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwyw => new(x, w, y, w);

    /// <summary>
    /// Gets the <c>xwzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwzx => new(x, w, z, x);

    /// <summary>
    /// Gets or sets the <c>xwzy</c> swizzle of this vector.
    /// </summary>
    public UInt4 xwzy
    {
        readonly get => new(x, w, z, y);
        set
        {
            x = value.x;
            w = value.y;
            z = value.z;
            y = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>xwzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwzz => new(x, w, z, z);

    /// <summary>
    /// Gets the <c>xwzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwzw => new(x, w, z, w);

    /// <summary>
    /// Gets the <c>xwwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwwx => new(x, w, w, x);

    /// <summary>
    /// Gets the <c>xwwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwwy => new(x, w, w, y);

    /// <summary>
    /// Gets the <c>xwwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwwz => new(x, w, w, z);

    /// <summary>
    /// Gets the <c>xwww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 xwww => new(x, w, w, w);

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
    /// Gets the <c>yxxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxxw => new(y, x, x, w);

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
    /// Gets the <c>yxyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxyw => new(y, x, y, w);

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
    /// Gets or sets the <c>yxzw</c> swizzle of this vector.
    /// </summary>
    public UInt4 yxzw
    {
        readonly get => new(y, x, z, w);
        set
        {
            y = value.x;
            x = value.y;
            z = value.z;
            w = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>yxwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxwx => new(y, x, w, x);

    /// <summary>
    /// Gets the <c>yxwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxwy => new(y, x, w, y);

    /// <summary>
    /// Gets or sets the <c>yxwz</c> swizzle of this vector.
    /// </summary>
    public UInt4 yxwz
    {
        readonly get => new(y, x, w, z);
        set
        {
            y = value.x;
            x = value.y;
            w = value.z;
            z = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>yxww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yxww => new(y, x, w, w);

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
    /// Gets the <c>yyxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyxw => new(y, y, x, w);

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
    /// Gets the <c>yyyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyyw => new(y, y, y, w);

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
    /// Gets the <c>yyzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyzw => new(y, y, z, w);

    /// <summary>
    /// Gets the <c>yywx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yywx => new(y, y, w, x);

    /// <summary>
    /// Gets the <c>yywy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yywy => new(y, y, w, y);

    /// <summary>
    /// Gets the <c>yywz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yywz => new(y, y, w, z);

    /// <summary>
    /// Gets the <c>yyww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yyww => new(y, y, w, w);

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
    /// Gets or sets the <c>yzxw</c> swizzle of this vector.
    /// </summary>
    public UInt4 yzxw
    {
        readonly get => new(y, z, x, w);
        set
        {
            y = value.x;
            z = value.y;
            x = value.z;
            w = value.w;
        }
    }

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
    /// Gets the <c>yzyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzyw => new(y, z, y, w);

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
    /// Gets the <c>yzzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzzw => new(y, z, z, w);

    /// <summary>
    /// Gets or sets the <c>yzwx</c> swizzle of this vector.
    /// </summary>
    public UInt4 yzwx
    {
        readonly get => new(y, z, w, x);
        set
        {
            y = value.x;
            z = value.y;
            w = value.z;
            x = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>yzwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzwy => new(y, z, w, y);

    /// <summary>
    /// Gets the <c>yzwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzwz => new(y, z, w, z);

    /// <summary>
    /// Gets the <c>yzww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 yzww => new(y, z, w, w);

    /// <summary>
    /// Gets the <c>ywxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywxx => new(y, w, x, x);

    /// <summary>
    /// Gets the <c>ywxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywxy => new(y, w, x, y);

    /// <summary>
    /// Gets or sets the <c>ywxz</c> swizzle of this vector.
    /// </summary>
    public UInt4 ywxz
    {
        readonly get => new(y, w, x, z);
        set
        {
            y = value.x;
            w = value.y;
            x = value.z;
            z = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>ywxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywxw => new(y, w, x, w);

    /// <summary>
    /// Gets the <c>ywyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywyx => new(y, w, y, x);

    /// <summary>
    /// Gets the <c>ywyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywyy => new(y, w, y, y);

    /// <summary>
    /// Gets the <c>ywyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywyz => new(y, w, y, z);

    /// <summary>
    /// Gets the <c>ywyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywyw => new(y, w, y, w);

    /// <summary>
    /// Gets or sets the <c>ywzx</c> swizzle of this vector.
    /// </summary>
    public UInt4 ywzx
    {
        readonly get => new(y, w, z, x);
        set
        {
            y = value.x;
            w = value.y;
            z = value.z;
            x = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>ywzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywzy => new(y, w, z, y);

    /// <summary>
    /// Gets the <c>ywzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywzz => new(y, w, z, z);

    /// <summary>
    /// Gets the <c>ywzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywzw => new(y, w, z, w);

    /// <summary>
    /// Gets the <c>ywwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywwx => new(y, w, w, x);

    /// <summary>
    /// Gets the <c>ywwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywwy => new(y, w, w, y);

    /// <summary>
    /// Gets the <c>ywwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywwz => new(y, w, w, z);

    /// <summary>
    /// Gets the <c>ywww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 ywww => new(y, w, w, w);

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
    /// Gets the <c>zxxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxxw => new(z, x, x, w);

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
    /// Gets or sets the <c>zxyw</c> swizzle of this vector.
    /// </summary>
    public UInt4 zxyw
    {
        readonly get => new(z, x, y, w);
        set
        {
            z = value.x;
            x = value.y;
            y = value.z;
            w = value.w;
        }
    }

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
    /// Gets the <c>zxzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxzw => new(z, x, z, w);

    /// <summary>
    /// Gets the <c>zxwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxwx => new(z, x, w, x);

    /// <summary>
    /// Gets or sets the <c>zxwy</c> swizzle of this vector.
    /// </summary>
    public UInt4 zxwy
    {
        readonly get => new(z, x, w, y);
        set
        {
            z = value.x;
            x = value.y;
            w = value.z;
            y = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>zxwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxwz => new(z, x, w, z);

    /// <summary>
    /// Gets the <c>zxww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zxww => new(z, x, w, w);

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
    /// Gets or sets the <c>zyxw</c> swizzle of this vector.
    /// </summary>
    public UInt4 zyxw
    {
        readonly get => new(z, y, x, w);
        set
        {
            z = value.x;
            y = value.y;
            x = value.z;
            w = value.w;
        }
    }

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
    /// Gets the <c>zyyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyyw => new(z, y, y, w);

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
    /// Gets the <c>zyzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyzw => new(z, y, z, w);

    /// <summary>
    /// Gets or sets the <c>zywx</c> swizzle of this vector.
    /// </summary>
    public UInt4 zywx
    {
        readonly get => new(z, y, w, x);
        set
        {
            z = value.x;
            y = value.y;
            w = value.z;
            x = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>zywy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zywy => new(z, y, w, y);

    /// <summary>
    /// Gets the <c>zywz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zywz => new(z, y, w, z);

    /// <summary>
    /// Gets the <c>zyww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zyww => new(z, y, w, w);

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
    /// Gets the <c>zzxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzxw => new(z, z, x, w);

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
    /// Gets the <c>zzyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzyw => new(z, z, y, w);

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
    /// Gets the <c>zzzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzzw => new(z, z, z, w);

    /// <summary>
    /// Gets the <c>zzwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzwx => new(z, z, w, x);

    /// <summary>
    /// Gets the <c>zzwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzwy => new(z, z, w, y);

    /// <summary>
    /// Gets the <c>zzwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzwz => new(z, z, w, z);

    /// <summary>
    /// Gets the <c>zzww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zzww => new(z, z, w, w);

    /// <summary>
    /// Gets the <c>zwxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwxx => new(z, w, x, x);

    /// <summary>
    /// Gets or sets the <c>zwxy</c> swizzle of this vector.
    /// </summary>
    public UInt4 zwxy
    {
        readonly get => new(z, w, x, y);
        set
        {
            z = value.x;
            w = value.y;
            x = value.z;
            y = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>zwxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwxz => new(z, w, x, z);

    /// <summary>
    /// Gets the <c>zwxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwxw => new(z, w, x, w);

    /// <summary>
    /// Gets or sets the <c>zwyx</c> swizzle of this vector.
    /// </summary>
    public UInt4 zwyx
    {
        readonly get => new(z, w, y, x);
        set
        {
            z = value.x;
            w = value.y;
            y = value.z;
            x = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>zwyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwyy => new(z, w, y, y);

    /// <summary>
    /// Gets the <c>zwyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwyz => new(z, w, y, z);

    /// <summary>
    /// Gets the <c>zwyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwyw => new(z, w, y, w);

    /// <summary>
    /// Gets the <c>zwzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwzx => new(z, w, z, x);

    /// <summary>
    /// Gets the <c>zwzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwzy => new(z, w, z, y);

    /// <summary>
    /// Gets the <c>zwzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwzz => new(z, w, z, z);

    /// <summary>
    /// Gets the <c>zwzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwzw => new(z, w, z, w);

    /// <summary>
    /// Gets the <c>zwwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwwx => new(z, w, w, x);

    /// <summary>
    /// Gets the <c>zwwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwwy => new(z, w, w, y);

    /// <summary>
    /// Gets the <c>zwwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwwz => new(z, w, w, z);

    /// <summary>
    /// Gets the <c>zwww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 zwww => new(z, w, w, w);

    /// <summary>
    /// Gets the <c>wxxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxxx => new(w, x, x, x);

    /// <summary>
    /// Gets the <c>wxxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxxy => new(w, x, x, y);

    /// <summary>
    /// Gets the <c>wxxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxxz => new(w, x, x, z);

    /// <summary>
    /// Gets the <c>wxxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxxw => new(w, x, x, w);

    /// <summary>
    /// Gets the <c>wxyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxyx => new(w, x, y, x);

    /// <summary>
    /// Gets the <c>wxyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxyy => new(w, x, y, y);

    /// <summary>
    /// Gets or sets the <c>wxyz</c> swizzle of this vector.
    /// </summary>
    public UInt4 wxyz
    {
        readonly get => new(w, x, y, z);
        set
        {
            w = value.x;
            x = value.y;
            y = value.z;
            z = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>wxyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxyw => new(w, x, y, w);

    /// <summary>
    /// Gets the <c>wxzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxzx => new(w, x, z, x);

    /// <summary>
    /// Gets or sets the <c>wxzy</c> swizzle of this vector.
    /// </summary>
    public UInt4 wxzy
    {
        readonly get => new(w, x, z, y);
        set
        {
            w = value.x;
            x = value.y;
            z = value.z;
            y = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>wxzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxzz => new(w, x, z, z);

    /// <summary>
    /// Gets the <c>wxzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxzw => new(w, x, z, w);

    /// <summary>
    /// Gets the <c>wxwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxwx => new(w, x, w, x);

    /// <summary>
    /// Gets the <c>wxwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxwy => new(w, x, w, y);

    /// <summary>
    /// Gets the <c>wxwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxwz => new(w, x, w, z);

    /// <summary>
    /// Gets the <c>wxww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wxww => new(w, x, w, w);

    /// <summary>
    /// Gets the <c>wyxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyxx => new(w, y, x, x);

    /// <summary>
    /// Gets the <c>wyxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyxy => new(w, y, x, y);

    /// <summary>
    /// Gets or sets the <c>wyxz</c> swizzle of this vector.
    /// </summary>
    public UInt4 wyxz
    {
        readonly get => new(w, y, x, z);
        set
        {
            w = value.x;
            y = value.y;
            x = value.z;
            z = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>wyxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyxw => new(w, y, x, w);

    /// <summary>
    /// Gets the <c>wyyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyyx => new(w, y, y, x);

    /// <summary>
    /// Gets the <c>wyyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyyy => new(w, y, y, y);

    /// <summary>
    /// Gets the <c>wyyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyyz => new(w, y, y, z);

    /// <summary>
    /// Gets the <c>wyyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyyw => new(w, y, y, w);

    /// <summary>
    /// Gets or sets the <c>wyzx</c> swizzle of this vector.
    /// </summary>
    public UInt4 wyzx
    {
        readonly get => new(w, y, z, x);
        set
        {
            w = value.x;
            y = value.y;
            z = value.z;
            x = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>wyzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyzy => new(w, y, z, y);

    /// <summary>
    /// Gets the <c>wyzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyzz => new(w, y, z, z);

    /// <summary>
    /// Gets the <c>wyzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyzw => new(w, y, z, w);

    /// <summary>
    /// Gets the <c>wywx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wywx => new(w, y, w, x);

    /// <summary>
    /// Gets the <c>wywy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wywy => new(w, y, w, y);

    /// <summary>
    /// Gets the <c>wywz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wywz => new(w, y, w, z);

    /// <summary>
    /// Gets the <c>wyww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wyww => new(w, y, w, w);

    /// <summary>
    /// Gets the <c>wzxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzxx => new(w, z, x, x);

    /// <summary>
    /// Gets or sets the <c>wzxy</c> swizzle of this vector.
    /// </summary>
    public UInt4 wzxy
    {
        readonly get => new(w, z, x, y);
        set
        {
            w = value.x;
            z = value.y;
            x = value.z;
            y = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>wzxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzxz => new(w, z, x, z);

    /// <summary>
    /// Gets the <c>wzxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzxw => new(w, z, x, w);

    /// <summary>
    /// Gets or sets the <c>wzyx</c> swizzle of this vector.
    /// </summary>
    public UInt4 wzyx
    {
        readonly get => new(w, z, y, x);
        set
        {
            w = value.x;
            z = value.y;
            y = value.z;
            x = value.w;
        }
    }

    /// <summary>
    /// Gets the <c>wzyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzyy => new(w, z, y, y);

    /// <summary>
    /// Gets the <c>wzyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzyz => new(w, z, y, z);

    /// <summary>
    /// Gets the <c>wzyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzyw => new(w, z, y, w);

    /// <summary>
    /// Gets the <c>wzzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzzx => new(w, z, z, x);

    /// <summary>
    /// Gets the <c>wzzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzzy => new(w, z, z, y);

    /// <summary>
    /// Gets the <c>wzzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzzz => new(w, z, z, z);

    /// <summary>
    /// Gets the <c>wzzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzzw => new(w, z, z, w);

    /// <summary>
    /// Gets the <c>wzwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzwx => new(w, z, w, x);

    /// <summary>
    /// Gets the <c>wzwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzwy => new(w, z, w, y);

    /// <summary>
    /// Gets the <c>wzwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzwz => new(w, z, w, z);

    /// <summary>
    /// Gets the <c>wzww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wzww => new(w, z, w, w);

    /// <summary>
    /// Gets the <c>wwxx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwxx => new(w, w, x, x);

    /// <summary>
    /// Gets the <c>wwxy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwxy => new(w, w, x, y);

    /// <summary>
    /// Gets the <c>wwxz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwxz => new(w, w, x, z);

    /// <summary>
    /// Gets the <c>wwxw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwxw => new(w, w, x, w);

    /// <summary>
    /// Gets the <c>wwyx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwyx => new(w, w, y, x);

    /// <summary>
    /// Gets the <c>wwyy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwyy => new(w, w, y, y);

    /// <summary>
    /// Gets the <c>wwyz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwyz => new(w, w, y, z);

    /// <summary>
    /// Gets the <c>wwyw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwyw => new(w, w, y, w);

    /// <summary>
    /// Gets the <c>wwzx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwzx => new(w, w, z, x);

    /// <summary>
    /// Gets the <c>wwzy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwzy => new(w, w, z, y);

    /// <summary>
    /// Gets the <c>wwzz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwzz => new(w, w, z, z);

    /// <summary>
    /// Gets the <c>wwzw</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwzw => new(w, w, z, w);

    /// <summary>
    /// Gets the <c>wwwx</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwwx => new(w, w, w, x);

    /// <summary>
    /// Gets the <c>wwwy</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwwy => new(w, w, w, y);

    /// <summary>
    /// Gets the <c>wwwz</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwwz => new(w, w, w, z);

    /// <summary>
    /// Gets the <c>wwww</c> swizzle of this vector.
    /// </summary>
    public readonly UInt4 wwww => new(w, w, w, w);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator +(UInt4 left, UInt4 right) => new((uint)(left.x + right.x), (uint)(left.y + right.y), (uint)(left.z + right.z), (uint)(left.w + right.w));

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator +(UInt4 left, uint right) => new((uint)(left.x + right), (uint)(left.y + right), (uint)(left.z + right), (uint)(left.w + right));

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator +(uint left, UInt4 right) => new((uint)(left + right.x), (uint)(left + right.y), (uint)(left + right.z), (uint)(left + right.w));

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator -(UInt4 left, UInt4 right) => new((uint)(left.x - right.x), (uint)(left.y - right.y), (uint)(left.z - right.z), (uint)(left.w - right.w));

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator -(UInt4 left, uint right) => new((uint)(left.x - right), (uint)(left.y - right), (uint)(left.z - right), (uint)(left.w - right));

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator -(uint left, UInt4 right) => new((uint)(left - right.x), (uint)(left - right.y), (uint)(left - right.z), (uint)(left - right.w));

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator *(UInt4 left, UInt4 right) => new((uint)(left.x * right.x), (uint)(left.y * right.y), (uint)(left.z * right.z), (uint)(left.w * right.w));

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator *(UInt4 left, uint right) => new((uint)(left.x * right), (uint)(left.y * right), (uint)(left.z * right), (uint)(left.w * right));

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator *(uint left, UInt4 right) => new((uint)(left * right.x), (uint)(left * right.y), (uint)(left * right.z), (uint)(left * right.w));

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator /(UInt4 left, UInt4 right) => new((uint)(left.x / right.x), (uint)(left.y / right.y), (uint)(left.z / right.z), (uint)(left.w / right.w));

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator /(UInt4 left, uint right) => new((uint)(left.x / right), (uint)(left.y / right), (uint)(left.z / right), (uint)(left.w / right));

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator /(uint left, UInt4 right) => new((uint)(left / right.x), (uint)(left / right.y), (uint)(left / right.z), (uint)(left / right.w));

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator %(UInt4 left, UInt4 right) => new((uint)(left.x % right.x), (uint)(left.y % right.y), (uint)(left.z % right.z), (uint)(left.w % right.w));

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator %(UInt4 left, uint right) => new((uint)(left.x % right), (uint)(left.y % right), (uint)(left.z % right), (uint)(left.w % right));

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator %(uint left, UInt4 right) => new((uint)(left % right.x), (uint)(left % right.y), (uint)(left % right.z), (uint)(left % right.w));

    /// <summary>
    /// Computes the component-wise bitwise AND of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator &(UInt4 left, UInt4 right) => new((uint)(left.x & right.x), (uint)(left.y & right.y), (uint)(left.z & right.z), (uint)(left.w & right.w));

    /// <summary>
    /// Computes the component-wise bitwise AND of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator &(UInt4 left, uint right) => new((uint)(left.x & right), (uint)(left.y & right), (uint)(left.z & right), (uint)(left.w & right));

    /// <summary>
    /// Computes the component-wise bitwise AND of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator &(uint left, UInt4 right) => new((uint)(left & right.x), (uint)(left & right.y), (uint)(left & right.z), (uint)(left & right.w));

    /// <summary>
    /// Computes the component-wise bitwise OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator |(UInt4 left, UInt4 right) => new((uint)(left.x | right.x), (uint)(left.y | right.y), (uint)(left.z | right.z), (uint)(left.w | right.w));

    /// <summary>
    /// Computes the component-wise bitwise OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator |(UInt4 left, uint right) => new((uint)(left.x | right), (uint)(left.y | right), (uint)(left.z | right), (uint)(left.w | right));

    /// <summary>
    /// Computes the component-wise bitwise OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator |(uint left, UInt4 right) => new((uint)(left | right.x), (uint)(left | right.y), (uint)(left | right.z), (uint)(left | right.w));

    /// <summary>
    /// Computes the component-wise bitwise exclusive OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator ^(UInt4 left, UInt4 right) => new((uint)(left.x ^ right.x), (uint)(left.y ^ right.y), (uint)(left.z ^ right.z), (uint)(left.w ^ right.w));

    /// <summary>
    /// Computes the component-wise bitwise exclusive OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator ^(UInt4 left, uint right) => new((uint)(left.x ^ right), (uint)(left.y ^ right), (uint)(left.z ^ right), (uint)(left.w ^ right));

    /// <summary>
    /// Computes the component-wise bitwise exclusive OR of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static UInt4 operator ^(uint left, UInt4 right) => new((uint)(left ^ right.x), (uint)(left ^ right.y), (uint)(left ^ right.z), (uint)(left ^ right.w));

    /// <summary>
    /// Computes the component-wise bitwise complement of a vector.
    /// </summary>
    /// <param name="value">The vector to complement.</param>
    /// <returns>The component-wise bitwise complement of <paramref name="value"/>.</returns>
    public static UInt4 operator ~(UInt4 value) => new(~value.x, ~value.y, ~value.z, ~value.w);

    /// <summary>
    /// Shifts every component left by the specified number of bits.
    /// </summary>
    /// <param name="value">The vector whose components are shifted.</param>
    /// <param name="shift">The number of bits to shift.</param>
    /// <returns>The shifted vector.</returns>
    public static UInt4 operator <<(UInt4 value, int shift) => new((uint)(value.x << shift), (uint)(value.y << shift), (uint)(value.z << shift), (uint)(value.w << shift));

    /// <summary>
    /// Shifts every component right by the specified number of bits.
    /// </summary>
    /// <param name="value">The vector whose components are shifted.</param>
    /// <param name="shift">The number of bits to shift.</param>
    /// <returns>The shifted vector.</returns>
    public static UInt4 operator >>(UInt4 value, int shift) => new((uint)(value.x >> shift), (uint)(value.y >> shift), (uint)(value.z >> shift), (uint)(value.w >> shift));

    /// <summary>
    /// Converts a scalar to a <see cref="UInt4"/> by replicating it into every component (HLSL scalar splat).
    /// </summary>
    /// <param name="value">The scalar to replicate.</param>
    public static implicit operator UInt4(uint value) => new(value);

    /// <summary>
    /// Converts a <see cref="Float4"/> to a <see cref="UInt4"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator UInt4(Float4 value) => new((uint)value.x, (uint)value.y, (uint)value.z, (uint)value.w);

    /// <summary>
    /// Converts a <see cref="Int4"/> to a <see cref="UInt4"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator UInt4(Int4 value) => new((uint)value.x, (uint)value.y, (uint)value.z, (uint)value.w);

    /// <summary>
    /// Determines whether this vector is equal to another <see cref="UInt4"/>.
    /// </summary>
    /// <param name="other">The vector to compare with.</param>
    /// <returns><see langword="true"/> if every component is equal; otherwise, <see langword="false"/>.</returns>
    public readonly bool Equals(UInt4 other) => x.Equals(other.x) && y.Equals(other.y) && z.Equals(other.z) && w.Equals(other.w);

    /// <summary>
    /// Determines whether this vector is equal to the specified object.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="UInt4"/> equal to this vector; otherwise, <see langword="false"/>.</returns>
    public override readonly bool Equals(object? obj) => obj is UInt4 other && Equals(other);

    /// <summary>
    /// Returns the hash code for this vector.
    /// </summary>
    /// <returns>A 32-bit signed integer hash code.</returns>
    public override readonly int GetHashCode() => HashCode.Combine(x, y, z, w);

    /// <summary>
    /// Returns a string that represents this vector.
    /// </summary>
    /// <returns>A string of the form <c>(x, y, ...)</c> formatted with the invariant culture.</returns>
    public override readonly string ToString() => string.Create(CultureInfo.InvariantCulture, $"({x}, {y}, {z}, {w})");
}
