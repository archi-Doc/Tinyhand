// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arc.Collections;
using Tinyhand.IO;
using Tinyhand.Resolvers;

#pragma warning disable SA1009 // Closing parenthesis should be spaced correctly

namespace Tinyhand.Formatters;

internal sealed class Utf16HashtableFormatter<T> : ITinyhandFormatter<Utf16Hashtable<T>>
{
    public void Serialize(ref TinyhandWriter writer, Utf16Hashtable<T>? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
            return;
        }

        ITinyhandFormatter<T> valueFormatter = options.Resolver.GetFormatter<T>();
        var pairs = value.ToKeyValuePairs();
        writer.WriteMapHeader(pairs.Length);
        foreach (var x in pairs)
        {
            writer.Write(x.Key);
            valueFormatter.Serialize(ref writer, x.Value, options);
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref Utf16Hashtable<T>? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (options.Security.HashCollisionResistant)
        {
            throw new TinyhandException("Utf16Hashtable does not support hash collision resistant deserialization. Use Dictionary<string, T> for untrusted data.");
        }

        if (reader.TryReadNil())
        {
        }
        else
        {
            ITinyhandFormatter<T> valueFormatter = options.Resolver.GetFormatter<T>();
            var count = reader.ReadMapHeaderOrEmptyArray();
            reader.ReserveCollectionStorage<KeyValuePair<string, T>>(count);
            options.Security.IncrementDepth(ref reader);
            try
            {
                if (value is null)
                {
                    value = new();
                }
                else
                {
                    value.Clear();
                }

                for (var i = 0; i < count; i++)
                {
                    var key = reader.ReadString() ?? string.Empty;
                    var v = valueFormatter.Deserialize(ref reader, options);
                    if (v is null && !typeof(T).IsValueType)
                    {// A null value of Nullable<T> is kept.
                        v = valueFormatter.Reconstruct(options);
                    }

                    if (options.Security.RejectDuplicateKeys)
                    {
                        if (!value.TryAdd(key, v!))
                        {
                            throw new TinyhandException("Duplicate map key.");
                        }
                    }
                    else
                    {
                        value.AddOrUpdate(key, v!);
                    }
                }
            }
            finally
            {
                reader.Depth--;
            }
        }
    }

    public Utf16Hashtable<T> Reconstruct(TinyhandSerializerOptions options)
    {
        return new();
    }

    public Utf16Hashtable<T>? Clone(Utf16Hashtable<T>? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            return default;
        }

        ITinyhandFormatter<T> valueFormatter = options.Resolver.GetFormatter<T>();
        var pairs = value.ToKeyValuePairs();

        var table = new Utf16Hashtable<T>(); // The capacity changes the order of the entries, and therefore the serialized data.
        foreach (var x in pairs)
        {
            table.TryAdd(x.Key, valueFormatter.Clone(x.Value, options)!);
        }

        return table;
    }
}

internal sealed class ArrayFormatter<T> : ITinyhandFormatter<T[]>
{
    internal static readonly ArrayFormatter<T> Instance = new();

    public void Serialize(ref TinyhandWriter writer, T[]? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            ITinyhandFormatter<T> formatter = options.Resolver.GetFormatter<T>();

            writer.WriteArrayHeader(value.Length);

            for (int i = 0; i < value.Length; i++)
            {
                formatter.Serialize(ref writer, value[i], options);
            }
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref T[]? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
        }
        else
        {
            ITinyhandFormatter<T> formatter = options.Resolver.GetFormatter<T>();

            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<T>(len);
            options.Security.IncrementDepth(ref reader);
            try
            {
                value = len == 0 ? Array.Empty<T>() : new T[len];
                for (int i = 0; i < value.Length; i++)
                {
                    var element = formatter.Deserialize(ref reader, options);
                    value[i] = element is null && !typeof(T).IsValueType ? formatter.Reconstruct(options) : element!; // A null element of Nullable<T>[] is kept.
                }
            }
            finally
            {
                reader.Depth--;
            }
        }
    }

    public T[] Reconstruct(TinyhandSerializerOptions options)
    {
        return Array.Empty<T>();
    }

    public T[]? Clone(T[]? value, TinyhandSerializerOptions options) => value == null ? null : CollectionCloneHelper.Clone<T>(value, options);
}

internal sealed class ByteMemoryFormatter : ITinyhandFormatter<Memory<byte>>
{
    public static readonly ByteMemoryFormatter Instance = new();

    private ByteMemoryFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, Memory<byte> value, TinyhandSerializerOptions options)
    {
        writer.Write(value.Span);
    }

    public void Deserialize(ref TinyhandReader reader, ref Memory<byte> value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        value = new Memory<byte>(reader.ReadBytesToArray());
    }

    public Memory<byte> Reconstruct(TinyhandSerializerOptions options)
    {
        return Memory<byte>.Empty;
    }

    public Memory<byte> Clone(Memory<byte> value, TinyhandSerializerOptions options)
        => new Memory<byte>(value.ToArray());
}

internal sealed class ByteReadOnlyMemoryFormatter : ITinyhandFormatter<ReadOnlyMemory<byte>>
{
    public static readonly ByteReadOnlyMemoryFormatter Instance = new ByteReadOnlyMemoryFormatter();

    private ByteReadOnlyMemoryFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, ReadOnlyMemory<byte> value, TinyhandSerializerOptions options)
    {
        writer.Write(value.Span);
    }

    public void Deserialize(ref TinyhandReader reader, ref ReadOnlyMemory<byte> value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        value = new ReadOnlyMemory<byte>(reader.ReadBytesToArray());
    }

    public ReadOnlyMemory<byte> Reconstruct(TinyhandSerializerOptions options)
    {
        return ReadOnlyMemory<byte>.Empty;
    }

    public ReadOnlyMemory<byte> Clone(ReadOnlyMemory<byte> value, TinyhandSerializerOptions options)
        => new ReadOnlyMemory<byte>(value.ToArray());
}

