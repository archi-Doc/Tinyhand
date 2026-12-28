// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Tinyhand.Formatters;

internal static class CollectionHelper
{
    /// <summary>
    /// Reports that the number of the enumerated elements differs from the count that was read before.
    /// </summary>
    [DoesNotReturn]
    internal static void ThrowModified()
        => throw new TinyhandException("The collection was modified while it was being serialized or cloned.");

    // Checks the lengths of a multi-dimensional array as the runtime does when it creates the array, and compares them with the number of the elements.
    internal static bool IsValidShape(ReadOnlySpan<int> lengths, int count)
    {
        ulong product = 1;
        foreach (var x in lengths)
        {// A negative length is larger than Array.MaxLength as uint. The product must fit in 32 bits at every step, even if a later length is 0.
            if ((uint)x > (uint)Array.MaxLength || (product *= (uint)x) > uint.MaxValue)
            {
                return false;
            }
        }

        return product == (ulong)count;
    }

    // Gets the comparer of a dictionary whose static type does not expose it.
    internal static IEqualityComparer<TKey>? GetComparer<TKey, TValue>(IEnumerable<KeyValuePair<TKey, TValue>> source)
        where TKey : notnull
        => source switch
        {
            Dictionary<TKey, TValue> dictionary => dictionary.Comparer,
            ConcurrentDictionary<TKey, TValue> dictionary => dictionary.Comparer,
            OrderedDictionary<TKey, TValue> dictionary => dictionary.Comparer,
            FrozenDictionary<TKey, TValue> dictionary => dictionary.Comparer,
            ImmutableDictionary<TKey, TValue> dictionary => dictionary.KeyComparer,
            _ => null,
        };

    // Gets the comparer of a set whose static type does not expose it.
    internal static IEqualityComparer<T>? GetComparer<T>(IEnumerable<T> source)
        => source switch
        {
            HashSet<T> set => set.Comparer,
            FrozenSet<T> set => set.Comparer,
            ImmutableHashSet<T> set => set.KeyComparer,
            _ => null,
        };
}
