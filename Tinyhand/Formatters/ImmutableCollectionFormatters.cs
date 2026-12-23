// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Tinyhand.IO;

#pragma warning disable SA1009 // Closing parenthesis should be spaced correctly

namespace Tinyhand.Formatters;

// Immutablearray<T>.Enumerator is 'not' IEnumerator<T>, can't use abstraction layer.
internal class ImmutableArrayFormatter<T> : ITinyhandFormatter<ImmutableArray<T>>
{
    public void Serialize(ref TinyhandWriter writer, ImmutableArray<T> value, TinyhandSerializerOptions options)
    {
        if (value.IsDefault)
        {
            writer.WriteNil();
        }
        else if (value.IsEmpty)
        {
            writer.WriteArrayHeader(0);
        }
        else
        {
            ITinyhandFormatter<T> formatter = options.Resolver.GetFormatter<T>();

            writer.WriteArrayHeader(value.Length);
            foreach (T item in value)
            {
                formatter.Serialize(ref writer, item, options);
            }
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref ImmutableArray<T> value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<T>(len);
            if (len == 0)
            {
                value = ImmutableArray<T>.Empty;
                return;
            }

            ITinyhandFormatter<T> formatter = options.Resolver.GetFormatter<T>();
            options.Security.IncrementDepth(ref reader);
            try
            {
                ImmutableArray<T>.Builder builder = ImmutableArray.CreateBuilder<T>(len);
                for (int i = 0; i < len; i++)
                {
                    builder.Add(formatter.Deserialize(ref reader, options)!);
                }

                value = builder.MoveToImmutable();
            }
            finally
            {
                reader.Depth--;
            }
        }
    }

    public ImmutableArray<T> Reconstruct(TinyhandSerializerOptions options)
    {// The default value of ImmutableArray<T> is not usable.
        return ImmutableArray<T>.Empty;
    }

    public ImmutableArray<T> Clone(ImmutableArray<T> value, TinyhandSerializerOptions options)
    {
        if (value.IsDefault)
        {
            return default;
        }

        var len = value.Length;
        if (len == 0)
        {
            return ImmutableArray<T>.Empty;
        }
        else
        {
            var formatter = options.Resolver.GetFormatter<T>();
            var builder = ImmutableArray.CreateBuilder<T>(len);
            for (int i = 0; i < len; i++)
            {
                builder.Add(formatter.Clone(value[i], options)!);
            }

            return builder.MoveToImmutable();
        }
    }
}

internal class ImmutableListFormatter<T> : ArrayCollectionFormatterBase<T, ImmutableList<T>.Enumerator, ImmutableList<T>>
{
    protected override ImmutableList<T> Complete(T[] intermediateCollection)
    {// The tree is built at once instead of being balanced for each element.
        return ImmutableList.Create(intermediateCollection);
    }

    protected override ImmutableList<T>.Enumerator GetSourceEnumerator(ImmutableList<T> source)
    {
        return source.GetEnumerator();
    }
}