internal sealed class CharMemoryFormatter : ITinyhandFormatter<Memory<char>>
{
    public static readonly CharMemoryFormatter Instance = new();

    private CharMemoryFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, Memory<char> value, TinyhandSerializerOptions options)
        => Builtin.SerializeCharSpan(ref writer, value.Span);

    public void Deserialize(ref TinyhandReader reader, ref Memory<char> value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
            value = Memory<char>.Empty;
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<char>(len);
            var array = new char[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadChar();
            }

            value = new Memory<char>(array);
        }
    }

    public Memory<char> Reconstruct(TinyhandSerializerOptions options)
    {
        return Memory<char>.Empty;
    }

    public Memory<char> Clone(Memory<char> value, TinyhandSerializerOptions options)
        => new Memory<char>(value.ToArray());
}

internal sealed class CharReadOnlyMemoryFormatter : ITinyhandFormatter<ReadOnlyMemory<char>>
{
    public static readonly CharReadOnlyMemoryFormatter Instance = new();

    private CharReadOnlyMemoryFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, ReadOnlyMemory<char> value, TinyhandSerializerOptions options)
        => Builtin.SerializeCharSpan(ref writer, value.Span);

    public void Deserialize(ref TinyhandReader reader, ref ReadOnlyMemory<char> value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
            value = ReadOnlyMemory<char>.Empty;
        }
        else
        {
            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<char>(len);
            var array = new char[len];
            var span = array.AsSpan();
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = reader.ReadChar();
            }

            value = new ReadOnlyMemory<char>(array);
        }
    }

    public ReadOnlyMemory<char> Reconstruct(TinyhandSerializerOptions options)
    {
        return ReadOnlyMemory<char>.Empty;
    }

    public ReadOnlyMemory<char> Clone(ReadOnlyMemory<char> value, TinyhandSerializerOptions options)
        => new ReadOnlyMemory<char>(value.ToArray());
}

internal sealed class ByteReadOnlySequenceFormatter : ITinyhandFormatter<ReadOnlySequence<byte>>
{
    public static readonly ByteReadOnlySequenceFormatter Instance = new ByteReadOnlySequenceFormatter();

    private ByteReadOnlySequenceFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, ReadOnlySequence<byte> value, TinyhandSerializerOptions options)
    {
        writer.WriteBinHeader(checked((int)value.Length));
        foreach (ReadOnlyMemory<byte> segment in value)
        {
            writer.WriteRaw(segment.Span);
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref ReadOnlySequence<byte> value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        value = new ReadOnlySequence<byte>(reader.ReadBytesToArray());
    }

    public ReadOnlySequence<byte> Reconstruct(TinyhandSerializerOptions options)
    {
        return ReadOnlySequence<byte>.Empty;
    }

    public ReadOnlySequence<byte> Clone(ReadOnlySequence<byte> value, TinyhandSerializerOptions options) => new ReadOnlySequence<byte>(value.ToArray());
}

internal sealed class ByteArraySegmentFormatter : ITinyhandFormatter<ArraySegment<byte>>
{
    public static readonly ByteArraySegmentFormatter Instance = new ByteArraySegmentFormatter();

    private ByteArraySegmentFormatter()
    {
    }

    public void Serialize(ref TinyhandWriter writer, ArraySegment<byte> value, TinyhandSerializerOptions options)
    {
        if (value.Array == null)
        {
            writer.WriteNil();
        }
        else
        {
            writer.Write(value);
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref ArraySegment<byte> value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
        }
        else
        {
            value = new ArraySegment<byte>(reader.ReadBytesToArray());
        }
    }

    public ArraySegment<byte> Reconstruct(TinyhandSerializerOptions options)
    {
        return ArraySegment<byte>.Empty;
    }

    public ArraySegment<byte> Clone(ArraySegment<byte> value, TinyhandSerializerOptions options) => value.Array is null ? default : new ArraySegment<byte>(value.ToArray());
}

internal sealed class MemoryFormatter<T> : ITinyhandFormatter<Memory<T>>
{
    public void Serialize(ref TinyhandWriter writer, Memory<T> value, TinyhandSerializerOptions options)
    {
        var formatter = options.Resolver.GetFormatter<ReadOnlyMemory<T>>();
        formatter.Serialize(ref writer, value, options);
    }

    public void Deserialize(ref TinyhandReader reader, ref Memory<T> value, TinyhandSerializerOptions options)
    {
        value = CollectionCloneHelper.DeserializeArray<T>(ref reader, options);
    }

    public Memory<T> Reconstruct(TinyhandSerializerOptions options)
    {
        return Memory<T>.Empty;
    }

    public Memory<T> Clone(Memory<T> value, TinyhandSerializerOptions options) => CollectionCloneHelper.Clone<T>(value.Span, options);
}

