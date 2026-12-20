namespace Aibou.World;

internal sealed class TransformHierarchy
{
    // Keep the common unparented case free of adjacency storage. Links use
    // slot + 1 so a zero-filled array represents an empty forest.
    private struct Links
    {
        internal int FirstChild;
        internal int Previous;
        internal int Next;
    }

    private Links[]? _links;
    internal int[] Parents { get; }

    internal TransformHierarchy(int capacity)
    {
        Parents = new int[capacity];
        Array.Fill(Parents, -1);
    }

    internal static int ResolveParent(EntityRegistry registry, EntityId child, EntityId parent)
    {
        if (!registry.IsValid(child) || (parent.IsValid && !registry.IsValid(parent)))
        {
            throw new InvalidOperationException("Parenting requires live entity identifiers.");
        }
        return parent.IsValid ? parent.SlotIndex : -1;
    }

    internal void Validate(int child, int parent)
    {
        // A leaf cannot already be an ancestor of a different node.
        if (parent != child && (_links is null || _links[child].FirstChild == 0))
        {
            return;
        }
        for (int ancestor = parent; ancestor >= 0; ancestor = Parents[ancestor])
        {
            if (ancestor == child)
            {
                throw new InvalidOperationException("Parenting would create a transform cycle.");
            }
        }
    }

    internal void Reparent(int child, int parent)
    {
        int old = Parents[child];
        if (old == parent)
        {
            return;
        }

        var links = _links ??= new Links[Parents.Length];
        ref Links node = ref links[child];
        if (old >= 0)
        {
            if (node.Previous == 0)
            {
                links[old].FirstChild = node.Next;
            }
            else
            {
                links[node.Previous - 1].Next = node.Next;
            }
            if (node.Next != 0)
            {
                links[node.Next - 1].Previous = node.Previous;
            }
        }

        Parents[child] = parent;
        node.Previous = 0;
        node.Next = 0;
        if (parent >= 0)
        {
            node.Next = links[parent].FirstChild;
            if (node.Next != 0)
            {
                links[node.Next - 1].Previous = child + 1;
            }
            links[parent].FirstChild = child + 1;
        }
    }

    internal int FirstChild(int slot) => _links is null ? -1 : _links[slot].FirstChild - 1;
    internal int NextSibling(int slot) => _links is null ? -1 : _links[slot].Next - 1;

    // Depth-first successor within one tree; each edge is traversed at most twice.
    internal int NextDescendant(int slot)
    {
        int child = FirstChild(slot);
        if (child >= 0)
        {
            return child;
        }
        while (Parents[slot] >= 0)
        {
            int next = _links![slot].Next;
            if (next != 0)
            {
                return next - 1;
            }
            slot = Parents[slot];
        }
        return -1;
    }

    internal void Clear(int count)
    {
        Array.Fill(Parents, -1, 0, count);
        if (_links is not null)
        {
            Array.Clear(_links, 0, count);
        }
    }
}
