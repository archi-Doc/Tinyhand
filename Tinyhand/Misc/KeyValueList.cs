// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Collections.Generic;

namespace Tinyhand;

/// <summary>
/// A list of key-value pairs that is serialized as a map. Unlike a dictionary, it keeps the order of the pairs, and allows duplicate keys and null keys.
/// </summary>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <typeparam name="TValue">The type of the values.</typeparam>
public class KeyValueList<TKey, TValue> : List<KeyValuePair<TKey, TValue>>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="KeyValueList{TKey, TValue}"/> class that is empty.
    /// </summary>
    public KeyValueList()
        : base()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="KeyValueList{TKey, TValue}"/> class that is empty.
    /// </summary>
    /// <param name="capacity">The number of pairs that can be added without allocating memory again.</param>
    public KeyValueList(int capacity)
        : base(capacity)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="KeyValueList{TKey, TValue}"/> class with the pairs of another collection.
    /// </summary>
    /// <param name="collection">The pairs to copy.</param>
    public KeyValueList(IEnumerable<KeyValuePair<TKey, TValue>> collection)
        : base(collection)
    {
    }
}