internal sealed class ReadOnlyMemoryFormatter<T> : ITinyhandFormatter<ReadOnlyMemory<T>>
{
    public void Serialize(ref TinyhandWriter writer, ReadOnlyMemory<T> value, TinyhandSerializerOptions options)
    {
        ITinyhandFormatter<T> formatter = options.Resolver.GetFormatter<T>();
        if (CollectionCloneHelper.CanCopy(formatter) &&
            MemoryMarshal.TryGetArray(value, out var segment) &&
            segment.Array is { } array &&
            segment.Count == array.Length &&
            array.GetType() == typeof(T[]) &&
            BuiltinResolver.Instance.TryGetFormatter<T[]>() is { } arrayFormatter)
        {// The formatter of the array writes primitive types much faster, but it does not use a formatter of T that replaces the built-in one.
            arrayFormatter.Serialize(ref writer, array, options);
            return;
        }

        var span = value.Span;
        writer.WriteArrayHeader(span.Length);

        for (int i = 0; i < span.Length; i++)
        {
            formatter.Serialize(ref writer, span[i], options);
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref ReadOnlyMemory<T> value, TinyhandSerializerOptions options)
    {
        value = CollectionCloneHelper.DeserializeArray<T>(ref reader, options);
    }

    public ReadOnlyMemory<T> Reconstruct(TinyhandSerializerOptions options)
    {
        return ReadOnlyMemory<T>.Empty;
    }

    public ReadOnlyMemory<T> Clone(ReadOnlyMemory<T> value, TinyhandSerializerOptions options) => CollectionCloneHelper.Clone(value.Span, options);
}

internal sealed class ReadOnlySequenceFormatter<T> : ITinyhandFormatter<ReadOnlySequence<T>>
{
    public void Serialize(ref TinyhandWriter writer, ReadOnlySequence<T> value, TinyhandSerializerOptions options)
    {
        ITinyhandFormatter<T> formatter = options.Resolver.GetFormatter<T>();

        writer.WriteArrayHeader(checked((int)value.Length));
        foreach (ReadOnlyMemory<T> segment in value)
        {
            ReadOnlySpan<T> span = segment.Span;
            for (int i = 0; i < span.Length; i++)
            {
                formatter.Serialize(ref writer, span[i], options);
            }
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref ReadOnlySequence<T> value, TinyhandSerializerOptions options)
    {
        value = new ReadOnlySequence<T>(CollectionCloneHelper.DeserializeArray<T>(ref reader, options) ?? Array.Empty<T>());
    }

    public ReadOnlySequence<T> Reconstruct(TinyhandSerializerOptions options)
    {
        return ReadOnlySequence<T>.Empty;
    }

    public ReadOnlySequence<T> Clone(ReadOnlySequence<T> value, TinyhandSerializerOptions options) => new(CollectionCloneHelper.Clone(in value, options));
}

internal sealed class ArraySegmentFormatter<T> : ITinyhandFormatter<ArraySegment<T>>
{
    public void Serialize(ref TinyhandWriter writer, ArraySegment<T> value, TinyhandSerializerOptions options)
    {
        if (value.Array == null)
        {
            writer.WriteNil();
        }
        else
        {
            var formatter = options.Resolver.GetFormatter<ReadOnlyMemory<T>>(); // Memory<T> does not accept an array of a derived type.
            formatter.Serialize(ref writer, new ReadOnlyMemory<T>(value.Array, value.Offset, value.Count), options);
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref ArraySegment<T> value, TinyhandSerializerOptions options)
    {
        if (reader.TryReadNil())
        {
        }
        else
        {
            var array = CollectionCloneHelper.DeserializeArray<T>(ref reader, options);
            value = array == null ? ArraySegment<T>.Empty : new ArraySegment<T>(array);
        }
    }

    public ArraySegment<T> Reconstruct(TinyhandSerializerOptions options)
    {
        return ArraySegment<T>.Empty;
    }

    public ArraySegment<T> Clone(ArraySegment<T> value, TinyhandSerializerOptions options)
    {
        return value.Array is null ? default : new ArraySegment<T>(CollectionCloneHelper.Clone<T>(new ReadOnlySpan<T>(value.Array, value.Offset, value.Count), options));
    }
}

// List<T> is popular format, should avoid abstraction.
internal sealed class ListFormatter<T> : ITinyhandFormatter<List<T>>
{
    public void Serialize(ref TinyhandWriter writer, List<T>? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            ITinyhandFormatter<T> formatter = options.Resolver.GetFormatter<T>();

            var c = value.Count;
            writer.WriteArrayHeader(c);

            for (int i = 0; i < c; i++)
            {
                formatter.Serialize(ref writer, value[i], options);
            }
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref List<T>? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
        }
        else
        {
            ITinyhandFormatter<T> formatter = options.Resolver.GetFormatter<T>();

            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<T>(len);
            options.Security.IncrementDepth(ref reader);
            try
            {
                if (value is null)
                {
                    value = new List<T>((int)len);
                }
                else
                {
                    value.Clear();
                    value.EnsureCapacity(len); // Like the new list above: a reused one must not grow step by step.
                }

                for (int i = 0; i < len; i++)
                {
                    value.Add(formatter.Deserialize(ref reader, options)!);
                }
            }
            finally
            {
                reader.Depth--;
            }
        }
    }

    public List<T> Reconstruct(TinyhandSerializerOptions options)
    {
        return new List<T>();
    }

