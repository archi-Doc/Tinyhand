// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Generic;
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

    // Gets the comparer of a dictionary whose static type does not expose it.
    internal static IEqualityComparer<TKey>? GetComparer<TKey, TValue>(IEnumerable<KeyValuePair<TKey, TValue>> source)
        where TKey : notnull
        => source switch
        {
            Dictionary<TKey, TValue> dictionary => dictionary.Comparer,
            ConcurrentDictionary<TKey, TValue> dictionary => dictionary.Comparer,
            _ => null,
        };
}
