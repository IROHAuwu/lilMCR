using System.Collections.Generic;

namespace liltoon_MCR
{
    // Comparer for dictionaries keyed by a packed edge, (smaller index << 32) | larger index.
    // The default 64-bit hash is high ^ low, so the edges between neighboring vertices of a mesh share a few hash codes
    // and lookups turn into linear searches. Multiplying first spreads them. Only the hash changes, not the contents
    // or the enumeration order (insertion order while nothing is removed).
    public sealed class MacaronEdgeKeyComparer : IEqualityComparer<ulong>, IEqualityComparer<long>
    {
        public static readonly MacaronEdgeKeyComparer Instance = new MacaronEdgeKeyComparer();

        public bool Equals(ulong a, ulong b) { return a == b; }
        public bool Equals(long a, long b) { return a == b; }

        public int GetHashCode(ulong key)
        {
            return unchecked((int)((key * 0x9E3779B97F4A7C15UL) >> 32));
        }

        public int GetHashCode(long key) { return GetHashCode(unchecked((ulong)key)); }
    }
}