    public List<T>? Clone(List<T>? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            return default;
        }
        else
        {
            var formatter = options.Resolver.GetFormatter<T>();
            if (CollectionCloneHelper.CanCopy(formatter))
            {
                return new List<T>(value);
            }

            var len = value.Count;
            var list = new List<T>(len);
            for (int i = 0; i < len; i++)
            {
                list.Add(formatter.Clone(value[i], options)!);
            }

            return list;
        }
    }
}

internal abstract class CollectionFormatterBase<TElement, TIntermediate, TEnumerator, TCollection> : ITinyhandFormatter<TCollection>
    where TCollection : IEnumerable<TElement>
    where TEnumerator : IEnumerator<TElement>
{
    public void Serialize(ref TinyhandWriter writer, TCollection? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            ITinyhandFormatter<TElement> formatter = options.Resolver.GetFormatter<TElement>();

            // Optimize iteration(array is fastest)
            if (this.TryGetSpan(value, out var span))
            {
                writer.WriteArrayHeader(span.Length);

                foreach (TElement item in span)
                {
                    formatter.Serialize(ref writer, item, options);
                }
            }
            else
            {
                // knows count or not.
                var seqCount = this.GetCount(value);
                if (value.GetType() == typeof(HashSet<TElement>))
                {// The enumerator of an interface, such as ISet<T>, would be boxed.
                    var set = (HashSet<TElement>)(object)value;
                    WriteElements(ref writer, set.GetEnumerator(), set.Count, formatter, options);
                }
                else if (seqCount != null)
                {
                    WriteElements(ref writer, this.GetSourceEnumerator(value), seqCount.Value, formatter, options);
                }
                else
                {
                    var scratchWriter = writer.CreateWithSameSettings();
                    try
                    {
                        var count = 0;
                        using (var e = this.GetSourceEnumerator(value))
                        {
                            while (e.MoveNext())
                            {
                                count++;
                                formatter.Serialize(ref scratchWriter, e.Current, options);
                            }
                        }

                        writer.WriteArrayHeader(count);
                        writer.WriteRaw(scratchWriter.FlushAndGetReadOnlySequence());
                    }
                    finally
                    {
                        scratchWriter.Dispose();
                    }
                }
            }
        }
    }