internal class ImmutableDictionaryFormatter<TKey, TValue> : DictionaryFormatterBase<TKey, TValue, ImmutableDictionary<TKey, TValue>.Builder, ImmutableDictionary<TKey, TValue>.Enumerator, ImmutableDictionary<TKey, TValue>>
    where TKey : notnull
{
    protected override void Add(ImmutableDictionary<TKey, TValue>.Builder collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override ImmutableDictionary<TKey, TValue> Complete(ImmutableDictionary<TKey, TValue>.Builder intermediateCollection)
    {
        return intermediateCollection.ToImmutable();
    }

    protected override ImmutableDictionary<TKey, TValue>.Builder Create(ImmutableDictionary<TKey, TValue>? reuse, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data.
        return reuse is not null && !options.Security.HashCollisionResistant
            ? ImmutableDictionary.CreateBuilder(reuse.KeyComparer, reuse.ValueComparer)
            : ImmutableDictionary.CreateBuilder<TKey, TValue>(comparer);
    }

    protected override ImmutableDictionary<TKey, TValue>.Builder CreateForClone(ImmutableDictionary<TKey, TValue> source, int count, TinyhandSerializerOptions options)
    {
        return this.Create(source, count, options); // Keeps the comparers.
    }

    protected override ImmutableDictionary<TKey, TValue>.Enumerator GetSourceEnumerator(ImmutableDictionary<TKey, TValue> source)
    {
        return source.GetEnumerator();
    }
}

internal class ImmutableHashSetFormatter<T> : CollectionFormatterBase<T, ImmutableHashSet<T>.Builder, ImmutableHashSet<T>.Enumerator, ImmutableHashSet<T>>
{
    protected override void Add(ImmutableHashSet<T>.Builder collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.Add(value);
    }

    protected override ImmutableHashSet<T> Complete(ImmutableHashSet<T>.Builder intermediateCollection)
    {
        return intermediateCollection.ToImmutable();
    }

    protected override ImmutableHashSet<T>.Builder Create(int count, TinyhandSerializerOptions options)
    {
        return ImmutableHashSet.CreateBuilder<T>(options.Security.GetEqualityComparer<T>());
    }

    protected override ImmutableHashSet<T>.Builder CreateForClone(ImmutableHashSet<T> source, int count, TinyhandSerializerOptions options)
    {
        return this.CreateForDeserialize(source, count, options); // Keeps the comparer.
    }

    protected override ImmutableHashSet<T>.Builder CreateForDeserialize(ImmutableHashSet<T>? existing, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<T>(); // Rejects unsupported keys of untrusted data.
        return ImmutableHashSet.CreateBuilder<T>(existing is not null && !options.Security.HashCollisionResistant ? existing.KeyComparer : comparer);
    }

    protected override ImmutableHashSet<T>.Enumerator GetSourceEnumerator(ImmutableHashSet<T> source)
    {
        return source.GetEnumerator();
    }
}

internal class ImmutableSortedDictionaryFormatter<TKey, TValue> : DictionaryFormatterBase<TKey, TValue, ImmutableSortedDictionary<TKey, TValue>.Builder, ImmutableSortedDictionary<TKey, TValue>.Enumerator, ImmutableSortedDictionary<TKey, TValue>>
    where TKey : notnull
{
    protected override void Add(ImmutableSortedDictionary<TKey, TValue>.Builder collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override ImmutableSortedDictionary<TKey, TValue> Complete(ImmutableSortedDictionary<TKey, TValue>.Builder intermediateCollection)
    {
        return intermediateCollection.ToImmutable();
    }

    protected override ImmutableSortedDictionary<TKey, TValue>.Builder Create(ImmutableSortedDictionary<TKey, TValue>? reuse, int count, TinyhandSerializerOptions options)
        => ImmutableSortedDictionary.CreateBuilder(reuse?.KeyComparer, reuse?.ValueComparer);

    protected override ImmutableSortedDictionary<TKey, TValue>.Builder CreateForClone(ImmutableSortedDictionary<TKey, TValue> source, int count, TinyhandSerializerOptions options)
        => ImmutableSortedDictionary.CreateBuilder(source.KeyComparer, source.ValueComparer);

    protected override ImmutableSortedDictionary<TKey, TValue>.Enumerator GetSourceEnumerator(ImmutableSortedDictionary<TKey, TValue> source)
    {
        return source.GetEnumerator();
    }
}

internal class ImmutableSortedSetFormatter<T> : CollectionFormatterBase<T, ImmutableSortedSet<T>.Builder, ImmutableSortedSet<T>.Enumerator, ImmutableSortedSet<T>>
{
    protected override void Add(ImmutableSortedSet<T>.Builder collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.Add(value);
    }

    protected override ImmutableSortedSet<T> Complete(ImmutableSortedSet<T>.Builder intermediateCollection)
    {
        return intermediateCollection.ToImmutable();
    }

    protected override ImmutableSortedSet<T>.Builder Create(int count, TinyhandSerializerOptions options)
    {
        return ImmutableSortedSet.CreateBuilder<T>();
    }

    protected override ImmutableSortedSet<T>.Builder CreateForClone(ImmutableSortedSet<T> source, int count, TinyhandSerializerOptions options)
    {
        return ImmutableSortedSet.CreateBuilder<T>(source.KeyComparer);
    }

    protected override ImmutableSortedSet<T>.Builder CreateForDeserialize(ImmutableSortedSet<T>? existing, int count, TinyhandSerializerOptions options)
    {
        return ImmutableSortedSet.CreateBuilder<T>(existing?.KeyComparer);
    }

    protected override ImmutableSortedSet<T>.Enumerator GetSourceEnumerator(ImmutableSortedSet<T> source)
    {
        return source.GetEnumerator();
    }
}

// not best for performance(does not use ImmutableQueue<T>.Enumerator)
internal class ImmutableQueueFormatter<T> : ArrayCollectionFormatterBase<T, ImmutableQueue<T>>
{
    protected override ImmutableQueue<T> Complete(T[] intermediateCollection)
    {
        return ImmutableQueue.Create(intermediateCollection);
    }
}

// not best for performance(does not use ImmutableQueue<T>.Enumerator)
internal class ImmutableStackFormatter<T> : CollectionFormatterBase<T, T[], ImmutableStack<T>>
{
    protected override void Add(T[] collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection[collection.Length - 1 - index] = value;
    }

    protected override ImmutableStack<T> Complete(T[] intermediateCollection)
    {
        return ImmutableStack.Create(intermediateCollection);
    }

    protected override T[] Create(int count, TinyhandSerializerOptions options)
    {
        return count == 0 ? Array.Empty<T>() : new T[count];
    }
}

internal class InterfaceImmutableListFormatter<T> : ArrayCollectionFormatterBase<T, IImmutableList<T>>
{
    protected override IImmutableList<T> Complete(T[] intermediateCollection)
    {
        return ImmutableList.Create(intermediateCollection);
    }
}

internal class InterfaceImmutableDictionaryFormatter<TKey, TValue> : DictionaryFormatterBase<TKey, TValue, ImmutableDictionary<TKey, TValue>.Builder, IImmutableDictionary<TKey, TValue>>
    where TKey : notnull
{
    protected override void Add(ImmutableDictionary<TKey, TValue>.Builder collection, int index, TKey key, TValue value, TinyhandSerializerOptions options)
    {
        if (!collection.TryAdd(key, value) && options.Security.RejectDuplicateKeys)
        {
            throw new TinyhandException("Duplicate map key.");
        }
    }

    protected override IImmutableDictionary<TKey, TValue> Complete(ImmutableDictionary<TKey, TValue>.Builder intermediateCollection)
    {
        return intermediateCollection.ToImmutable();
    }

    protected override ImmutableDictionary<TKey, TValue>.Builder Create(IImmutableDictionary<TKey, TValue>? reuse, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<TKey>(); // Rejects unsupported keys of untrusted data.
        return reuse is ImmutableDictionary<TKey, TValue> dictionary && !options.Security.HashCollisionResistant
            ? ImmutableDictionary.CreateBuilder(dictionary.KeyComparer, dictionary.ValueComparer)
            : ImmutableDictionary.CreateBuilder<TKey, TValue>(comparer);
    }

    protected override ImmutableDictionary<TKey, TValue>.Builder CreateForClone(IImmutableDictionary<TKey, TValue> source, int count, TinyhandSerializerOptions options)
    {
        return this.Create(source, count, options); // Keeps the comparers.
    }
}

internal class InterfaceImmutableSetFormatter<T> : CollectionFormatterBase<T, ImmutableHashSet<T>.Builder, IImmutableSet<T>>
{
    protected override void Add(ImmutableHashSet<T>.Builder collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.Add(value);
    }

    protected override IImmutableSet<T> Complete(ImmutableHashSet<T>.Builder intermediateCollection)
    {
        return intermediateCollection.ToImmutable();
    }

    protected override ImmutableHashSet<T>.Builder Create(int count, TinyhandSerializerOptions options)
    {
        return ImmutableHashSet.CreateBuilder<T>(options.Security.GetEqualityComparer<T>());
    }

    protected override ImmutableHashSet<T>.Builder CreateForClone(IImmutableSet<T> source, int count, TinyhandSerializerOptions options)
    {
        return this.CreateForDeserialize(source, count, options); // Keeps the comparer.
    }

    protected override ImmutableHashSet<T>.Builder CreateForDeserialize(IImmutableSet<T>? existing, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<T>(); // Rejects unsupported keys of untrusted data.
        return ImmutableHashSet.CreateBuilder<T>(existing is ImmutableHashSet<T> set && !options.Security.HashCollisionResistant ? set.KeyComparer : comparer);
    }
}

internal class InterfaceImmutableQueueFormatter<T> : ArrayCollectionFormatterBase<T, IImmutableQueue<T>>
{
    protected override IImmutableQueue<T> Complete(T[] intermediateCollection)
    {
        return ImmutableQueue.Create(intermediateCollection);
    }
}

internal class InterfaceImmutableStackFormatter<T> : CollectionFormatterBase<T, T[], IImmutableStack<T>>
{
    protected override void Add(T[] collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection[collection.Length - 1 - index] = value;
    }

    protected override IImmutableStack<T> Complete(T[] intermediateCollection)
    {
        return ImmutableStack.Create(intermediateCollection);
    }

    protected override T[] Create(int count, TinyhandSerializerOptions options)
    {
        return count == 0 ? Array.Empty<T>() : new T[count];
    }
}
