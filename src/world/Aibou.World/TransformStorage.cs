using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Provides statically provisioned, contiguous storage for entity transforms and parent-child hierarchies.
/// </summary>
public sealed class TransformStorage
{
    private readonly TransformNode[] _nodes;
    private readonly byte[] _generations;
    private readonly int[] _freeList;
    private int _freeCount;
    private int _highWaterSlot;

    public int Capacity => _nodes.Length;
    public int ActiveCount => _nodes.Length - _freeCount;

    public TransformStorage(int capacity = 4096)
    {
        _nodes = new TransformNode[capacity];
        _generations = new byte[capacity];
        _freeList = new int[capacity];
        for (int i = 0; i < capacity; i++)
        {
            _generations[i] = 1;
            _freeList[i] = capacity - 1 - i;
            _nodes[i].ParentSlot = -1;
        }
        _freeCount = capacity;
        _highWaterSlot = 0;
    }

    public EntityId Allocate(in Transform initialLocal)
    {
        if (_freeCount == 0)
            throw new InvalidOperationException($"TransformStorage capacity ({_nodes.Length}) exhausted.");

        int slot = _freeList[--_freeCount];
        byte gen = _generations[slot];
        Matrix4x4 m = initialLocal.ToMatrix();
        _nodes[slot] = new TransformNode
        {
            Local = initialLocal,
            WorldMatrix = m,
            PreviousWorldMatrix = m,
            ParentSlot = -1,
            Dirty = true,
            Active = true
        };
        if (slot + 1 > _highWaterSlot) _highWaterSlot = slot + 1;
        return new EntityId(slot, gen);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsValid(EntityId id) =>
        id.IsValid && id.SlotIndex < _nodes.Length && _generations[id.SlotIndex] == id.Generation && _nodes[id.SlotIndex].Active;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref TransformNode GetNodeRef(EntityId id) => ref _nodes[id.SlotIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref TransformNode GetNodeBySlotRef(int slotIndex) => ref _nodes[slotIndex];

    public void SetParent(EntityId child, EntityId parent)
    {
        if (!IsValid(child)) return;
        int parentSlot = parent.IsValid && IsValid(parent) && parent.SlotIndex != child.SlotIndex
            ? parent.SlotIndex
            : -1;
        _nodes[child.SlotIndex].ParentSlot = parentSlot;
        _nodes[child.SlotIndex].Dirty = true;
    }

    public void Free(EntityId id)
    {
        if (!IsValid(id)) return;
        int slot = id.SlotIndex;
        // Detach any direct children cleanly
        for (int i = 0; i < _highWaterSlot; i++)
        {
            if (_nodes[i].Active && _nodes[i].ParentSlot == slot)
            {
                _nodes[i].ParentSlot = -1;
                _nodes[i].Dirty = true;
            }
        }
        _nodes[slot].Active = false;
        _nodes[slot].ParentSlot = -1;
        byte nextGen = (byte)(_generations[slot] + 1);
        if (nextGen == 0) nextGen = 1;
        _generations[slot] = nextGen;
        _freeList[_freeCount++] = slot;
    }

    /// <summary>
    /// Captures each active entity's previous world matrix and recomputes current world matrices across the transform hierarchy without managed allocations.
    /// </summary>
    public void PropagateWorldMatrices()
    {
        int limit = _highWaterSlot;
        for (int i = 0; i < limit; i++)
        {
            ref var node = ref _nodes[i];
            if (!node.Active) continue;
            node.PreviousWorldMatrix = node.WorldMatrix;
            if (node.ParentSlot < 0)
            {
                if (node.Dirty)
                {
                    node.WorldMatrix = node.Local.ToMatrix();
                    node.Dirty = false;
                }
            }
            else
            {
                node.WorldMatrix = ComputeWorldMatrix(i, depth: 0);
                node.Dirty = false;
            }
        }
    }

    private Matrix4x4 ComputeWorldMatrix(int slot, int depth)
    {
        ref var node = ref _nodes[slot];
        Matrix4x4 local = node.Local.ToMatrix();
        if (node.ParentSlot < 0 || depth > 32) return local;
        return local * ComputeWorldMatrix(node.ParentSlot, depth + 1);
    }
}