    public virtual void Deserialize(ref TinyhandReader reader, ref TCollection? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
        }
        else
        {
            ITinyhandFormatter<TElement> formatter = options.Resolver.GetFormatter<TElement>();

            var len = reader.ReadArrayHeader();
            reader.ReserveCollectionStorage<TElement>(len);

            TIntermediate list;
            options.Security.IncrementDepth(ref reader);
            try
            {
                list = this.CreateForDeserialize(value, len, options);
                for (int i = 0; i < len; i++)
                {
                    this.Add(list, i, formatter.Deserialize(ref reader, options)!, options);
                }
            }
            finally
            {
                reader.Depth--;
            }

            value = this.Complete(list);
        }
    }

    public TCollection Reconstruct(TinyhandSerializerOptions options)
    {
        return this.Complete(this.Create(0, options));
    }

    public TCollection? Clone(TCollection? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            return default(TCollection);
        }

        var formatter = options.Resolver.GetFormatter<TElement>();
        if (CollectionCloneHelper.CanCopy(formatter))
        {
            if (this.IsImmutable(value, options))
            {
                return value;
            }
            else if (this.TryCopy(value, options, out var copy))
            {
                return this.Complete(copy);
            }
        }

        var isSpan = this.TryGetSpan(value, out var span);
        var seqCount = isSpan ? span.Length : this.GetCount(value);
        if (seqCount == null)
        {// A lazy sequence is enumerated only once, because it may return other elements the second time.
            span = value.ToArray();
            isSpan = true;
            seqCount = span.Length;
        }

        var length = seqCount.Value;
        var list = this.CreateForClone(value, length, options);
        if (isSpan)
        {
            for (int i = 0; i < length; i++)
            {
                this.Add(list, i, formatter.Clone(span[i], options)!, options);
            }
        }
        else
        {
            // Unity's foreach struct enumerator causes boxing so iterate manually.
            var i = 0;
            using (var e = this.GetSourceEnumerator(value))
            {
                while (e.MoveNext())
                {
                    if (i == length)
                    {
                        CollectionHelper.ThrowModified();
                    }

                    this.Add(list, i++, formatter.Clone(e.Current, options)!, options);
                }
            }

            if (i != length)
            {
                CollectionHelper.ThrowModified();
            }
        }

        return this.Complete(list);
    }

    // abstraction for serialize
    protected virtual int? GetCount(TCollection sequence)
    {
        var collection = sequence as ICollection<TElement>;
        if (collection != null)
        {
            return collection.Count;
        }
        else
        {
            var c2 = sequence as IReadOnlyCollection<TElement>;
            if (c2 != null)
            {
                return c2.Count;
            }
        }

        return null;
    }

    // A concurrent collection can change between reading its count and enumerating it, so it provides an atomic snapshot instead.
    protected virtual TElement[]? GetSnapshot(TCollection sequence) => null;

    // An immutable collection is its own clone if its elements do not have to be cloned, and if the security policy does not require another comparer.
    protected virtual bool IsImmutable(TCollection source, TinyhandSerializerOptions options) => false;

    // Copies all elements at once (they do not have to be cloned individually) if the collection supports it.
    protected virtual bool TryCopy(TCollection source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out TIntermediate copy)
    {
        copy = default;
        return false;
    }

    // A clone keeps the comparer of the source collection.
    protected virtual TIntermediate CreateForClone(TCollection source, int count, TinyhandSerializerOptions options) => this.Create(count, options);

    // Deserialization keeps the comparer of the existing collection (for example, the one of a member initializer) unless the security policy requires its own.
    // A reused instance must be emptied.
    protected virtual TIntermediate CreateForDeserialize(TCollection? existing, int count, TinyhandSerializerOptions options) => this.Create(count, options);

    // Some collections can use struct iterator, this is optimization path
    protected abstract TEnumerator GetSourceEnumerator(TCollection source);

    // abstraction for deserialize
    protected abstract TIntermediate Create(int count, TinyhandSerializerOptions options);

    protected abstract void Add(TIntermediate collection, int index, TElement value, TinyhandSerializerOptions options);

    protected abstract TCollection Complete(TIntermediate intermediateCollection);

    // Gets the elements at once. Other collections are enumerated, and the number of the elements is verified.
    protected bool TryGetSpan(TCollection source, out ReadOnlySpan<TElement> span)
    {
        if ((source as TElement[] ?? this.GetSnapshot(source)) is { } array)
        {
            span = array;
            return true;
        }
        else if (source is List<TElement> list)
        {
            span = CollectionsMarshal.AsSpan(list);
            return true;
        }

        span = default;
        return false;
    }

    private static void WriteElements<TSource>(ref TinyhandWriter writer, TSource e, int count, ITinyhandFormatter<TElement> formatter, TinyhandSerializerOptions options)
        where TSource : IEnumerator<TElement>
    {
        writer.WriteArrayHeader(count);
        try
        {
            while (e.MoveNext())
            {
                count--;
                formatter.Serialize(ref writer, e.Current, options);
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

internal abstract class CollectionFormatterBase<TElement, TIntermediate, TCollection> : CollectionFormatterBase<TElement, TIntermediate, IEnumerator<TElement>, TCollection>
    where TCollection : IEnumerable<TElement>
{
    protected override IEnumerator<TElement> GetSourceEnumerator(TCollection source)
    {
        return source.GetEnumerator();
    }
}

internal abstract class CollectionFormatterBase<TElement, TCollection> : CollectionFormatterBase<TElement, TCollection, TCollection>
    where TCollection : IEnumerable<TElement>
{
    protected sealed override TCollection Complete(TCollection intermediateCollection)
    {
        return intermediateCollection;
    }
}

// The collection is created from all of its elements at once.
internal abstract class ArrayCollectionFormatterBase<TElement, TEnumerator, TCollection> : CollectionFormatterBase<TElement, TElement[], TEnumerator, TCollection>
    where TCollection : IEnumerable<TElement>
    where TEnumerator : IEnumerator<TElement>
{
    public sealed override void Deserialize(ref TinyhandReader reader, ref TCollection? value, TinyhandSerializerOptions options)
    {
        if (!RuntimeHelpers.IsReferenceOrContainsReferences<TElement>() && // Removes the lookup from the code of reference types.
            CollectionCloneHelper.PrimitiveArrayFormatter<TElement>.Instance is { } arrayFormatter &&
            !reader.IsNil &&
            CollectionCloneHelper.CanCopy(options.Resolver.GetFormatter<TElement>()))
        {// The formatter of the array reads primitive types faster. Like the array, the collection is not a nesting level then.
            value = this.Complete(arrayFormatter.Deserialize(ref reader, options)!);
        }
        else
        {
            base.Deserialize(ref reader, ref value, options);
        }
    }

    protected sealed override void Add(TElement[] collection, int index, TElement value, TinyhandSerializerOptions options)
    {
        collection[index] = value;
    }

    protected sealed override TElement[] Create(int count, TinyhandSerializerOptions options)
    {
        return count == 0 ? Array.Empty<TElement>() : new TElement[count];
    }

    protected sealed override bool TryCopy(TCollection source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out TElement[] copy)
    {
        if (this.TryGetSpan(source, out var span))
        {
            copy = span.ToArray();
            return true;
        }

        copy = null;
        return false;
    }
}

internal abstract class ArrayCollectionFormatterBase<TElement, TCollection> : ArrayCollectionFormatterBase<TElement, IEnumerator<TElement>, TCollection>
    where TCollection : IEnumerable<TElement>
{
    protected override IEnumerator<TElement> GetSourceEnumerator(TCollection source)
    {
        return source.GetEnumerator();
    }
}

internal sealed class GenericCollectionFormatter<TElement, TCollection> : CollectionFormatterBase<TElement, TCollection>
     where TCollection : ICollection<TElement>, new()
{
    protected override TCollection Create(int count, TinyhandSerializerOptions options)
    {
        var collection = new TCollection();
        if (options.Security.HashCollisionResistant && collection is ISet<TElement> && collection is not SortedSet<TElement>)
        {
            var comparer = options.Security.GetEqualityComparer<TElement>();
            if (collection is not HashSet<TElement> set || !ReferenceEquals(set.Comparer, comparer))
            {
                throw new TinyhandException($"{typeof(TCollection).FullName} does not expose a hash collision resistant comparer. Use a supported set type for untrusted data.");
            }
        }

        return collection;
    }

    protected override TCollection CreateForClone(TCollection source, int count, TinyhandSerializerOptions options)
    {
        if (typeof(TCollection) == typeof(SortedSet<TElement>) && source is SortedSet<TElement> set)
        {
            return (TCollection)(object)new SortedSet<TElement>(set.Comparer);
        }

        return this.CreateEmpty(count, options);
    }

    protected override bool TryCopy(TCollection source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out TCollection copy)
    {
        if (typeof(TCollection) == typeof(SortedSet<TElement>) && source is SortedSet<TElement> set)
        {// The constructor copies the tree of a set that has the same comparer, without comparing the elements.
            copy = (TCollection)(object)new SortedSet<TElement>(set, set.Comparer);
            return true;
        }

        copy = default;
        return false;
    }

    protected override TCollection CreateForDeserialize(TCollection? existing, int count, TinyhandSerializerOptions options)
    {
        if (typeof(TCollection) == typeof(SortedSet<TElement>) && existing is not null)
        {
            existing.Clear();
            return existing;
        }

        return this.CreateEmpty(count, options);
    }

    protected override void Add(TCollection collection, int index, TElement value, TinyhandSerializerOptions options)
    {
        collection.Add(value);
    }

    // The elements that the constructor of the type adds are not a part of the data.
    private TCollection CreateEmpty(int count, TinyhandSerializerOptions options)
    {
        var collection = this.Create(count, options);
        if (collection.Count != 0)
        {
            collection.Clear();
        }

        return collection;
    }
}

internal sealed class LinkedListFormatter<T> : CollectionFormatterBase<T, LinkedList<T>, LinkedList<T>.Enumerator, LinkedList<T>>
{
    protected override void Add(LinkedList<T> collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.AddLast(value);
    }

    protected override LinkedList<T> Complete(LinkedList<T> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override LinkedList<T> Create(int count, TinyhandSerializerOptions options)
    {
        return new LinkedList<T>();
    }

    protected override LinkedList<T>.Enumerator GetSourceEnumerator(LinkedList<T> source)
    {
        return source.GetEnumerator();
    }
}

internal sealed class QueueFormatter<T> : CollectionFormatterBase<T, Queue<T>, Queue<T>.Enumerator, Queue<T>>
{
    protected override int? GetCount(Queue<T> sequence)
    {
        return sequence.Count;
    }

    protected override void Add(Queue<T> collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.Enqueue(value);
    }

    protected override Queue<T> Create(int count, TinyhandSerializerOptions options)
    {
        return new Queue<T>(count);
    }

    protected override Queue<T>.Enumerator GetSourceEnumerator(Queue<T> source)
    {
        return source.GetEnumerator();
    }

    protected override Queue<T> Complete(Queue<T> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override bool TryCopy(Queue<T> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out Queue<T> copy)
    {// Queue<T> is not an ICollection<T>, so its constructor would enumerate the source. An array segment is copied at once.
        var count = source.Count;
        if (count == 0)
        {
            copy = new Queue<T>();
            return true;
        }

        var array = ArrayPool<T>.Shared.Rent(count);
        try
        {
            source.CopyTo(array, 0);
            copy = new Queue<T>(new ArraySegment<T>(array, 0, count));
        }
        finally
        {
            ArrayPool<T>.Shared.Return(array, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
        }

        return true;
    }
}

// should deserialize reverse order.
internal sealed class StackFormatter<T> : CollectionFormatterBase<T, T[], Stack<T>.Enumerator, Stack<T>>
{
    protected override int? GetCount(Stack<T> sequence)
    {
        return sequence.Count;
    }

    protected override void Add(T[] collection, int index, T value, TinyhandSerializerOptions options)
    {
        // add reverse
        collection[collection.Length - 1 - index] = value;
    }

    protected override T[] Create(int count, TinyhandSerializerOptions options)
    {
        return count == 0 ? Array.Empty<T>() : new T[count];
    }

    protected override Stack<T>.Enumerator GetSourceEnumerator(Stack<T> source)
    {
        return source.GetEnumerator();
    }

    protected override Stack<T> Complete(T[] intermediateCollection)
    {
        return new Stack<T>(intermediateCollection);
    }

    protected override bool TryCopy(Stack<T> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out T[] copy)
    {
        copy = source.ToArray(); // Top first.
        Array.Reverse(copy); // Complete() pushes the elements in the order of the array.
        return true;
    }
}

internal sealed class HashSetFormatter<T> : CollectionFormatterBase<T, HashSet<T>, HashSet<T>.Enumerator, HashSet<T>>
{
    protected override int? GetCount(HashSet<T> sequence)
    {
        return sequence.Count;
    }

    protected override void Add(HashSet<T> collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.Add(value);
    }

    protected override HashSet<T> Complete(HashSet<T> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override HashSet<T> Create(int count, TinyhandSerializerOptions options)
    {
        return new HashSet<T>(count, options.Security.GetEqualityComparer<T>());
    }

    protected override bool TryCopy(HashSet<T> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out HashSet<T> copy)
    {
        options.Security.GetEqualityComparer<T>(); // Rejects unsupported keys of untrusted data, as Create() does.
        copy = new HashSet<T>(source, source.Comparer);
        return true;
    }

    protected override HashSet<T> CreateForClone(HashSet<T> source, int count, TinyhandSerializerOptions options)
    {
        options.Security.GetEqualityComparer<T>(); // Rejects unsupported keys of untrusted data, as Create() does.
        return new HashSet<T>(count, source.Comparer);
    }

    protected override HashSet<T> CreateForDeserialize(HashSet<T>? existing, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<T>(); // Rejects unsupported keys of untrusted data, even when reusing.
        if (existing is not null && (!options.Security.HashCollisionResistant || ReferenceEquals(existing.Comparer, comparer)))
        {
            existing.Clear();
            existing.EnsureCapacity(count); // Like the new instance below: a reused one must not grow step by step.
            return existing;
        }

        return new HashSet<T>(count, comparer);
    }

    protected override HashSet<T>.Enumerator GetSourceEnumerator(HashSet<T> source)
    {
        return source.GetEnumerator();
    }
}

internal sealed class ReadOnlyCollectionFormatter<T> : ArrayCollectionFormatterBase<T, ReadOnlyCollection<T>>
{
    protected override ReadOnlyCollection<T> Complete(T[] intermediateCollection)
    {
        return new ReadOnlyCollection<T>(intermediateCollection);
    }
}

internal sealed class InterfaceListFormatter<T> : CollectionFormatterBase<T, List<T>, IList<T>>
{
    protected override void Add(List<T> collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.Add(value);
    }

    protected override List<T> Create(int count, TinyhandSerializerOptions options)
    {
        return new List<T>(count);
    }

    protected override IList<T> Complete(List<T> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override bool TryCopy(IList<T> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out List<T> copy)
    {
        if (this.TryGetSpan(source, out var span))
        {
            copy = new List<T>(span.Length);
            copy.AddRange(span);
            return true;
        }

        copy = null;
        return false;
    }
}

internal sealed class InterfaceCollectionFormatter<T> : CollectionFormatterBase<T, List<T>, ICollection<T>>
{
    protected override void Add(List<T> collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.Add(value);
    }

    protected override List<T> Create(int count, TinyhandSerializerOptions options)
    {
        return new List<T>(count);
    }

    protected override ICollection<T> Complete(List<T> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override bool TryCopy(ICollection<T> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out List<T> copy)
    {
        if (this.TryGetSpan(source, out var span))
        {
            copy = new List<T>(span.Length);
            copy.AddRange(span);
            return true;
        }

        copy = null;
        return false;
    }
}

internal sealed class InterfaceEnumerableFormatter<T> : ArrayCollectionFormatterBase<T, IEnumerable<T>>
{
    protected override T[]? GetSnapshot(IEnumerable<T> sequence) => sequence is IProducerConsumerCollection<T> collection ? collection.ToArray() : null;

    protected override IEnumerable<T> Complete(T[] intermediateCollection)
    {
        return intermediateCollection;
    }
}

// [Key, [Array]]
internal sealed class InterfaceGroupingFormatter<TKey, TElement> : ITinyhandFormatter<IGrouping<TKey, TElement>>
{
    public void Serialize(ref TinyhandWriter writer, IGrouping<TKey, TElement>? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            writer.WriteNil();
        }
        else
        {
            writer.WriteArrayHeader(2);
            options.Resolver.GetFormatter<TKey>().Serialize(ref writer, value.Key, options);
            options.Resolver.GetFormatter<IEnumerable<TElement>>().Serialize(ref writer, value, options);
        }
    }

    public void Deserialize(ref TinyhandReader reader, ref IGrouping<TKey, TElement>? value, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        if (reader.TryReadNil())
        {
        }
        else
        {
            var count = reader.ReadArrayHeader();

            if (count != 2)
            {
                throw new TinyhandException("Invalid Grouping format.");
            }

            options.Security.IncrementDepth(ref reader);
            try
            {
                var key = options.Resolver.GetFormatter<TKey>().Deserialize(ref reader, options);
                var element = options.Resolver.GetFormatter<IEnumerable<TElement>>().Deserialize(ref reader, options);
                if (element is null)
                {
                    throw new TinyhandException("Invalid Grouping format.");
                }

                value = new Grouping<TKey, TElement>(key!, element);
            }
            finally
            {
                reader.Depth--;
            }
        }
    }

    public IGrouping<TKey, TElement> Reconstruct(TinyhandSerializerOptions options)
    {
        return new Grouping<TKey, TElement>(default!, Enumerable.Empty<TElement>());
    }

    public IGrouping<TKey, TElement>? Clone(IGrouping<TKey, TElement>? value, TinyhandSerializerOptions options)
    {
        if (value == null)
        {
            return null;
        }

        var k = options.Resolver.GetFormatter<TKey>().Clone(value.Key, options);
        var v = options.Resolver.GetFormatter<IEnumerable<TElement>>().Clone(value, options);
        return new Grouping<TKey, TElement>(k!, v!);
    }
}

internal sealed class InterfaceLookupFormatter<TKey, TElement> : CollectionFormatterBase<IGrouping<TKey, TElement>, Lookup<TKey, TElement>, ILookup<TKey, TElement>>
    where TKey : notnull
{
    protected override int? GetCount(ILookup<TKey, TElement> sequence)
    {
        return sequence.Count;
    }

    protected override void Add(Lookup<TKey, TElement> collection, int index, IGrouping<TKey, TElement> value, TinyhandSerializerOptions options)
    {
        if (value is null)
        {
            throw new TinyhandException("Invalid Lookup format.");
        }

        if (!collection.TryAdd(value))
        {
            throw new TinyhandException("Duplicate lookup key.");
        }
    }

    protected override ILookup<TKey, TElement> Complete(Lookup<TKey, TElement> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override Lookup<TKey, TElement> Create(int count, TinyhandSerializerOptions options)
    {
        return new Lookup<TKey, TElement>(count, options.Security.GetEqualityComparer<TKey>());
    }
}

internal class Grouping<TKey, TElement> : IGrouping<TKey, TElement>
{
    private readonly TKey key;
    private readonly IEnumerable<TElement> elements;

    public Grouping(TKey key, IEnumerable<TElement> elements)
    {
        this.key = key;
        this.elements = elements;
    }

    public TKey Key
    {
        get
        {
            return this.key;
        }
    }

    public IEnumerator<TElement> GetEnumerator()
    {
        return this.elements.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.elements.GetEnumerator();
    }
}

internal class Lookup<TKey, TElement> : ILookup<TKey, TElement>
    where TKey : notnull
{
    private readonly Dictionary<TKey, IGrouping<TKey, TElement>> groupings;
    private IGrouping<TKey, TElement>? nullGrouping; // The key of a lookup can be null, but not the key of a dictionary.
    private int nullIndex;

    public Lookup(int count, IEqualityComparer<TKey> comparer)
    {
        this.groupings = new(count, comparer);
    }

    public IEnumerable<TElement> this[TKey key] => this.Find(key) ?? Enumerable.Empty<TElement>();

    public int Count => this.groupings.Count + (this.nullGrouping is null ? 0 : 1);

    public bool Contains(TKey key) => this.Find(key) is not null;

    public bool TryAdd(IGrouping<TKey, TElement> grouping)
    {
        if (grouping.Key is { } key)
        {
            return this.groupings.TryAdd(key, grouping);
        }
        else if (this.nullGrouping is not null)
        {
            return false;
        }

        this.nullGrouping = grouping;
        this.nullIndex = this.groupings.Count;
        return true;
    }

    public IEnumerator<IGrouping<TKey, TElement>> GetEnumerator()
    {// In the order in which the groups were added.
        var index = 0;
        foreach (var x in this.groupings.Values)
        {
            if (index++ == this.nullIndex && this.nullGrouping is not null)
            {
                yield return this.nullGrouping;
            }

            yield return x;
        }

        if (index == this.nullIndex && this.nullGrouping is not null)
        {
            yield return this.nullGrouping;
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    private IGrouping<TKey, TElement>? Find(TKey key)
        => key is null ? this.nullGrouping : this.groupings.GetValueOrDefault(key);
}

internal sealed class ObservableCollectionFormatter<T> : ArrayCollectionFormatterBase<T, ObservableCollection<T>>
{
    protected override ObservableCollection<T> Complete(T[] intermediateCollection)
    {// The constructor copies the elements at once. Adding them individually raises (and allocates) the events of each element.
        return new ObservableCollection<T>(intermediateCollection);
    }
}

internal sealed class ReadOnlyObservableCollectionFormatter<T> : ArrayCollectionFormatterBase<T, ReadOnlyObservableCollection<T>>
{
    protected override ReadOnlyObservableCollection<T> Complete(T[] intermediateCollection)
    {
        return new ReadOnlyObservableCollection<T>(new ObservableCollection<T>(intermediateCollection));
    }
}

internal sealed class InterfaceReadOnlyListFormatter<T> : ArrayCollectionFormatterBase<T, IReadOnlyList<T>>
{
    protected override IReadOnlyList<T> Complete(T[] intermediateCollection)
    {
        return intermediateCollection;
    }
}

internal sealed class InterfaceReadOnlyCollectionFormatter<T> : ArrayCollectionFormatterBase<T, IReadOnlyCollection<T>>
{
    protected override T[]? GetSnapshot(IReadOnlyCollection<T> sequence) => sequence is IProducerConsumerCollection<T> collection ? collection.ToArray() : null;

    protected override IReadOnlyCollection<T> Complete(T[] intermediateCollection)
    {
        return intermediateCollection;
    }
}

internal sealed class InterfaceSetFormatter<T> : CollectionFormatterBase<T, HashSet<T>, ISet<T>>
{
    protected override void Add(HashSet<T> collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.Add(value);
    }

    protected override ISet<T> Complete(HashSet<T> intermediateCollection)
    {
        return intermediateCollection;
    }

    protected override HashSet<T> Create(int count, TinyhandSerializerOptions options)
    {
        return new HashSet<T>(count, options.Security.GetEqualityComparer<T>());
    }

    protected override HashSet<T> CreateForClone(ISet<T> source, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<T>(); // Rejects unsupported keys of untrusted data, as Create() does.
        return new HashSet<T>(count, options.Security.HashCollisionResistant ? comparer : CollectionHelper.GetComparer(source) ?? comparer);
    }

    protected override bool TryCopy(ISet<T> source, TinyhandSerializerOptions options, [MaybeNullWhen(false)] out HashSet<T> copy)
    {
        var comparer = options.Security.GetEqualityComparer<T>(); // Rejects unsupported keys of untrusted data, as Create() does.
        if (source is HashSet<T> set && (!options.Security.HashCollisionResistant || ReferenceEquals(set.Comparer, comparer)))
        {// The same result as CreateForClone() and Add(), but the elements are not hashed again.
            copy = new HashSet<T>(set, set.Comparer);
            return true;
        }

        copy = null;
        return false;
    }

    protected override HashSet<T> CreateForDeserialize(ISet<T>? existing, int count, TinyhandSerializerOptions options)
    {
        var comparer = options.Security.GetEqualityComparer<T>(); // Rejects unsupported keys of untrusted data, even when reusing.
        if (existing is HashSet<T> set && (!options.Security.HashCollisionResistant || ReferenceEquals(set.Comparer, comparer)))
        {
            set.Clear();
            set.EnsureCapacity(count);
            return set;
        }

        return new HashSet<T>(count, existing is null || options.Security.HashCollisionResistant ? comparer : CollectionHelper.GetComparer(existing) ?? comparer);
    }
}

internal sealed class ConcurrentBagFormatter<T> : CollectionFormatterBase<T, System.Collections.Concurrent.ConcurrentBag<T>>
{
    protected override T[]? GetSnapshot(ConcurrentBag<T> sequence) => sequence.ToArray();

    protected override void Add(ConcurrentBag<T> collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.Add(value);
    }

    protected override ConcurrentBag<T> Create(int count, TinyhandSerializerOptions options)
    {
        return new ConcurrentBag<T>();
    }
}

internal sealed class ConcurrentQueueFormatter<T> : CollectionFormatterBase<T, System.Collections.Concurrent.ConcurrentQueue<T>>
{
    protected override T[]? GetSnapshot(ConcurrentQueue<T> sequence) => sequence.ToArray();

    protected override void Add(ConcurrentQueue<T> collection, int index, T value, TinyhandSerializerOptions options)
    {
        collection.Enqueue(value);
    }

    protected override ConcurrentQueue<T> Create(int count, TinyhandSerializerOptions options)
    {
        return new ConcurrentQueue<T>();
    }
}

internal sealed class ConcurrentStackFormatter<T> : CollectionFormatterBase<T, T[], ConcurrentStack<T>>
{
    protected override T[]? GetSnapshot(ConcurrentStack<T> sequence) => sequence.ToArray(); // Top first, the same order as the enumerator.

    protected override void Add(T[] collection, int index, T value, TinyhandSerializerOptions options)
    {
        // add reverse
        collection[collection.Length - 1 - index] = value;
    }

    protected override T[] Create(int count, TinyhandSerializerOptions options)
    {
        return count == 0 ? Array.Empty<T>() : new T[count];
    }

    protected override ConcurrentStack<T> Complete(T[] intermediateCollection)
    {
        return new ConcurrentStack<T>(intermediateCollection);
    }
}
