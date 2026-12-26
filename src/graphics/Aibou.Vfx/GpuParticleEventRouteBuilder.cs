using System.Numerics;
using Aibou.Shaders;
using Aibou.Vfx.Shaders;

namespace Aibou.Vfx;

/// <summary>Fluent configuration for one GPU particle event route's child spawn properties.</summary>
public sealed class GpuParticleEventRouteBuilder
{
    private uint _spawnCount = 1u;
    private float _inheritVelocity;
    private float _lifetimeMin = 0.5f;
    private float _lifetimeMax = 1.0f;
    private float _speedMin = 0.5f;
    private float _speedMax = 1.5f;
    private float _sizeMin = 4f;
    private float _sizeMax = 4f;
    private Vector4 _color = Vector4.One;
    private float _angularVelocityMin;
    private float _angularVelocityMax;

    internal GpuParticleEventRouteBuilder() { }

    /// <summary>Sets the number of child particles requested per triggering event.</summary>
    public GpuParticleEventRouteBuilder Count(uint count)
    {
        ArgumentOutOfRangeException.ThrowIfZero(count);
        _spawnCount = count;
        return this;
    }

    /// <summary>Sets the fraction of the parent event velocity inherited by each child.</summary>
    public GpuParticleEventRouteBuilder InheritVelocity(float factor)
    {
        if (!float.IsFinite(factor))
        {
            throw new ArgumentOutOfRangeException(nameof(factor));
        }
        _inheritVelocity = factor;
        return this;
    }

    /// <summary>Sets the child particle lifetime range in seconds.</summary>
    public GpuParticleEventRouteBuilder Lifetime(float minimum, float maximum)
    {
        ValidateRange(minimum, maximum, allowZero: false, nameof(minimum), nameof(maximum));
        _lifetimeMin = minimum;
        _lifetimeMax = maximum;
        return this;
    }

    /// <summary>Sets the random radial emission speed range added to inherited velocity.</summary>
    public GpuParticleEventRouteBuilder Speed(float minimum, float maximum)
    {
        ValidateRange(minimum, maximum, allowZero: true, nameof(minimum), nameof(maximum));
        _speedMin = minimum;
        _speedMax = maximum;
        return this;
    }

    /// <summary>Sets the child particle sprite diameter range.</summary>
    public GpuParticleEventRouteBuilder Size(float minimum, float maximum)
    {
        ValidateRange(minimum, maximum, allowZero: true, nameof(minimum), nameof(maximum));
        _sizeMin = minimum;
        _sizeMax = maximum;
        return this;
    }

    /// <summary>Sets the initial linear RGBA color for spawned child particles.</summary>
    public GpuParticleEventRouteBuilder Color(Vector4 color)
    {
        _color = color;
        return this;
    }

    /// <summary>Sets the child angular velocity range in radians per second.</summary>
    public GpuParticleEventRouteBuilder AngularVelocity(float minimum, float maximum)
    {
        if (!float.IsFinite(minimum)) { throw new ArgumentOutOfRangeException(nameof(minimum)); }
        if (!float.IsFinite(maximum) || maximum < minimum) { throw new ArgumentOutOfRangeException(nameof(maximum)); }
        _angularVelocityMin = minimum;
        _angularVelocityMax = maximum;
        return this;
    }

    internal GpuEventRouteDesc Build(VfxParticleEventKind kind, uint targetPoolIndex) => new()
    {
        EventKind = (uint)kind,
        TargetPoolIndex = targetPoolIndex,
        SpawnCount = _spawnCount,
        InheritVelocity = _inheritVelocity,
        LifetimeMin = _lifetimeMin,
        LifetimeMax = _lifetimeMax,
        SpeedMin = _speedMin,
        SpeedMax = _speedMax,
        Color = new Float4(_color.X, _color.Y, _color.Z, _color.W),
        SizeMin = _sizeMin,
        SizeMax = _sizeMax,
        AngularVelocityMin = _angularVelocityMin,
        AngularVelocityMax = _angularVelocityMax
    };

    private static void ValidateRange(float minimum, float maximum, bool allowZero, string minName, string maxName)
    {
        if (!float.IsFinite(minimum) || (allowZero ? minimum < 0f : minimum <= 0f))
        {
            throw new ArgumentOutOfRangeException(minName);
        }
        if (!float.IsFinite(maximum) || maximum < minimum)
        {
            throw new ArgumentOutOfRangeException(maxName);
        }
    }
}
