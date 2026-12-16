using System.Globalization;
using System.Runtime.InteropServices;

namespace Aibou.Shaders;

/// <summary>
/// Represents a blittable four-component single-precision floating-point vector that maps to HLSL <c>float4</c> and WGSL <c>vec4&lt;f32&gt;</c>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Float4"/> is laid out sequentially with no padding so it can be copied directly into GPU buffers. Instances of this type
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
public struct Float4 : IEquatable<Float4>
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
    /// The fourth (<c>w</c>) component of the vector.
    /// </summary>
    public float w;

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4"/> structure with the specified components.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="y">The value of the <c>y</c> component.</param>
    /// <param name="z">The value of the <c>z</c> component.</param>
    /// <param name="w">The value of the <c>w</c> component.</param>
    public Float4(float x, float y, float z, float w)
    {
        this.x = x;
        this.y = y;
        this.z = z;
        this.w = w;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4"/> structure with every component set to the same value.
    /// </summary>
    /// <param name="value">The value assigned to every component.</param>
    public Float4(float value)
    {
        x = value;
        y = value;
        z = value;
        w = value;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="xyz">The values of the <c>xyz</c> components.</param>
    /// <param name="w">The value of the <c>w</c> component.</param>
    public Float4(Float3 xyz, float w)
    {
        this.x = xyz.x;
        this.y = xyz.y;
        this.z = xyz.z;
        this.w = w;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="yzw">The values of the <c>yzw</c> components.</param>
    public Float4(float x, Float3 yzw)
    {
        this.x = x;
        this.y = yzw.x;
        this.z = yzw.y;
        this.w = yzw.z;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="xy">The values of the <c>xy</c> components.</param>
    /// <param name="zw">The values of the <c>zw</c> components.</param>
    public Float4(Float2 xy, Float2 zw)
    {
        this.x = xy.x;
        this.y = xy.y;
        this.z = zw.x;
        this.w = zw.y;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="xy">The values of the <c>xy</c> components.</param>
    /// <param name="z">The value of the <c>z</c> component.</param>
    /// <param name="w">The value of the <c>w</c> component.</param>
    public Float4(Float2 xy, float z, float w)
    {
        this.x = xy.x;
        this.y = xy.y;
        this.z = z;
        this.w = w;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="yz">The values of the <c>yz</c> components.</param>
    /// <param name="w">The value of the <c>w</c> component.</param>
    public Float4(float x, Float2 yz, float w)
    {
        this.x = x;
        this.y = yz.x;
        this.z = yz.y;
        this.w = w;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="Float4"/> structure by concatenating smaller vectors and scalars.
    /// </summary>
    /// <param name="x">The value of the <c>x</c> component.</param>
    /// <param name="y">The value of the <c>y</c> component.</param>
    /// <param name="zw">The values of the <c>zw</c> components.</param>
    public Float4(float x, float y, Float2 zw)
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
    public float this[int index]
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
    /// Gets or sets the <c>a</c> color component, which aliases <see cref="w"/>.
    /// </summary>
    public float a
    {
        readonly get => w;
        set => w = value;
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
    /// Gets or sets the <c>xw</c> swizzle of this vector.
    /// </summary>
    public Float2 xw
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
    /// Gets or sets the <c>yw</c> swizzle of this vector.
    /// </summary>
    public Float2 yw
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
    /// Gets or sets the <c>zw</c> swizzle of this vector.
    /// </summary>
    public Float2 zw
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
    public Float2 wx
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
    public Float2 wy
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
    public Float2 wz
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
    public readonly Float2 ww => new(w, w);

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
    /// Gets the <c>xxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 xxw => new(x, x, w);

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
    /// Gets or sets the <c>xyw</c> swizzle of this vector.
    /// </summary>
    public Float3 xyw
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
    /// Gets or sets the <c>xzw</c> swizzle of this vector.
    /// </summary>
    public Float3 xzw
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
    public readonly Float3 xwx => new(x, w, x);

    /// <summary>
    /// Gets or sets the <c>xwy</c> swizzle of this vector.
    /// </summary>
    public Float3 xwy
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
    public Float3 xwz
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
    public readonly Float3 xww => new(x, w, w);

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
    /// Gets or sets the <c>yxw</c> swizzle of this vector.
    /// </summary>
    public Float3 yxw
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
    /// Gets the <c>yyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 yyw => new(y, y, w);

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
    /// Gets or sets the <c>yzw</c> swizzle of this vector.
    /// </summary>
    public Float3 yzw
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
    public Float3 ywx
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
    public readonly Float3 ywy => new(y, w, y);

    /// <summary>
    /// Gets or sets the <c>ywz</c> swizzle of this vector.
    /// </summary>
    public Float3 ywz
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
    public readonly Float3 yww => new(y, w, w);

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
    /// Gets or sets the <c>zxw</c> swizzle of this vector.
    /// </summary>
    public Float3 zxw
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
    /// Gets or sets the <c>zyw</c> swizzle of this vector.
    /// </summary>
    public Float3 zyw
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
    /// Gets the <c>zzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 zzw => new(z, z, w);

    /// <summary>
    /// Gets or sets the <c>zwx</c> swizzle of this vector.
    /// </summary>
    public Float3 zwx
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
    public Float3 zwy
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
    public readonly Float3 zwz => new(z, w, z);

    /// <summary>
    /// Gets the <c>zww</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 zww => new(z, w, w);

    /// <summary>
    /// Gets the <c>wxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 wxx => new(w, x, x);

    /// <summary>
    /// Gets or sets the <c>wxy</c> swizzle of this vector.
    /// </summary>
    public Float3 wxy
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
    public Float3 wxz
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
    public readonly Float3 wxw => new(w, x, w);

    /// <summary>
    /// Gets or sets the <c>wyx</c> swizzle of this vector.
    /// </summary>
    public Float3 wyx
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
    public readonly Float3 wyy => new(w, y, y);

    /// <summary>
    /// Gets or sets the <c>wyz</c> swizzle of this vector.
    /// </summary>
    public Float3 wyz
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
    public readonly Float3 wyw => new(w, y, w);

    /// <summary>
    /// Gets or sets the <c>wzx</c> swizzle of this vector.
    /// </summary>
    public Float3 wzx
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
    public Float3 wzy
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
    public readonly Float3 wzz => new(w, z, z);

    /// <summary>
    /// Gets the <c>wzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 wzw => new(w, z, w);

    /// <summary>
    /// Gets the <c>wwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 wwx => new(w, w, x);

    /// <summary>
    /// Gets the <c>wwy</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 wwy => new(w, w, y);

    /// <summary>
    /// Gets the <c>wwz</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 wwz => new(w, w, z);

    /// <summary>
    /// Gets the <c>www</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 www => new(w, w, w);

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
    /// Gets the <c>xxxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxxw => new(x, x, x, w);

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
    /// Gets the <c>xxyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxyw => new(x, x, y, w);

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
    /// Gets the <c>xxzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxzw => new(x, x, z, w);

    /// <summary>
    /// Gets the <c>xxwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxwx => new(x, x, w, x);

    /// <summary>
    /// Gets the <c>xxwy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxwy => new(x, x, w, y);

    /// <summary>
    /// Gets the <c>xxwz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxwz => new(x, x, w, z);

    /// <summary>
    /// Gets the <c>xxww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xxww => new(x, x, w, w);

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
    /// Gets the <c>xyxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyxw => new(x, y, x, w);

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
    /// Gets the <c>xyyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xyyw => new(x, y, y, w);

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
    /// Gets or sets the <c>xyzw</c> swizzle of this vector.
    /// </summary>
    public Float4 xyzw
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
    public readonly Float4 xywx => new(x, y, w, x);

    /// <summary>
    /// Gets the <c>xywy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xywy => new(x, y, w, y);

    /// <summary>
    /// Gets or sets the <c>xywz</c> swizzle of this vector.
    /// </summary>
    public Float4 xywz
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
    public readonly Float4 xyww => new(x, y, w, w);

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
    /// Gets the <c>xzxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzxw => new(x, z, x, w);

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
    /// Gets or sets the <c>xzyw</c> swizzle of this vector.
    /// </summary>
    public Float4 xzyw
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
    /// Gets the <c>xzzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzzw => new(x, z, z, w);

    /// <summary>
    /// Gets the <c>xzwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzwx => new(x, z, w, x);

    /// <summary>
    /// Gets or sets the <c>xzwy</c> swizzle of this vector.
    /// </summary>
    public Float4 xzwy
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
    public readonly Float4 xzwz => new(x, z, w, z);

    /// <summary>
    /// Gets the <c>xzww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xzww => new(x, z, w, w);

    /// <summary>
    /// Gets the <c>xwxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwxx => new(x, w, x, x);

    /// <summary>
    /// Gets the <c>xwxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwxy => new(x, w, x, y);

    /// <summary>
    /// Gets the <c>xwxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwxz => new(x, w, x, z);

    /// <summary>
    /// Gets the <c>xwxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwxw => new(x, w, x, w);

    /// <summary>
    /// Gets the <c>xwyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwyx => new(x, w, y, x);

    /// <summary>
    /// Gets the <c>xwyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwyy => new(x, w, y, y);

    /// <summary>
    /// Gets or sets the <c>xwyz</c> swizzle of this vector.
    /// </summary>
    public Float4 xwyz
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
    public readonly Float4 xwyw => new(x, w, y, w);

    /// <summary>
    /// Gets the <c>xwzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwzx => new(x, w, z, x);

    /// <summary>
    /// Gets or sets the <c>xwzy</c> swizzle of this vector.
    /// </summary>
    public Float4 xwzy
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
    public readonly Float4 xwzz => new(x, w, z, z);

    /// <summary>
    /// Gets the <c>xwzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwzw => new(x, w, z, w);

    /// <summary>
    /// Gets the <c>xwwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwwx => new(x, w, w, x);

    /// <summary>
    /// Gets the <c>xwwy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwwy => new(x, w, w, y);

    /// <summary>
    /// Gets the <c>xwwz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwwz => new(x, w, w, z);

    /// <summary>
    /// Gets the <c>xwww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 xwww => new(x, w, w, w);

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
    /// Gets the <c>yxxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxxw => new(y, x, x, w);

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
    /// Gets the <c>yxyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxyw => new(y, x, y, w);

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
    /// Gets or sets the <c>yxzw</c> swizzle of this vector.
    /// </summary>
    public Float4 yxzw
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
    public readonly Float4 yxwx => new(y, x, w, x);

    /// <summary>
    /// Gets the <c>yxwy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yxwy => new(y, x, w, y);

    /// <summary>
    /// Gets or sets the <c>yxwz</c> swizzle of this vector.
    /// </summary>
    public Float4 yxwz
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
    public readonly Float4 yxww => new(y, x, w, w);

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
    /// Gets the <c>yyxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyxw => new(y, y, x, w);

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
    /// Gets the <c>yyyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyyw => new(y, y, y, w);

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
    /// Gets the <c>yyzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyzw => new(y, y, z, w);

    /// <summary>
    /// Gets the <c>yywx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yywx => new(y, y, w, x);

    /// <summary>
    /// Gets the <c>yywy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yywy => new(y, y, w, y);

    /// <summary>
    /// Gets the <c>yywz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yywz => new(y, y, w, z);

    /// <summary>
    /// Gets the <c>yyww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yyww => new(y, y, w, w);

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
    /// Gets or sets the <c>yzxw</c> swizzle of this vector.
    /// </summary>
    public Float4 yzxw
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
    /// Gets the <c>yzyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzyw => new(y, z, y, w);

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
    /// Gets the <c>yzzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzzw => new(y, z, z, w);

    /// <summary>
    /// Gets or sets the <c>yzwx</c> swizzle of this vector.
    /// </summary>
    public Float4 yzwx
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
    public readonly Float4 yzwy => new(y, z, w, y);

    /// <summary>
    /// Gets the <c>yzwz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzwz => new(y, z, w, z);

    /// <summary>
    /// Gets the <c>yzww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 yzww => new(y, z, w, w);

    /// <summary>
    /// Gets the <c>ywxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywxx => new(y, w, x, x);

    /// <summary>
    /// Gets the <c>ywxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywxy => new(y, w, x, y);

    /// <summary>
    /// Gets or sets the <c>ywxz</c> swizzle of this vector.
    /// </summary>
    public Float4 ywxz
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
    public readonly Float4 ywxw => new(y, w, x, w);

    /// <summary>
    /// Gets the <c>ywyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywyx => new(y, w, y, x);

    /// <summary>
    /// Gets the <c>ywyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywyy => new(y, w, y, y);

    /// <summary>
    /// Gets the <c>ywyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywyz => new(y, w, y, z);

    /// <summary>
    /// Gets the <c>ywyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywyw => new(y, w, y, w);

    /// <summary>
    /// Gets or sets the <c>ywzx</c> swizzle of this vector.
    /// </summary>
    public Float4 ywzx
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
    public readonly Float4 ywzy => new(y, w, z, y);

    /// <summary>
    /// Gets the <c>ywzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywzz => new(y, w, z, z);

    /// <summary>
    /// Gets the <c>ywzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywzw => new(y, w, z, w);

    /// <summary>
    /// Gets the <c>ywwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywwx => new(y, w, w, x);

    /// <summary>
    /// Gets the <c>ywwy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywwy => new(y, w, w, y);

    /// <summary>
    /// Gets the <c>ywwz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywwz => new(y, w, w, z);

    /// <summary>
    /// Gets the <c>ywww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ywww => new(y, w, w, w);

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
    /// Gets the <c>zxxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxxw => new(z, x, x, w);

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
    /// Gets or sets the <c>zxyw</c> swizzle of this vector.
    /// </summary>
    public Float4 zxyw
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
    /// Gets the <c>zxzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxzw => new(z, x, z, w);

    /// <summary>
    /// Gets the <c>zxwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxwx => new(z, x, w, x);

    /// <summary>
    /// Gets or sets the <c>zxwy</c> swizzle of this vector.
    /// </summary>
    public Float4 zxwy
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
    public readonly Float4 zxwz => new(z, x, w, z);

    /// <summary>
    /// Gets the <c>zxww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zxww => new(z, x, w, w);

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
    /// Gets or sets the <c>zyxw</c> swizzle of this vector.
    /// </summary>
    public Float4 zyxw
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
    /// Gets the <c>zyyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyyw => new(z, y, y, w);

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
    /// Gets the <c>zyzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyzw => new(z, y, z, w);

    /// <summary>
    /// Gets or sets the <c>zywx</c> swizzle of this vector.
    /// </summary>
    public Float4 zywx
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
    public readonly Float4 zywy => new(z, y, w, y);

    /// <summary>
    /// Gets the <c>zywz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zywz => new(z, y, w, z);

    /// <summary>
    /// Gets the <c>zyww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zyww => new(z, y, w, w);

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
    /// Gets the <c>zzxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzxw => new(z, z, x, w);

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
    /// Gets the <c>zzyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzyw => new(z, z, y, w);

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
    /// Gets the <c>zzzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzzw => new(z, z, z, w);

    /// <summary>
    /// Gets the <c>zzwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzwx => new(z, z, w, x);

    /// <summary>
    /// Gets the <c>zzwy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzwy => new(z, z, w, y);

    /// <summary>
    /// Gets the <c>zzwz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzwz => new(z, z, w, z);

    /// <summary>
    /// Gets the <c>zzww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zzww => new(z, z, w, w);

    /// <summary>
    /// Gets the <c>zwxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwxx => new(z, w, x, x);

    /// <summary>
    /// Gets or sets the <c>zwxy</c> swizzle of this vector.
    /// </summary>
    public Float4 zwxy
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
    public readonly Float4 zwxz => new(z, w, x, z);

    /// <summary>
    /// Gets the <c>zwxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwxw => new(z, w, x, w);

    /// <summary>
    /// Gets or sets the <c>zwyx</c> swizzle of this vector.
    /// </summary>
    public Float4 zwyx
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
    public readonly Float4 zwyy => new(z, w, y, y);

    /// <summary>
    /// Gets the <c>zwyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwyz => new(z, w, y, z);

    /// <summary>
    /// Gets the <c>zwyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwyw => new(z, w, y, w);

    /// <summary>
    /// Gets the <c>zwzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwzx => new(z, w, z, x);

    /// <summary>
    /// Gets the <c>zwzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwzy => new(z, w, z, y);

    /// <summary>
    /// Gets the <c>zwzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwzz => new(z, w, z, z);

    /// <summary>
    /// Gets the <c>zwzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwzw => new(z, w, z, w);

    /// <summary>
    /// Gets the <c>zwwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwwx => new(z, w, w, x);

    /// <summary>
    /// Gets the <c>zwwy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwwy => new(z, w, w, y);

    /// <summary>
    /// Gets the <c>zwwz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwwz => new(z, w, w, z);

    /// <summary>
    /// Gets the <c>zwww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 zwww => new(z, w, w, w);

    /// <summary>
    /// Gets the <c>wxxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxxx => new(w, x, x, x);

    /// <summary>
    /// Gets the <c>wxxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxxy => new(w, x, x, y);

    /// <summary>
    /// Gets the <c>wxxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxxz => new(w, x, x, z);

    /// <summary>
    /// Gets the <c>wxxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxxw => new(w, x, x, w);

    /// <summary>
    /// Gets the <c>wxyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxyx => new(w, x, y, x);

    /// <summary>
    /// Gets the <c>wxyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxyy => new(w, x, y, y);

    /// <summary>
    /// Gets or sets the <c>wxyz</c> swizzle of this vector.
    /// </summary>
    public Float4 wxyz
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
    public readonly Float4 wxyw => new(w, x, y, w);

    /// <summary>
    /// Gets the <c>wxzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxzx => new(w, x, z, x);

    /// <summary>
    /// Gets or sets the <c>wxzy</c> swizzle of this vector.
    /// </summary>
    public Float4 wxzy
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
    public readonly Float4 wxzz => new(w, x, z, z);

    /// <summary>
    /// Gets the <c>wxzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxzw => new(w, x, z, w);

    /// <summary>
    /// Gets the <c>wxwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxwx => new(w, x, w, x);

    /// <summary>
    /// Gets the <c>wxwy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxwy => new(w, x, w, y);

    /// <summary>
    /// Gets the <c>wxwz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxwz => new(w, x, w, z);

    /// <summary>
    /// Gets the <c>wxww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wxww => new(w, x, w, w);

    /// <summary>
    /// Gets the <c>wyxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wyxx => new(w, y, x, x);

    /// <summary>
    /// Gets the <c>wyxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wyxy => new(w, y, x, y);

    /// <summary>
    /// Gets or sets the <c>wyxz</c> swizzle of this vector.
    /// </summary>
    public Float4 wyxz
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
    public readonly Float4 wyxw => new(w, y, x, w);

    /// <summary>
    /// Gets the <c>wyyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wyyx => new(w, y, y, x);

    /// <summary>
    /// Gets the <c>wyyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wyyy => new(w, y, y, y);

    /// <summary>
    /// Gets the <c>wyyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wyyz => new(w, y, y, z);

    /// <summary>
    /// Gets the <c>wyyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wyyw => new(w, y, y, w);

    /// <summary>
    /// Gets or sets the <c>wyzx</c> swizzle of this vector.
    /// </summary>
    public Float4 wyzx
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
    public readonly Float4 wyzy => new(w, y, z, y);

    /// <summary>
    /// Gets the <c>wyzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wyzz => new(w, y, z, z);

    /// <summary>
    /// Gets the <c>wyzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wyzw => new(w, y, z, w);

    /// <summary>
    /// Gets the <c>wywx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wywx => new(w, y, w, x);

    /// <summary>
    /// Gets the <c>wywy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wywy => new(w, y, w, y);

    /// <summary>
    /// Gets the <c>wywz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wywz => new(w, y, w, z);

    /// <summary>
    /// Gets the <c>wyww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wyww => new(w, y, w, w);

    /// <summary>
    /// Gets the <c>wzxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzxx => new(w, z, x, x);

    /// <summary>
    /// Gets or sets the <c>wzxy</c> swizzle of this vector.
    /// </summary>
    public Float4 wzxy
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
    public readonly Float4 wzxz => new(w, z, x, z);

    /// <summary>
    /// Gets the <c>wzxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzxw => new(w, z, x, w);

    /// <summary>
    /// Gets or sets the <c>wzyx</c> swizzle of this vector.
    /// </summary>
    public Float4 wzyx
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
    public readonly Float4 wzyy => new(w, z, y, y);

    /// <summary>
    /// Gets the <c>wzyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzyz => new(w, z, y, z);

    /// <summary>
    /// Gets the <c>wzyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzyw => new(w, z, y, w);

    /// <summary>
    /// Gets the <c>wzzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzzx => new(w, z, z, x);

    /// <summary>
    /// Gets the <c>wzzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzzy => new(w, z, z, y);

    /// <summary>
    /// Gets the <c>wzzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzzz => new(w, z, z, z);

    /// <summary>
    /// Gets the <c>wzzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzzw => new(w, z, z, w);

    /// <summary>
    /// Gets the <c>wzwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzwx => new(w, z, w, x);

    /// <summary>
    /// Gets the <c>wzwy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzwy => new(w, z, w, y);

    /// <summary>
    /// Gets the <c>wzwz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzwz => new(w, z, w, z);

    /// <summary>
    /// Gets the <c>wzww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wzww => new(w, z, w, w);

    /// <summary>
    /// Gets the <c>wwxx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwxx => new(w, w, x, x);

    /// <summary>
    /// Gets the <c>wwxy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwxy => new(w, w, x, y);

    /// <summary>
    /// Gets the <c>wwxz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwxz => new(w, w, x, z);

    /// <summary>
    /// Gets the <c>wwxw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwxw => new(w, w, x, w);

    /// <summary>
    /// Gets the <c>wwyx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwyx => new(w, w, y, x);

    /// <summary>
    /// Gets the <c>wwyy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwyy => new(w, w, y, y);

    /// <summary>
    /// Gets the <c>wwyz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwyz => new(w, w, y, z);

    /// <summary>
    /// Gets the <c>wwyw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwyw => new(w, w, y, w);

    /// <summary>
    /// Gets the <c>wwzx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwzx => new(w, w, z, x);

    /// <summary>
    /// Gets the <c>wwzy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwzy => new(w, w, z, y);

    /// <summary>
    /// Gets the <c>wwzz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwzz => new(w, w, z, z);

    /// <summary>
    /// Gets the <c>wwzw</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwzw => new(w, w, z, w);

    /// <summary>
    /// Gets the <c>wwwx</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwwx => new(w, w, w, x);

    /// <summary>
    /// Gets the <c>wwwy</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwwy => new(w, w, w, y);

    /// <summary>
    /// Gets the <c>wwwz</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwwz => new(w, w, w, z);

    /// <summary>
    /// Gets the <c>wwww</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 wwww => new(w, w, w, w);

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
    /// Gets or sets the <c>ra</c> swizzle of this vector.
    /// </summary>
    public Float2 ra
    {
        readonly get => new(x, w);
        set
        {
            x = value.x;
            w = value.y;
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
    /// Gets or sets the <c>ga</c> swizzle of this vector.
    /// </summary>
    public Float2 ga
    {
        readonly get => new(y, w);
        set
        {
            y = value.x;
            w = value.y;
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
    /// Gets or sets the <c>ba</c> swizzle of this vector.
    /// </summary>
    public Float2 ba
    {
        readonly get => new(z, w);
        set
        {
            z = value.x;
            w = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>ar</c> swizzle of this vector.
    /// </summary>
    public Float2 ar
    {
        readonly get => new(w, x);
        set
        {
            w = value.x;
            x = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>ag</c> swizzle of this vector.
    /// </summary>
    public Float2 ag
    {
        readonly get => new(w, y);
        set
        {
            w = value.x;
            y = value.y;
        }
    }

    /// <summary>
    /// Gets or sets the <c>ab</c> swizzle of this vector.
    /// </summary>
    public Float2 ab
    {
        readonly get => new(w, z);
        set
        {
            w = value.x;
            z = value.y;
        }
    }

    /// <summary>
    /// Gets the <c>aa</c> swizzle of this vector.
    /// </summary>
    public readonly Float2 aa => new(w, w);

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
    /// Gets the <c>rra</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rra => new(x, x, w);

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
    /// Gets or sets the <c>rga</c> swizzle of this vector.
    /// </summary>
    public Float3 rga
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
    /// Gets or sets the <c>rba</c> swizzle of this vector.
    /// </summary>
    public Float3 rba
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
    /// Gets the <c>rar</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 rar => new(x, w, x);

    /// <summary>
    /// Gets or sets the <c>rag</c> swizzle of this vector.
    /// </summary>
    public Float3 rag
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
    /// Gets or sets the <c>rab</c> swizzle of this vector.
    /// </summary>
    public Float3 rab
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
    /// Gets the <c>raa</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 raa => new(x, w, w);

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
    /// Gets or sets the <c>gra</c> swizzle of this vector.
    /// </summary>
    public Float3 gra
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
    /// Gets the <c>gga</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 gga => new(y, y, w);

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
    /// Gets or sets the <c>gba</c> swizzle of this vector.
    /// </summary>
    public Float3 gba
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
    /// Gets or sets the <c>gar</c> swizzle of this vector.
    /// </summary>
    public Float3 gar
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
    /// Gets the <c>gag</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 gag => new(y, w, y);

    /// <summary>
    /// Gets or sets the <c>gab</c> swizzle of this vector.
    /// </summary>
    public Float3 gab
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
    /// Gets the <c>gaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 gaa => new(y, w, w);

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
    /// Gets or sets the <c>bra</c> swizzle of this vector.
    /// </summary>
    public Float3 bra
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
    /// Gets or sets the <c>bga</c> swizzle of this vector.
    /// </summary>
    public Float3 bga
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
    /// Gets the <c>bba</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 bba => new(z, z, w);

    /// <summary>
    /// Gets or sets the <c>bar</c> swizzle of this vector.
    /// </summary>
    public Float3 bar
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
    /// Gets or sets the <c>bag</c> swizzle of this vector.
    /// </summary>
    public Float3 bag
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
    /// Gets the <c>bab</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 bab => new(z, w, z);

    /// <summary>
    /// Gets the <c>baa</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 baa => new(z, w, w);

    /// <summary>
    /// Gets the <c>arr</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 arr => new(w, x, x);

    /// <summary>
    /// Gets or sets the <c>arg</c> swizzle of this vector.
    /// </summary>
    public Float3 arg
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
    /// Gets or sets the <c>arb</c> swizzle of this vector.
    /// </summary>
    public Float3 arb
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
    /// Gets the <c>ara</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 ara => new(w, x, w);

    /// <summary>
    /// Gets or sets the <c>agr</c> swizzle of this vector.
    /// </summary>
    public Float3 agr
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
    /// Gets the <c>agg</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 agg => new(w, y, y);

    /// <summary>
    /// Gets or sets the <c>agb</c> swizzle of this vector.
    /// </summary>
    public Float3 agb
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
    /// Gets the <c>aga</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 aga => new(w, y, w);

    /// <summary>
    /// Gets or sets the <c>abr</c> swizzle of this vector.
    /// </summary>
    public Float3 abr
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
    /// Gets or sets the <c>abg</c> swizzle of this vector.
    /// </summary>
    public Float3 abg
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
    /// Gets the <c>abb</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 abb => new(w, z, z);

    /// <summary>
    /// Gets the <c>aba</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 aba => new(w, z, w);

    /// <summary>
    /// Gets the <c>aar</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 aar => new(w, w, x);

    /// <summary>
    /// Gets the <c>aag</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 aag => new(w, w, y);

    /// <summary>
    /// Gets the <c>aab</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 aab => new(w, w, z);

    /// <summary>
    /// Gets the <c>aaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float3 aaa => new(w, w, w);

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
    /// Gets the <c>rrra</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrra => new(x, x, x, w);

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
    /// Gets the <c>rrga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrga => new(x, x, y, w);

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
    /// Gets the <c>rrba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrba => new(x, x, z, w);

    /// <summary>
    /// Gets the <c>rrar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrar => new(x, x, w, x);

    /// <summary>
    /// Gets the <c>rrag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrag => new(x, x, w, y);

    /// <summary>
    /// Gets the <c>rrab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rrab => new(x, x, w, z);

    /// <summary>
    /// Gets the <c>rraa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rraa => new(x, x, w, w);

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
    /// Gets the <c>rgra</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgra => new(x, y, x, w);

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
    /// Gets the <c>rgga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgga => new(x, y, y, w);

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
    /// Gets or sets the <c>rgba</c> swizzle of this vector.
    /// </summary>
    public Float4 rgba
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
    /// Gets the <c>rgar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgar => new(x, y, w, x);

    /// <summary>
    /// Gets the <c>rgag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgag => new(x, y, w, y);

    /// <summary>
    /// Gets or sets the <c>rgab</c> swizzle of this vector.
    /// </summary>
    public Float4 rgab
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
    /// Gets the <c>rgaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rgaa => new(x, y, w, w);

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
    /// Gets the <c>rbra</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbra => new(x, z, x, w);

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
    /// Gets or sets the <c>rbga</c> swizzle of this vector.
    /// </summary>
    public Float4 rbga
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
    /// Gets the <c>rbba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbba => new(x, z, z, w);

    /// <summary>
    /// Gets the <c>rbar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbar => new(x, z, w, x);

    /// <summary>
    /// Gets or sets the <c>rbag</c> swizzle of this vector.
    /// </summary>
    public Float4 rbag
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
    /// Gets the <c>rbab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbab => new(x, z, w, z);

    /// <summary>
    /// Gets the <c>rbaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rbaa => new(x, z, w, w);

    /// <summary>
    /// Gets the <c>rarr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rarr => new(x, w, x, x);

    /// <summary>
    /// Gets the <c>rarg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rarg => new(x, w, x, y);

    /// <summary>
    /// Gets the <c>rarb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rarb => new(x, w, x, z);

    /// <summary>
    /// Gets the <c>rara</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rara => new(x, w, x, w);

    /// <summary>
    /// Gets the <c>ragr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ragr => new(x, w, y, x);

    /// <summary>
    /// Gets the <c>ragg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ragg => new(x, w, y, y);

    /// <summary>
    /// Gets or sets the <c>ragb</c> swizzle of this vector.
    /// </summary>
    public Float4 ragb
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
    /// Gets the <c>raga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 raga => new(x, w, y, w);

    /// <summary>
    /// Gets the <c>rabr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rabr => new(x, w, z, x);

    /// <summary>
    /// Gets or sets the <c>rabg</c> swizzle of this vector.
    /// </summary>
    public Float4 rabg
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
    /// Gets the <c>rabb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 rabb => new(x, w, z, z);

    /// <summary>
    /// Gets the <c>raba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 raba => new(x, w, z, w);

    /// <summary>
    /// Gets the <c>raar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 raar => new(x, w, w, x);

    /// <summary>
    /// Gets the <c>raag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 raag => new(x, w, w, y);

    /// <summary>
    /// Gets the <c>raab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 raab => new(x, w, w, z);

    /// <summary>
    /// Gets the <c>raaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 raaa => new(x, w, w, w);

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
    /// Gets the <c>grra</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grra => new(y, x, x, w);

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
    /// Gets the <c>grga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grga => new(y, x, y, w);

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
    /// Gets or sets the <c>grba</c> swizzle of this vector.
    /// </summary>
    public Float4 grba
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
    /// Gets the <c>grar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grar => new(y, x, w, x);

    /// <summary>
    /// Gets the <c>grag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 grag => new(y, x, w, y);

    /// <summary>
    /// Gets or sets the <c>grab</c> swizzle of this vector.
    /// </summary>
    public Float4 grab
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
    /// Gets the <c>graa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 graa => new(y, x, w, w);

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
    /// Gets the <c>ggra</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggra => new(y, y, x, w);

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
    /// Gets the <c>ggga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggga => new(y, y, y, w);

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
    /// Gets the <c>ggba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggba => new(y, y, z, w);

    /// <summary>
    /// Gets the <c>ggar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggar => new(y, y, w, x);

    /// <summary>
    /// Gets the <c>ggag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggag => new(y, y, w, y);

    /// <summary>
    /// Gets the <c>ggab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggab => new(y, y, w, z);

    /// <summary>
    /// Gets the <c>ggaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 ggaa => new(y, y, w, w);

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
    /// Gets or sets the <c>gbra</c> swizzle of this vector.
    /// </summary>
    public Float4 gbra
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
    /// Gets the <c>gbga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbga => new(y, z, y, w);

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
    /// Gets the <c>gbba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbba => new(y, z, z, w);

    /// <summary>
    /// Gets or sets the <c>gbar</c> swizzle of this vector.
    /// </summary>
    public Float4 gbar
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
    /// Gets the <c>gbag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbag => new(y, z, w, y);

    /// <summary>
    /// Gets the <c>gbab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbab => new(y, z, w, z);

    /// <summary>
    /// Gets the <c>gbaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gbaa => new(y, z, w, w);

    /// <summary>
    /// Gets the <c>garr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 garr => new(y, w, x, x);

    /// <summary>
    /// Gets the <c>garg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 garg => new(y, w, x, y);

    /// <summary>
    /// Gets or sets the <c>garb</c> swizzle of this vector.
    /// </summary>
    public Float4 garb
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
    /// Gets the <c>gara</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gara => new(y, w, x, w);

    /// <summary>
    /// Gets the <c>gagr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gagr => new(y, w, y, x);

    /// <summary>
    /// Gets the <c>gagg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gagg => new(y, w, y, y);

    /// <summary>
    /// Gets the <c>gagb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gagb => new(y, w, y, z);

    /// <summary>
    /// Gets the <c>gaga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gaga => new(y, w, y, w);

    /// <summary>
    /// Gets or sets the <c>gabr</c> swizzle of this vector.
    /// </summary>
    public Float4 gabr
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
    /// Gets the <c>gabg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gabg => new(y, w, z, y);

    /// <summary>
    /// Gets the <c>gabb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gabb => new(y, w, z, z);

    /// <summary>
    /// Gets the <c>gaba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gaba => new(y, w, z, w);

    /// <summary>
    /// Gets the <c>gaar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gaar => new(y, w, w, x);

    /// <summary>
    /// Gets the <c>gaag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gaag => new(y, w, w, y);

    /// <summary>
    /// Gets the <c>gaab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gaab => new(y, w, w, z);

    /// <summary>
    /// Gets the <c>gaaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 gaaa => new(y, w, w, w);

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
    /// Gets the <c>brra</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brra => new(z, x, x, w);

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
    /// Gets or sets the <c>brga</c> swizzle of this vector.
    /// </summary>
    public Float4 brga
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
    /// Gets the <c>brba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brba => new(z, x, z, w);

    /// <summary>
    /// Gets the <c>brar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brar => new(z, x, w, x);

    /// <summary>
    /// Gets or sets the <c>brag</c> swizzle of this vector.
    /// </summary>
    public Float4 brag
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
    /// Gets the <c>brab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 brab => new(z, x, w, z);

    /// <summary>
    /// Gets the <c>braa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 braa => new(z, x, w, w);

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
    /// Gets or sets the <c>bgra</c> swizzle of this vector.
    /// </summary>
    public Float4 bgra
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
    /// Gets the <c>bgga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgga => new(z, y, y, w);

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
    /// Gets the <c>bgba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgba => new(z, y, z, w);

    /// <summary>
    /// Gets or sets the <c>bgar</c> swizzle of this vector.
    /// </summary>
    public Float4 bgar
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
    /// Gets the <c>bgag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgag => new(z, y, w, y);

    /// <summary>
    /// Gets the <c>bgab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgab => new(z, y, w, z);

    /// <summary>
    /// Gets the <c>bgaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bgaa => new(z, y, w, w);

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
    /// Gets the <c>bbra</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbra => new(z, z, x, w);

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
    /// Gets the <c>bbga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbga => new(z, z, y, w);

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
    /// Gets the <c>bbba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbba => new(z, z, z, w);

    /// <summary>
    /// Gets the <c>bbar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbar => new(z, z, w, x);

    /// <summary>
    /// Gets the <c>bbag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbag => new(z, z, w, y);

    /// <summary>
    /// Gets the <c>bbab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbab => new(z, z, w, z);

    /// <summary>
    /// Gets the <c>bbaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bbaa => new(z, z, w, w);

    /// <summary>
    /// Gets the <c>barr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 barr => new(z, w, x, x);

    /// <summary>
    /// Gets or sets the <c>barg</c> swizzle of this vector.
    /// </summary>
    public Float4 barg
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
    /// Gets the <c>barb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 barb => new(z, w, x, z);

    /// <summary>
    /// Gets the <c>bara</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bara => new(z, w, x, w);

    /// <summary>
    /// Gets or sets the <c>bagr</c> swizzle of this vector.
    /// </summary>
    public Float4 bagr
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
    /// Gets the <c>bagg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bagg => new(z, w, y, y);

    /// <summary>
    /// Gets the <c>bagb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 bagb => new(z, w, y, z);

    /// <summary>
    /// Gets the <c>baga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 baga => new(z, w, y, w);

    /// <summary>
    /// Gets the <c>babr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 babr => new(z, w, z, x);

    /// <summary>
    /// Gets the <c>babg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 babg => new(z, w, z, y);

    /// <summary>
    /// Gets the <c>babb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 babb => new(z, w, z, z);

    /// <summary>
    /// Gets the <c>baba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 baba => new(z, w, z, w);

    /// <summary>
    /// Gets the <c>baar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 baar => new(z, w, w, x);

    /// <summary>
    /// Gets the <c>baag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 baag => new(z, w, w, y);

    /// <summary>
    /// Gets the <c>baab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 baab => new(z, w, w, z);

    /// <summary>
    /// Gets the <c>baaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 baaa => new(z, w, w, w);

    /// <summary>
    /// Gets the <c>arrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arrr => new(w, x, x, x);

    /// <summary>
    /// Gets the <c>arrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arrg => new(w, x, x, y);

    /// <summary>
    /// Gets the <c>arrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arrb => new(w, x, x, z);

    /// <summary>
    /// Gets the <c>arra</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arra => new(w, x, x, w);

    /// <summary>
    /// Gets the <c>argr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 argr => new(w, x, y, x);

    /// <summary>
    /// Gets the <c>argg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 argg => new(w, x, y, y);

    /// <summary>
    /// Gets or sets the <c>argb</c> swizzle of this vector.
    /// </summary>
    public Float4 argb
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
    /// Gets the <c>arga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arga => new(w, x, y, w);

    /// <summary>
    /// Gets the <c>arbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arbr => new(w, x, z, x);

    /// <summary>
    /// Gets or sets the <c>arbg</c> swizzle of this vector.
    /// </summary>
    public Float4 arbg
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
    /// Gets the <c>arbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arbb => new(w, x, z, z);

    /// <summary>
    /// Gets the <c>arba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arba => new(w, x, z, w);

    /// <summary>
    /// Gets the <c>arar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arar => new(w, x, w, x);

    /// <summary>
    /// Gets the <c>arag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arag => new(w, x, w, y);

    /// <summary>
    /// Gets the <c>arab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 arab => new(w, x, w, z);

    /// <summary>
    /// Gets the <c>araa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 araa => new(w, x, w, w);

    /// <summary>
    /// Gets the <c>agrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agrr => new(w, y, x, x);

    /// <summary>
    /// Gets the <c>agrg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agrg => new(w, y, x, y);

    /// <summary>
    /// Gets or sets the <c>agrb</c> swizzle of this vector.
    /// </summary>
    public Float4 agrb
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
    /// Gets the <c>agra</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agra => new(w, y, x, w);

    /// <summary>
    /// Gets the <c>aggr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aggr => new(w, y, y, x);

    /// <summary>
    /// Gets the <c>aggg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aggg => new(w, y, y, y);

    /// <summary>
    /// Gets the <c>aggb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aggb => new(w, y, y, z);

    /// <summary>
    /// Gets the <c>agga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agga => new(w, y, y, w);

    /// <summary>
    /// Gets or sets the <c>agbr</c> swizzle of this vector.
    /// </summary>
    public Float4 agbr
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
    /// Gets the <c>agbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agbg => new(w, y, z, y);

    /// <summary>
    /// Gets the <c>agbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agbb => new(w, y, z, z);

    /// <summary>
    /// Gets the <c>agba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agba => new(w, y, z, w);

    /// <summary>
    /// Gets the <c>agar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agar => new(w, y, w, x);

    /// <summary>
    /// Gets the <c>agag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agag => new(w, y, w, y);

    /// <summary>
    /// Gets the <c>agab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agab => new(w, y, w, z);

    /// <summary>
    /// Gets the <c>agaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 agaa => new(w, y, w, w);

    /// <summary>
    /// Gets the <c>abrr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abrr => new(w, z, x, x);

    /// <summary>
    /// Gets or sets the <c>abrg</c> swizzle of this vector.
    /// </summary>
    public Float4 abrg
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
    /// Gets the <c>abrb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abrb => new(w, z, x, z);

    /// <summary>
    /// Gets the <c>abra</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abra => new(w, z, x, w);

    /// <summary>
    /// Gets or sets the <c>abgr</c> swizzle of this vector.
    /// </summary>
    public Float4 abgr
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
    /// Gets the <c>abgg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abgg => new(w, z, y, y);

    /// <summary>
    /// Gets the <c>abgb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abgb => new(w, z, y, z);

    /// <summary>
    /// Gets the <c>abga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abga => new(w, z, y, w);

    /// <summary>
    /// Gets the <c>abbr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abbr => new(w, z, z, x);

    /// <summary>
    /// Gets the <c>abbg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abbg => new(w, z, z, y);

    /// <summary>
    /// Gets the <c>abbb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abbb => new(w, z, z, z);

    /// <summary>
    /// Gets the <c>abba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abba => new(w, z, z, w);

    /// <summary>
    /// Gets the <c>abar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abar => new(w, z, w, x);

    /// <summary>
    /// Gets the <c>abag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abag => new(w, z, w, y);

    /// <summary>
    /// Gets the <c>abab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abab => new(w, z, w, z);

    /// <summary>
    /// Gets the <c>abaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 abaa => new(w, z, w, w);

    /// <summary>
    /// Gets the <c>aarr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aarr => new(w, w, x, x);

    /// <summary>
    /// Gets the <c>aarg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aarg => new(w, w, x, y);

    /// <summary>
    /// Gets the <c>aarb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aarb => new(w, w, x, z);

    /// <summary>
    /// Gets the <c>aara</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aara => new(w, w, x, w);

    /// <summary>
    /// Gets the <c>aagr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aagr => new(w, w, y, x);

    /// <summary>
    /// Gets the <c>aagg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aagg => new(w, w, y, y);

    /// <summary>
    /// Gets the <c>aagb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aagb => new(w, w, y, z);

    /// <summary>
    /// Gets the <c>aaga</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aaga => new(w, w, y, w);

    /// <summary>
    /// Gets the <c>aabr</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aabr => new(w, w, z, x);

    /// <summary>
    /// Gets the <c>aabg</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aabg => new(w, w, z, y);

    /// <summary>
    /// Gets the <c>aabb</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aabb => new(w, w, z, z);

    /// <summary>
    /// Gets the <c>aaba</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aaba => new(w, w, z, w);

    /// <summary>
    /// Gets the <c>aaar</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aaar => new(w, w, w, x);

    /// <summary>
    /// Gets the <c>aaag</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aaag => new(w, w, w, y);

    /// <summary>
    /// Gets the <c>aaab</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aaab => new(w, w, w, z);

    /// <summary>
    /// Gets the <c>aaaa</c> swizzle of this vector.
    /// </summary>
    public readonly Float4 aaaa => new(w, w, w, w);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator +(Float4 left, Float4 right) => new(left.x + right.x, left.y + right.y, left.z + right.z, left.w + right.w);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator +(Float4 left, float right) => new(left.x + right, left.y + right, left.z + right, left.w + right);

    /// <summary>
    /// Adds two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator +(float left, Float4 right) => new(left + right.x, left + right.y, left + right.z, left + right.w);

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator -(Float4 left, Float4 right) => new(left.x - right.x, left.y - right.y, left.z - right.z, left.w - right.w);

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator -(Float4 left, float right) => new(left.x - right, left.y - right, left.z - right, left.w - right);

    /// <summary>
    /// Subtracts two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator -(float left, Float4 right) => new(left - right.x, left - right.y, left - right.z, left - right.w);

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator *(Float4 left, Float4 right) => new(left.x * right.x, left.y * right.y, left.z * right.z, left.w * right.w);

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator *(Float4 left, float right) => new(left.x * right, left.y * right, left.z * right, left.w * right);

    /// <summary>
    /// Multiplies two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator *(float left, Float4 right) => new(left * right.x, left * right.y, left * right.z, left * right.w);

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator /(Float4 left, Float4 right) => new(left.x / right.x, left.y / right.y, left.z / right.z, left.w / right.w);

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator /(Float4 left, float right) => new(left.x / right, left.y / right, left.z / right, left.w / right);

    /// <summary>
    /// Divides two values component-wise.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator /(float left, Float4 right) => new(left / right.x, left / right.y, left / right.z, left / right.w);

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator %(Float4 left, Float4 right) => new(left.x % right.x, left.y % right.y, left.z % right.z, left.w % right.w);

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator %(Float4 left, float right) => new(left.x % right, left.y % right, left.z % right, left.w % right);

    /// <summary>
    /// Computes the component-wise remainder of two values.
    /// </summary>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>The component-wise result.</returns>
    public static Float4 operator %(float left, Float4 right) => new(left % right.x, left % right.y, left % right.z, left % right.w);

    /// <summary>
    /// Negates every component of a vector.
    /// </summary>
    /// <param name="value">The vector to negate.</param>
    /// <returns>The component-wise negation of <paramref name="value"/>.</returns>
    public static Float4 operator -(Float4 value) => new(-value.x, -value.y, -value.z, -value.w);

    /// <summary>
    /// Converts a scalar to a <see cref="Float4"/> by replicating it into every component (HLSL scalar splat).
    /// </summary>
    /// <param name="value">The scalar to replicate.</param>
    public static implicit operator Float4(float value) => new(value);

    /// <summary>
    /// Converts a <see cref="Int4"/> to a <see cref="Float4"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator Float4(Int4 value) => new((float)value.x, (float)value.y, (float)value.z, (float)value.w);

    /// <summary>
    /// Converts a <see cref="UInt4"/> to a <see cref="Float4"/> by converting every component.
    /// </summary>
    /// <param name="value">The vector to convert.</param>
    public static explicit operator Float4(UInt4 value) => new((float)value.x, (float)value.y, (float)value.z, (float)value.w);

    /// <summary>
    /// Determines whether this vector is equal to another <see cref="Float4"/>.
    /// </summary>
    /// <param name="other">The vector to compare with.</param>
    /// <returns><see langword="true"/> if every component is equal; otherwise, <see langword="false"/>.</returns>
    public readonly bool Equals(Float4 other) => x.Equals(other.x) && y.Equals(other.y) && z.Equals(other.z) && w.Equals(other.w);

    /// <summary>
    /// Determines whether this vector is equal to the specified object.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="Float4"/> equal to this vector; otherwise, <see langword="false"/>.</returns>
    public override readonly bool Equals(object? obj) => obj is Float4 other && Equals(other);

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
