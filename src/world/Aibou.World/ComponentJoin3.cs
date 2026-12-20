namespace Aibou.World;

/// <summary>Allocation-free three-component join with optional inclusion and exclusion filters.</summary>
public readonly struct ComponentJoin<T1, T2, T3>
    where T1 : unmanaged
    where T2 : unmanaged
    where T3 : unmanaged
{
    private readonly EntityWorld _world;
    private readonly EntityRegistry _registry;
    private readonly ComponentTable<T1> _first;
    private readonly ComponentTable<T2> _second;
    private readonly ComponentTable<T3> _third;
    private readonly IComponentTable? _optional;
    private readonly IComponentTable? _optional2;
    private readonly IComponentTable? _excluded;
    private readonly IComponentTable? _excluded2;
    private readonly JoinIterationOrder _order;
    private readonly int _driver;

    internal ComponentJoin(
        EntityWorld world,
        EntityRegistry registry,
        ComponentTable<T1> first,
        ComponentTable<T2> second,
        ComponentTable<T3> third,
        JoinIterationOrder order,
        IComponentTable? optional = null,
        IComponentTable? excluded = null,
        IComponentTable? optional2 = null,
        IComponentTable? excluded2 = null)
    {
        _world = world;
        _registry = registry;
        _first = first;
        _second = second;
        _third = third;
        _optional = optional;
        _optional2 = optional2;
        _excluded = excluded;
        _excluded2 = excluded2;
        _order = order;
        _driver = first.Count <= second.Count
            ? first.Count <= third.Count ? 0 : 2
            : second.Count <= third.Count ? 1 : 2;
    }

    /// <summary>Adds a typed optional component to each matching row.</summary>
    public ComponentJoin<T1, T2, T3> WithOptional<TOptional>() where TOptional : unmanaged
    {
        WorldAccessGuard.CheckRead(_world, typeof(TOptional));
        if (_optional is not null && _optional2 is not null)
        {
            throw new InvalidOperationException("A join supports at most two optional component types.");
        }
        if (_optional is null)
        {
            return new ComponentJoin<T1, T2, T3>(
                _world, _registry, _first, _second, _third, _order,
                _world.Table<TOptional>(), _excluded, _optional2, _excluded2);
        }
        return new ComponentJoin<T1, T2, T3>(
            _world, _registry, _first, _second, _third, _order,
            _optional, _excluded, _world.Table<TOptional>(), _excluded2);
    }

    /// <summary>Excludes entities that have the specified component.</summary>
    public ComponentJoin<T1, T2, T3> Without<TExcluded>() where TExcluded : unmanaged
    {
        WorldAccessGuard.CheckRead(_world, typeof(TExcluded));
        if (_excluded is not null && _excluded2 is not null)
        {
            throw new InvalidOperationException("A join supports at most two excluded component types.");
        }
        if (_excluded is null)
        {
            return new ComponentJoin<T1, T2, T3>(
                _world, _registry, _first, _second, _third, _order,
                _optional, _world.Table<TExcluded>(), _optional2, _excluded2);
        }
        return new ComponentJoin<T1, T2, T3>(
            _world, _registry, _first, _second, _third, _order,
            _optional, _excluded, _optional2, _world.Table<TExcluded>());
    }

    /// <summary>Gets a value-type enumerator for this join.</summary>
    public Enumerator GetEnumerator() => new(this);

    /// <summary>Enumerates matching entities without allocating.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1034:Nested types should not be visible",
        Justification = "The allocation-free enumerator is scoped to its typed join API.")]
    public ref struct Enumerator
    {
        private readonly ComponentJoin<T1, T2, T3> _join;
        private int _nextSlot;
        private int _denseIndex;
        private Row _current;
        private readonly long _firstVersion;
        private readonly long _secondVersion;
        private readonly long _thirdVersion;
        private readonly long _optionalVersion;
        private readonly long _optional2Version;
        private readonly long _excludedVersion;
        private readonly long _excluded2Version;

        internal Enumerator(ComponentJoin<T1, T2, T3> join)
        {
            _join = join;
            _nextSlot = 0;
            _denseIndex = 0;
            _current = default;
            _firstVersion = join._first.StructuralVersion;
            _secondVersion = join._second.StructuralVersion;
            _thirdVersion = join._third.StructuralVersion;
            _optionalVersion = join._optional?.StructuralVersion ?? 0;
            _optional2Version = join._optional2?.StructuralVersion ?? 0;
            _excludedVersion = join._excluded?.StructuralVersion ?? 0;
            _excluded2Version = join._excluded2?.StructuralVersion ?? 0;
        }

        /// <summary>Gets the current joined entity and typed component references.</summary>
        public readonly Row Current => _current;

        /// <summary>Advances to the next joined entity.</summary>
        public bool MoveNext()
        {
            if (StructureChanged())
            {
                throw new InvalidOperationException("A component table changed structurally during join enumeration.");
            }

            if (_join._order == JoinIterationOrder.Deterministic)
            {
                while (_nextSlot < _join._registry.HighWaterSlot)
                {
                    if (_join._registry.TryGetLiveId(_nextSlot++, out EntityId id) && _join.Matches(id))
                    {
                        _current = new Row(
                            _join._first, _join._second, _join._third, id, _join._optional, _join._optional2);
                        return true;
                    }
                }
                return false;
            }

            ReadOnlySpan<EntityId> entities = _join._driver switch
            {
                0 => _join._first.Entities,
                1 => _join._second.Entities,
                _ => _join._third.Entities
            };
            while (_denseIndex < entities.Length)
            {
                EntityId id = entities[_denseIndex++];
                if (_join._registry.IsValid(id) && _join.Matches(id))
                {
                    _current = new Row(
                        _join._first, _join._second, _join._third, id, _join._optional, _join._optional2);
                    return true;
                }
            }
            return false;
        }

        private bool StructureChanged() =>
            _join._first.StructuralVersion != _firstVersion
            || _join._second.StructuralVersion != _secondVersion
            || _join._third.StructuralVersion != _thirdVersion
            || (_join._optional is not null && _join._optional.StructuralVersion != _optionalVersion)
            || (_join._optional2 is not null && _join._optional2.StructuralVersion != _optional2Version)
            || (_join._excluded is not null && _join._excluded.StructuralVersion != _excludedVersion)
            || (_join._excluded2 is not null && _join._excluded2.StructuralVersion != _excluded2Version);
    }

    /// <summary>A joined entity with writable and read-only accessors for the three required components.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1034:Nested types should not be visible",
        Justification = "The typed row references are scoped to their corresponding join API.")]
    public readonly struct Row
    {
        private readonly ComponentTable<T1> _first;
        private readonly ComponentTable<T2> _second;
        private readonly ComponentTable<T3> _third;
        private readonly IComponentTable? _optional;
        private readonly IComponentTable? _optional2;

        internal Row(
            ComponentTable<T1> first,
            ComponentTable<T2> second,
            ComponentTable<T3> third,
            EntityId entity,
            IComponentTable? optional,
            IComponentTable? optional2)
        {
            _first = first;
            _second = second;
            _third = third;
            Entity = entity;
            _optional = optional;
            _optional2 = optional2;
        }

        /// <summary>Gets the entity identifier for this row.</summary>
        public EntityId Entity { get; }
        /// <summary>Gets a writable reference to the first component.</summary>
        public ref T1 First => ref _first.GetRef(Entity);
        /// <summary>Gets a read-only reference to the first component.</summary>
        public ref readonly T1 ReadFirst => ref _first.GetReadOnlyRef(Entity);
        /// <summary>Gets a writable reference to the second component.</summary>
        public ref T2 Second => ref _second.GetRef(Entity);
        /// <summary>Gets a read-only reference to the second component.</summary>
        public ref readonly T2 ReadSecond => ref _second.GetReadOnlyRef(Entity);
        /// <summary>Gets a writable reference to the third component.</summary>
        public ref T3 Third => ref _third.GetRef(Entity);
        /// <summary>Gets a read-only reference to the third component.</summary>
        public ref readonly T3 ReadThird => ref _third.GetReadOnlyRef(Entity);

        /// <summary>Reports whether the optional component exists on this entity.</summary>
        public bool HasOptional<TOptional>() where TOptional : unmanaged =>
            GetOptionalTable<TOptional>() is ComponentTable<TOptional> table && table.Has(Entity);

        /// <summary>Gets a writable reference to an optional component; throws when it is not configured or absent.</summary>
        public ref TOptional GetOptional<TOptional>() where TOptional : unmanaged
        {
            if (GetOptionalTable<TOptional>() is not ComponentTable<TOptional> table)
            {
                throw new InvalidOperationException($"Optional component {typeof(TOptional).Name} was not configured for this join.");
            }
            return ref table.GetRef(Entity);
        }

        /// <summary>Gets a read-only reference to an optional component; throws when it is not configured or absent.</summary>
        public ref readonly TOptional GetOptionalReadOnly<TOptional>() where TOptional : unmanaged
        {
            if (GetOptionalTable<TOptional>() is not ComponentTable<TOptional> table)
            {
                throw new InvalidOperationException($"Optional component {typeof(TOptional).Name} was not configured for this join.");
            }
            return ref table.GetReadOnlyRef(Entity);
        }

        private ComponentTable<TOptional>? GetOptionalTable<TOptional>() where TOptional : unmanaged =>
            _optional as ComponentTable<TOptional> ?? _optional2 as ComponentTable<TOptional>;
    }

    private bool Matches(EntityId id) =>
        _first.Has(id)
        && _second.Has(id)
        && _third.Has(id)
        && (_excluded is null || !_excluded.Has(id))
        && (_excluded2 is null || !_excluded2.Has(id));
}
