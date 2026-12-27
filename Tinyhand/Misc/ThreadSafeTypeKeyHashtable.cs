// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;

#pragma warning disable SA1202 // Elements should be ordered by access
#pragma warning disable SA1214 // Readonly fields should appear before non-readonly fields

namespace Tinyhand;

/// <summary>
/// A thread-safe dictionary with <see cref="Type"/> keys that is optimized for reading. Reading does not lock. Entries cannot be removed or replaced.
/// </summary>
/// <typeparam name="TValue">The type of the values.</typeparam>
public class ThreadSafeTypeKeyHashtable<TValue>
{
    private const int MaxCapacity = 1 << 30;

    private Entry[] buckets;
    private int size; // only use in writer lock

    private readonly Lock writerLock = new();
    private readonly float loadFactor;

    // IEqualityComparer.Equals is overhead if key only Type, don't use it.
    //// readonly IEqualityComparer<TKey> comparer;

    /// <summary>
    /// Initializes a new instance of the <see cref="ThreadSafeTypeKeyHashtable{TValue}"/> class.
    /// </summary>
    /// <param name="capacity">The expected number of entries.</param>
    /// <param name="loadFactor">The average number of entries per bucket at which the table grows.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="loadFactor"/> is not greater than 0.</exception>
    public ThreadSafeTypeKeyHashtable(int capacity = 4, float loadFactor = 0.75f)
    {
        if (!(loadFactor > 0))
        {// Zero, negative, or NaN.
            throw new ArgumentOutOfRangeException(nameof(loadFactor));
        }

        var tableSize = CalculateCapacity(capacity, loadFactor);
        this.buckets = new Entry[tableSize];
        this.loadFactor = loadFactor;
    }

    /// <summary>
    /// Adds an entry if the key does not exist.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the entry was added; <see langword="false"/> if the key already exists.</returns>
    public bool TryAdd(Type key, TValue value)
    {
        return this.TryAddInternal(key, null, value, out _);
    }

    /// <summary>
    /// Adds an entry if the key does not exist.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="valueFactory">The function that creates the value. It is called inside a lock, and only if the key does not exist.</param>
    /// <returns><see langword="true"/> if the entry was added; <see langword="false"/> if the key already exists.</returns>
    public bool TryAdd(Type key, Func<Type, TValue> valueFactory)
    {
        return this.TryAddInternal(key, valueFactory, default!, out _);
    }

    private bool TryAddInternal(Type key, Func<Type, TValue>? valueFactory, TValue value, out TValue resultingValue)
    {// The value is used if the factory is null.
        using (this.writerLock.EnterScope())
        {
            if (valueFactory is not null)
            {// The factory may add other entries to this table, so it is called before a slot is chosen.
                if (this.TryGetValue(key, out var existingValue))
                {
                    resultingValue = existingValue;
                    return false;
                }

                value = valueFactory(key);
            }

            var nextCapacity = CalculateCapacity(this.size + 1, this.loadFactor);

            if (this.buckets.Length < nextCapacity)
            {
                // rehash
                var nextBucket = new Entry[nextCapacity];
                for (int i = 0; i < this.buckets.Length; i++)
                {
                    Entry? e = this.buckets[i];
                    while (e != null)
                    {
                        var newEntry = new Entry(e.Key, e.Value, e.Hash);

                        // Pass the entry's own key: using the key being added would make an existing
                        // entry with that key abort the insertion and drop this entry.
                        this.AddToBuckets(nextBucket, newEntry.Key, newEntry, default!, out resultingValue);
                        e = e.Next;
                    }
                }

                // add entry(if failed to add, only do resize)
                var successAdd = this.AddToBuckets(nextBucket, key, null, value, out resultingValue);

                // replace field(threadsafe for read)
                System.Threading.Volatile.Write(ref this.buckets, nextBucket);

                if (successAdd)
                {
                    this.size++;
                }

                return successAdd;
            }
            else
            {
                // add entry(insert last is thread safe for read)
                var successAdd = this.AddToBuckets(this.buckets, key, null, value, out resultingValue);
                if (successAdd)
                {
                    this.size++;
                }

                return successAdd;
            }
        }
    }

