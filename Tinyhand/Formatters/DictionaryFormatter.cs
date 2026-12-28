// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Tinyhand.IO;

#pragma warning disable SA1009 // Closing parenthesis should be spaced correctly

namespace Tinyhand.Formatters;

// unfortunately, can't use IDictionary<KVP> because supports IReadOnlyDictionary.
internal abstract class DictionaryFormatterBase<TKey, TValue, TIntermediate, TEnumerator, TDictionary> : ITinyhandFormatter<TDictionary>
    where TDictionary : IEnumerable<KeyValuePair<TKey, TValue>>
    where TEnumerator : IEnumerator<KeyValuePair<TKey, TValue>>
{
    // Array-backed sorted maps must not shift their existing contents for every adversarial input key.
    protected virtual bool SortOnDeserialize => false;

    protected virtual bool UseArcSortOrder => false;

    public void Serialize(ref TinyhandWriter writer, TDictionary? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            IFormatterResolver resolver = options.Resolver;
            ITinyhandFormatter<TKey> keyFormatter = resolver.GetFormatter<TKey>();
            ITinyhandFormatter<TValue> valueFormatter = resolver.GetFormatter<TValue>();

            if (this.GetSnapshot(value) is { } snapshot)
            {
                writer.WriteMapHeader(snapshot.Length);
                foreach (var item in snapshot)
                {
                    keyFormatter.Serialize(ref writer, item.Key, options);
                    valueFormatter.Serialize(ref writer, item.Value, options);
                }

                return;
            }

            int count;
            {
                var col = value as ICollection<KeyValuePair<TKey, TValue>>;
                if (col != null)
                {
                    count = col.Count;
                }
                else
                {
                    var col2 = value as IReadOnlyCollection<KeyValuePair<TKey, TValue>>;
                    if (col2 != null)
                    {
                        count = col2.Count;
                    }
                    else
                    {
                        throw new TinyhandException("DictionaryFormatterBase's TDictionary supports only ICollection<KVP> or IReadOnlyCollection<KVP>");
                    }
                }
            }

#pragma warning disable CS8714 // This runtime type check does not add a notnull constraint to the keys.
            if (value.GetType() == typeof(Dictionary<TKey, TValue>))
            {// The enumerator of an interface, such as IDictionary<TKey, TValue>, would be boxed.
                WriteEntries(ref writer, ((Dictionary<TKey, TValue>)(object)value).GetEnumerator(), count, keyFormatter, valueFormatter, options);
            }
#pragma warning restore CS8714
            else
            {
                WriteEntries(ref writer, this.GetSourceEnumerator(value), count, keyFormatter, valueFormatter, options);
            }
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref TDictionary? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
        }
        else
        {
            var resolver = options.Resolver;
            var keyFormatter = resolver.GetFormatter<TKey>();
            var valueFormatter = resolver.GetFormatter<TValue>();

            var len = reader.ReadMapHeaderOrEmptyArray();
            reader.ReserveCollectionStorage<KeyValuePair<TKey, TValue>>(len);
            var sortEntries = this.SortOnDeserialize && options.Security.SortBeforeInsertion && len > 1;
            if (sortEntries)
            {
                reader.ReserveCollectionStorage<CollectionSortEntry<KeyValuePair<TKey, TValue>>>(len);
            }

            TIntermediate dict;
            options.Security.IncrementDepth(ref reader);
            try
            {
                dict = this.Create(value, len, options);
                if (sortEntries)
                {
                    var entries = new CollectionSortEntry<KeyValuePair<TKey, TValue>>[len];
                    for (var i = 0; i < len; i++)
                    {
                        var key = keyFormatter.Deserialize(ref reader, options);
                        var v = valueFormatter.Deserialize(ref reader, options);
                        entries[i] = new(new(key!, v!), i);
                    }

                    CollectionSortHelper.Sort(entries, static x => x.Key, this.GetSortComparer(dict), this.UseArcSortOrder);
                    for (var i = 0; i < len; i++)
                    {
                        this.Add(dict, i, entries[i].Value.Key, entries[i].Value.Value, options);
                    }
                }
                else
                {
                    for (int i = 0; i < len; i++)
                    {
                        var key = keyFormatter.Deserialize(ref reader, options);
                        var v = valueFormatter.Deserialize(ref reader, options);
                        this.Add(dict, i, key!, v!, options);
                    }
                }
            }
            finally
            {
                reader.Depth--;
            }

            value = this.Complete(dict);
        }
    }

    public TDictionary Reconstruct(TinyhandSerializerOptions options)
    {
        return this.Complete(this.CreateForReconstruct(options));
    }

    public TDictionary? Clone(TDictionary? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            return default(TDictionary);
        }

        var resolver = options.Resolver;
        var keyFormatter = resolver.GetFormatter<TKey>();
        var valueFormatter = resolver.GetFormatter<TValue>();
        if (CollectionCloneHelper.CanCopy(keyFormatter) && CollectionCloneHelper.CanCopy(valueFormatter) && this.TryCopy(value, options, out var copy))
        {
            return copy;
        }

        if (this.GetSnapshot(value) is { } snapshot)
        {
            var clone = this.CreateForClone(value, snapshot.Length, options);
            for (var i = 0; i < snapshot.Length; i++)
            {
                this.Add(clone, i, keyFormatter.Clone(snapshot[i].Key, options)!, valueFormatter.Clone(snapshot[i].Value, options)!, options);
            }

            return this.Complete(clone);
        }

        int count;
        {
            var col = value as ICollection<KeyValuePair<TKey, TValue>>;
            if (col != null)
            {
                count = col.Count;
            }
            else
            {
                var col2 = value as IReadOnlyCollection<KeyValuePair<TKey, TValue>>;
                if (col2 != null)
                {
                    count = col2.Count;
                }
                else
                {
                    throw new TinyhandException("DictionaryFormatterBase's TDictionary supports only ICollection<KVP> or IReadOnlyCollection<KVP>");
                }
            }
        }

        var dict = this.CreateForClone(value, count, options);
        var index = 0;
        var e = this.GetSourceEnumerator(value);
        try
        {
            while (e.MoveNext())
            {
                var item = e.Current;
                this.Add(dict, index++, keyFormatter.Clone(item.Key, options)!, valueFormatter.Clone(item.Value, options)!, options);
            }
        }
        finally
        {
            e.Dispose();
        }

        if (index != count)
        {
            CollectionHelper.ThrowModified();
        }

        return this.Complete(dict);
    }

    // abstraction for serialize

    // A concurrent dictionary can change between reading its count and enumerating it, so it provides an atomic snapshot instead.
    protected virtual KeyValuePair<TKey, TValue>[]? GetSnapshot(TDictionary source) => null;

    // Copies all entries at once (they do not have to be cloned individually) if the dictionary supports it.
    protected virtual bool TryCopy(TDictionary source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out TDictionary copy)
    {
        copy = default;
        return false;
    }

    // A clone keeps the comparer of the source dictionary.
    protected virtual TIntermediate CreateForClone(TDictionary source, int count, TinyhandSerializerOptions options) => this.Create(default, count, options);

    // Some collections can use struct iterator, this is optimization path
    protected abstract TEnumerator GetSourceEnumerator(TDictionary source);

    // abstraction for deserialize
    protected virtual IComparer<TKey> GetSortComparer(TIntermediate collection) => Comparer<TKey>.Default;

    // A reused instance must be emptied: the result has the deserialized entries only (an initializer's entries must not survive).
    protected abstract TIntermediate Create(TDictionary? reuse, int count, TinyhandSerializerOptions options);

    protected virtual TIntermediate CreateForReconstruct(TinyhandSerializerOptions options) => this.Create(default, 0, options);

    protected abstract void Add(TIntermediate collection, int index, TKey key, TValue value, TinyhandSerializerOptions options);

    protected abstract TDictionary Complete(TIntermediate intermediateCollection);

    private static void WriteEntries<TSource>(ref TinyhandWriter writer, TSource e, int count, ITinyhandFormatter<TKey> keyFormatter, ITinyhandFormatter<TValue> valueFormatter, TinyhandSerializerOptions options)
        where TSource : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        writer.WriteMapHeader(count);
        try
        {
            while (e.MoveNext())
            {
                count--;
                KeyValuePair<TKey, TValue> item = e.Current;
                keyFormatter.Serialize(ref writer, item.Key, options);
                valueFormatter.Serialize(ref writer, item.Value, options);
            }
        }
        finally
        {
            e.Dispose();
        }

        if (count != 0)
        {// The header does not match the elements.
            CollectionHelper.ThrowModified();
        }
    }
}