    private bool AddToBuckets(Entry[] buckets, Type newKey, Entry? newEntryOrNull, TValue value, out TValue resultingValue)
    {
        var h = (newEntryOrNull != null) ? newEntryOrNull.Hash : newKey.GetHashCode();
        if (buckets[h & (buckets.Length - 1)] == null)
        {
            if (newEntryOrNull != null)
            {
                resultingValue = newEntryOrNull.Value;
                System.Threading.Volatile.Write(ref buckets[h & (buckets.Length - 1)], newEntryOrNull);
            }
            else
            {
                resultingValue = value;
                System.Threading.Volatile.Write(ref buckets[h & (buckets.Length - 1)], new Entry(newKey, resultingValue, h));
            }
        }
        else
        {
            Entry searchLastEntry = buckets[h & (buckets.Length - 1)];
            while (true)
            {
                if (searchLastEntry.Key == newKey)
                {
                    resultingValue = searchLastEntry.Value;
                    return false;
                }

                if (searchLastEntry.Next == null)
                {
                    if (newEntryOrNull != null)
                    {
                        resultingValue = newEntryOrNull.Value;
                        System.Threading.Volatile.Write(ref searchLastEntry.Next!, newEntryOrNull);
                    }
                    else
                    {
                        resultingValue = value;
                        System.Threading.Volatile.Write(ref searchLastEntry.Next!, new Entry(newKey, resultingValue, h));
                    }

                    break;
                }

                searchLastEntry = searchLastEntry.Next;
            }
        }

        return true;
    }

    /// <summary>
    /// Tries to get a value.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value, or the default value if the key does not exist.</param>
    /// <returns><see langword="true"/> if the key exists; otherwise, <see langword="false"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetValue(Type key, [MaybeNullWhen(false)] out TValue value)
    {
        Entry[] table = this.buckets;
        var hash = key.GetHashCode();
        Entry? entry = table[hash & (table.Length - 1)];

        while (entry != null)
        {
            if (entry.Key == key)
            {
                value = entry.Value;
                return true;
            }

            entry = entry.Next;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Gets a value, or adds an entry if the key does not exist.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="valueFactory">The function that creates the value. It is called inside a lock, and only if the key does not exist.</param>
    /// <returns>The existing or the new value.</returns>
    public TValue GetOrAdd(Type key, Func<Type, TValue> valueFactory)
    {
        TValue? v;
        if (this.TryGetValue(key, out v))
        {
            return v;
        }

        this.TryAddInternal(key, valueFactory, default!, out v);
        return v;
    }

    /// <summary>
    /// Gets a copy of the keys.
    /// </summary>
    public Type[] Keys
    {
        get
        {
            using var scope = this.writerLock.EnterScope(); // The size must match the entries.
            var table = this.buckets;
            var size = this.size;
            var keys = new Type[size];

            var j = 0;
            for (var i = 0; i < table.Length; i++)
            {
                var entry = table[i];
                while (entry is not null)
                {
                    if (j >= size)
                    {
                        break;
                    }

                    keys[j++] = entry.Key;
                    entry = entry.Next;
                }
            }

            return keys;
        }
    }

    /// <summary>
    /// Gets a copy of the values.
    /// </summary>
    public TValue[] Values
    {
        get
        {
            using var scope = this.writerLock.EnterScope(); // The size must match the entries.
            var table = this.buckets;
            var size = this.size;
            var values = new TValue[size];

            var j = 0;
            for (var i = 0; i < table.Length; i++)
            {
                var entry = table[i];
                while (entry is not null)
                {
                    if (j >= size)
                    {
                        break;
                    }

                    values[j++] = entry.Value;
                    entry = entry.Next;
                }
            }

            return values;
        }
    }

    /// <summary>
    /// Copies the entries to a new array.
    /// </summary>
    /// <returns>The entries.</returns>
    public KeyValuePair<Type, TValue>[] ToArray()
    {
        using var scope = this.writerLock.EnterScope(); // The size must match the entries.
        var table = this.buckets;
        var size = this.size;
        var kv = new KeyValuePair<Type, TValue>[size];

        var j = 0;
        for (var i = 0; i < table.Length; i++)
        {
            var entry = table[i];
            while (entry is not null)
            {
                if (j >= size)
                {
                    break;
                }

                kv[j++] = new(entry.Key, entry.Value);
                entry = entry.Next;
            }
        }

        return kv;
    }

    private static int CalculateCapacity(int collectionSize, float loadFactor)
    {
        var initialCapacity = (int)(((float)collectionSize) / loadFactor);
        var capacity = 1;
        while (capacity < initialCapacity && capacity < MaxCapacity)
        {
            capacity <<= 1;
        }

        if (capacity < 8)
        {
            return 8;
        }

        return capacity;
    }

    private class Entry
    {
        public Entry(Type key, TValue value, int hash)
        {
            this.Key = key;
            this.Value = value;
            this.Hash = hash;
        }

#pragma warning disable SA1401 // Fields should be private
        internal Type Key;
        internal TValue Value;
        internal int Hash;
        internal Entry? Next;
#pragma warning restore SA1401 // Fields should be private
    }
}