internal abstract class DictionaryFormatterBase<TKey, TValue, TIntermediate, TDictionary> : DictionaryFormatterBase<TKey, TValue, TIntermediate, IEnumerator<KeyValuePair<TKey, TValue>>, TDictionary>
    where TDictionary : IEnumerable<KeyValuePair<TKey, TValue>>
{
    protected override IEnumerator<KeyValuePair<TKey, TValue>> GetSourceEnumerator(TDictionary source)
    {
        return source.GetEnumerator();
    }
}

internal abstract class DictionaryFormatterBase<TKey, TValue, TDictionary> : DictionaryFormatterBase<TKey, TValue, TDictionary, TDictionary>
    where TDictionary : IDictionary<TKey, TValue>
{
    protected override TDictionary Complete(TDictionary intermediateCollection)
    {
        return intermediateCollection;
    }
}

internal sealed class DictionaryFormatter<TKey, TValue> : DictionaryFormatterBase<TKey, TValue, Dictionary<TKey, TValue>, Dictionary<TKey, TValue>.Enumerator, Dictionary<TKey, TValue>>
    where TKey : notnull
{
    protected override void Add(Dictionary<TKey, TValue> collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override Dictionary<TKey, TValue> Complete(Dictionary<TKey, TValue> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override Dictionary<TKey, TValue> Create(Dictionary<TKey, TValue>? reuse, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data, even when reusing.
        if (reuse is not null && (!options.Security.HashCollisionResistant || ReferenceEquals(reuse.Comparer, comparer)))
        {
            reuse.Clear();
            reuse.EnsureCapacity(count); // Like the new instance below: a reused one must not grow step by step.
            return reuse;
        }

        return new Dictionary<TKey, TValue>(count, comparer);
    }

    protected override bool TryCopy(Dictionary<TKey, TValue> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out Dictionary<TKey, TValue> copy)
    {
        options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data, as Create() does.
        copy = new Dictionary<TKey, TValue>(source, source.Comparer);
        return true;
    }

    protected override Dictionary<TKey, TValue> CreateForClone(Dictionary<TKey, TValue> source, int count, TinyhandSerializerOptions options)
    {
        options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data, as Create() does.
        return new Dictionary<TKey, TValue>(count, source.Comparer);
    }

    protected override Dictionary<TKey, TValue>.Enumerator GetSourceEnumerator(Dictionary<TKey, TValue> source)
    {
        return source.GetEnumerator();
    }
}

internal sealed class GenericDictionaryFormatter<TKey, TValue, TDictionary> : DictionaryFormatterBase<TKey, TValue, TDictionary>
    where TDictionary : IDictionary<TKey, TValue>, new()
{
    private readonly Func<int, IEqualityComparer<TKey>, TDictionary> factory;
    private readonly bool supportsComparer;

    public GenericDictionaryFormatter(Func<int, IEqualityComparer<TKey>, TDictionary> factory, bool supportsComparer = true)
    {
        this.factory = factory ?? throw new ArgumentNullException(nameof(factory));
        this.supportsComparer = supportsComparer;
    }

    protected override void Add(TDictionary collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override TDictionary Create(TDictionary? reuse, int count, TinyhandSerializerOptions options)
    {
        var comparer = this.GetComparer(options); // Rejects unsupported keys of untrusted data, even when reusing.
        // Arbitrary IDictionary implementations do not expose their comparer. Recreate them
        // through the registered comparer-aware factory when their policy cannot be verified.
#pragma warning disable CS8714 // This runtime type check does not add a notnull constraint to arbitrary IDictionary keys.
        if (reuse is not null && (!options.Security.HashCollisionResistant ||
            (reuse is Dictionary<TKey, TValue> dictionary && ReferenceEquals(dictionary.Comparer, comparer))))
        {
            reuse.Clear();
            switch (reuse)
            {// Like the new instance below: a reused one must not grow step by step. The capacity of other types is unknown.
                case Dictionary<TKey, TValue> x:
                    x.EnsureCapacity(count);
                    break;

                case OrderedDictionary<TKey, TValue> x:
                    x.EnsureCapacity(count);
                    break;
            }

            return reuse;
        }
#pragma warning restore CS8714

        return this.CreateEmpty(count, comparer);
    }

    protected override TDictionary CreateForReconstruct(TinyhandSerializerOptions options) => this.factory(0, this.GetComparer(options));

    protected override TDictionary CreateForClone(TDictionary source, int count, TinyhandSerializerOptions options)
    {
        if (!options.Security.HashCollisionResistant)
        {// Keeps the comparer if the source exposes it.
#pragma warning disable CS8714 // This runtime type check does not add a notnull constraint to arbitrary IDictionary keys.
            switch (source)
            {
                case Dictionary<TKey, TValue> dictionary:
                    return this.CreateEmpty(count, dictionary.Comparer);

                case OrderedDictionary<TKey, TValue> dictionary:
                    return this.CreateEmpty(count, dictionary.Comparer);
            }
#pragma warning restore CS8714
        }

        return this.Create(default, count, options);
    }

    private IEqualityComparer<TKey> GetComparer(TinyhandSerializerOptions options)
    {
        if (options.Security.HashCollisionResistant && !this.supportsComparer)
        {
            throw new TinyhandException($"{typeof(TDictionary).FullName} does not have a comparer-aware factory for untrusted data.");
        }

        return options.Security.GetEqualityComparer<TKey>();
    }

    // The entries that the constructor of the type adds are not a part of the data.
    private TDictionary CreateEmpty(int count, IEqualityComparer<TKey> comparer)
    {
        var dictionary = this.factory(count, comparer);
        if (dictionary.Count != 0)
        {
            dictionary.Clear();
        }

        return dictionary;
    }
}

internal sealed class InterfaceDictionaryFormatter<TKey, TValue> : DictionaryFormatterBase<TKey, TValue, Dictionary<TKey, TValue>, IDictionary<TKey, TValue>>
    where TKey : notnull
{
    protected override KeyValuePair<TKey, TValue>[]? GetSnapshot(IDictionary<TKey, TValue> source) => source is ConcurrentDictionary<TKey, TValue> dictionary ? dictionary.ToArray() : null;

    protected override void Add(Dictionary<TKey, TValue> collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override Dictionary<TKey, TValue> Create(IDictionary<TKey, TValue>? reuse, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data, even when reusing.
        if (reuse is Dictionary<TKey, TValue> dictionary && (!options.Security.HashCollisionResistant || ReferenceEquals(dictionary.Comparer, comparer)))
        {
            dictionary.Clear();
            dictionary.EnsureCapacity(count);
            return dictionary;
        }

        return new Dictionary<TKey, TValue>(count, reuse is null || options.Security.HashCollisionResistant ? comparer : CollectionHelper.GetComparer(reuse) ?? comparer);
    }

    protected override Dictionary<TKey, TValue> CreateForClone(IDictionary<TKey, TValue> source, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data, as Create() does.
        return new Dictionary<TKey, TValue>(count, options.Security.HashCollisionResistant ? comparer : CollectionHelper.GetComparer(source) ?? comparer);
    }

    protected override IDictionary<TKey, TValue> Complete(Dictionary<TKey, TValue> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override bool TryCopy(IDictionary<TKey, TValue> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out IDictionary<TKey, TValue> copy)
    {
        var comparer = options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data, as Create() does.
        if (source is Dictionary<TKey, TValue> dictionary && (!options.Security.HashCollisionResistant || ReferenceEquals(dictionary.Comparer, comparer)))
        {// The same result as CreateForClone() and Add(), but the keys are not hashed again.
            copy = new Dictionary<TKey, TValue>(dictionary, dictionary.Comparer);
            return true;
        }

        copy = null;
        return false;
    }
}

internal sealed class SortedListFormatter<TKey, TValue> : DictionaryFormatterBase<TKey, TValue, SortedList<TKey, TValue>>
    where TKey : notnull
{
    protected override bool SortOnDeserialize => true;

    protected override IComparer<TKey> GetSortComparer(SortedList<TKey, TValue> collection) => collection.Comparer;

    protected override void Add(SortedList<TKey, TValue> collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override SortedList<TKey, TValue> Create(SortedList<TKey, TValue>? reuse, int count, TinyhandSerializerOptions options)
    {
        if (reuse is not null)
        {
            reuse.Clear();
            if (reuse.Capacity < count)
            {// Like the new instance below: a reused one must not grow step by step.
                reuse.Capacity = count;
            }

            return reuse;
        }

        return new SortedList<TKey, TValue>(count);
    }

    protected override SortedList<TKey, TValue> CreateForClone(SortedList<TKey, TValue> source, int count, TinyhandSerializerOptions options)
        => new SortedList<TKey, TValue>(count, source.Comparer);

    protected override bool TryCopy(SortedList<TKey, TValue> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out SortedList<TKey, TValue> copy)
    {// The constructor copies the keys and the values at once.
        copy = new SortedList<TKey, TValue>(source, source.Comparer);
        return true;
    }
}

internal sealed class SortedDictionaryFormatter<TKey, TValue> : DictionaryFormatterBase<TKey, TValue, SortedDictionary<TKey, TValue>, SortedDictionary<TKey, TValue>.Enumerator, SortedDictionary<TKey, TValue>>
    where TKey : notnull
{
    protected override void Add(SortedDictionary<TKey, TValue> collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override SortedDictionary<TKey, TValue> Complete(SortedDictionary<TKey, TValue> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override SortedDictionary<TKey, TValue> Create(SortedDictionary<TKey, TValue>? reuse, int count, TinyhandSerializerOptions options)
    {
        if (reuse is not null)
        {
            reuse.Clear();
            return reuse;
        }

        return new SortedDictionary<TKey, TValue>();
    }

    protected override SortedDictionary<TKey, TValue> CreateForClone(SortedDictionary<TKey, TValue> source, int count, TinyhandSerializerOptions options)
        => new SortedDictionary<TKey, TValue>(source.Comparer);

    protected override bool TryCopy(SortedDictionary<TKey, TValue> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out SortedDictionary<TKey, TValue> copy)
    {// The constructor copies the tree of a dictionary that has the same comparer, without comparing the keys.
        copy = new SortedDictionary<TKey, TValue>(source, source.Comparer);
        return true;
    }

    protected override SortedDictionary<TKey, TValue>.Enumerator GetSourceEnumerator(SortedDictionary<TKey, TValue> source)
    {
        return source.GetEnumerator();
    }
}

internal sealed class ReadOnlyDictionaryFormatter<TKey, TValue> : DictionaryFormatterBase<TKey, TValue, Dictionary<TKey, TValue>, ReadOnlyDictionary<TKey, TValue>>
    where TKey : notnull
{
    protected override void Add(Dictionary<TKey, TValue> collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override ReadOnlyDictionary<TKey, TValue> Complete(Dictionary<TKey, TValue> intermediateCollection)
    {
        return new ReadOnlyDictionary<TKey, TValue>(intermediateCollection);
    }

    protected override Dictionary<TKey, TValue> Create(ReadOnlyDictionary<TKey, TValue>? reuse, int count, TinyhandSerializerOptions options)
    {// A read-only dictionary cannot be reused.
        return new Dictionary<TKey, TValue>(count, options.Security.GetEqualityComparer<TKey>());
    }
}

internal sealed class InterfaceReadOnlyDictionaryFormatter<TKey, TValue> : DictionaryFormatterBase<TKey, TValue, Dictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue>>
    where TKey : notnull
{
    protected override KeyValuePair<TKey, TValue>[]? GetSnapshot(IReadOnlyDictionary<TKey, TValue> source) => source is ConcurrentDictionary<TKey, TValue> dictionary ? dictionary.ToArray() : null;

    protected override void Add(Dictionary<TKey, TValue> collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override IReadOnlyDictionary<TKey, TValue> Complete(Dictionary<TKey, TValue> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override Dictionary<TKey, TValue> Create(IReadOnlyDictionary<TKey, TValue>? reuse, int count, TinyhandSerializerOptions options)
    {// A read-only dictionary cannot be reused, but its comparer is kept.
        var comparer = options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data.
        return new Dictionary<TKey, TValue>(count, reuse is null || options.Security.HashCollisionResistant ? comparer : CollectionHelper.GetComparer(reuse) ?? comparer);
    }

    protected override Dictionary<TKey, TValue> CreateForClone(IReadOnlyDictionary<TKey, TValue> source, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data, as Create() does.
        return new Dictionary<TKey, TValue>(count, options.Security.HashCollisionResistant ? comparer : CollectionHelper.GetComparer(source) ?? comparer);
    }

    protected override bool TryCopy(IReadOnlyDictionary<TKey, TValue> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out IReadOnlyDictionary<TKey, TValue> copy)
    {
        var comparer = options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data, as Create() does.
        if (source is Dictionary<TKey, TValue> dictionary && (!options.Security.HashCollisionResistant || ReferenceEquals(dictionary.Comparer, comparer)))
        {// The same result as CreateForClone() and Add(), but the keys are not hashed again.
            copy = new Dictionary<TKey, TValue>(dictionary, dictionary.Comparer);
            return true;
        }

        copy = null;
        return false;
    }
}

internal sealed class ConcurrentDictionaryFormatter<TKey, TValue> : DictionaryFormatterBase<TKey, TValue, System.Collections.Concurrent.ConcurrentDictionary<TKey, TValue>>
    where TKey : notnull
{
    protected override KeyValuePair<TKey, TValue>[]? GetSnapshot(ConcurrentDictionary<TKey, TValue> source) => source.ToArray();

    protected override void Add(ConcurrentDictionary<TKey, TValue> collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override ConcurrentDictionary<TKey, TValue> Create(ConcurrentDictionary<TKey, TValue>? reuse, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data, even when reusing.
        if (reuse is not null && (!options.Security.HashCollisionResistant || ReferenceEquals(reuse.Comparer, comparer)))
        {
            reuse.Clear();
            return reuse;
        }

        // concurrent dictionary can't access defaultConcurrecyLevel so does not use count overload.
        return CreateWithCapacity(count, comparer);
    }

    protected override ConcurrentDictionary<TKey, TValue> CreateForClone(ConcurrentDictionary<TKey, TValue> source, int count, TinyhandSerializerOptions options)
    {
        options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data, as Create() does.
        return CreateWithCapacity(count, source.Comparer);
    }

    // The constructor with a capacity fixes the number of locks. The constructor with a collection reserves its count, and the locks still grow with the dictionary.
    private static ConcurrentDictionary<TKey, TValue> CreateWithCapacity(int count, IEqualityComparer<TKey> comparer)
        => new(new EmptyCollection(count), comparer);

    private sealed class EmptyCollection : IReadOnlyCollection<KeyValuePair<TKey, TValue>>
    {
        public EmptyCollection(int count) => this.Count = count;

        public int Count { get; }

        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)Array.Empty<KeyValuePair<TKey, TValue>>()).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }
}
