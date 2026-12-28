// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using Tinyhand;
using Tinyhand.Formatters;
using Tinyhand.IO;
using Tinyhand.Tests;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// The collection formatters: the capacity of reused collections, the formatter of the elements, and the copies that a clone makes.
/// </summary>
public class CollectionFormatterTest
{
    private static readonly TinyhandSerializerOptions Untrusted = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData };

    private static readonly TinyhandSerializerOptions Negative = TinyhandSerializerOptions.Standard with { Resolver = new NegativeResolver() };

    [Fact]
    public void ReusedCollectionsReserveTheAnnouncedCount()
    {// A member with an initializer is reused. It must not grow step by step while it is filled.
        const int Count = 1_000;
        var options = TinyhandSerializerOptions.Standard;
        var source = new ReuseCapacityMembers();
        for (var i = 0; i < Count; i++)
        {
            source.Dictionary.Add(i, i);
            source.Set.Add(i);
            source.InterfaceDictionary.Add(i, i);
            source.InterfaceSet.Add(i);
            source.SortedList.Add(i, i);
        }

        var bytes = TinyhandSerializer.Serialize(source);
        var dictionaryCapacity = new Dictionary<int, int>(Count).Capacity;
        var setCapacity = new HashSet<int>(Count).Capacity;
        var members = TinyhandSerializer.Deserialize<ReuseCapacityMembers>(bytes)!;
        Assert.Equal(source.Dictionary, members.Dictionary);
        Assert.Equal(source.InterfaceDictionary, members.InterfaceDictionary);
        Assert.Equal(source.SortedList, members.SortedList);
        Assert.True(source.Set.SetEquals(members.Set));
        Assert.True(source.InterfaceSet.SetEquals(members.InterfaceSet));
        Assert.Equal(dictionaryCapacity, members.Dictionary.Capacity);
        Assert.Equal(setCapacity, members.Set.Capacity);
        Assert.Equal(dictionaryCapacity, Assert.IsType<Dictionary<int, int>>(members.InterfaceDictionary).Capacity);
        Assert.Equal(setCapacity, Assert.IsType<HashSet<int>>(members.InterfaceSet).Capacity);
        Assert.Equal(Count, members.SortedList.Capacity);

        // The reused collections allocate as much as new collections of the right size.
        var reused = TestHelper.MeasureAllocation(() => TinyhandSerializer.Deserialize<ReuseCapacityMembers>(bytes));
        var created = TestHelper.MeasureAllocation(() => TinyhandSerializer.Deserialize<ReuseCapacityNullableMembers>(bytes));
        Assert.InRange((double)reused, created * 0.95, created * 1.05);

        // ListFormatter<T> with a list of the caller.
        List<decimal>? list = new();
        var reader = new TinyhandReader(TinyhandSerializer.Serialize(Enumerable.Range(0, Count).Select(x => (decimal)x).ToList()));
        new ListFormatter<decimal>().Deserialize(ref reader, ref list, options);
        Assert.Equal(Count, list!.Count);
        Assert.Equal(Count, list.Capacity);
        Assert.Equal(Count - 1, list[^1]);

        // A dictionary type of the user that derives from Dictionary<TKey, TValue>.
        ReuseCapacityDictionary? custom = new();
        reader = new TinyhandReader(TinyhandSerializer.Serialize(source.Dictionary));
        new GenericDictionaryFormatter<int, int, ReuseCapacityDictionary>((_, _) => new()).Deserialize(ref reader, ref custom, options);
        Assert.Equal(source.Dictionary, custom);
        Assert.Equal(dictionaryCapacity, custom!.Capacity);

        OrderedDictionary<int, int>? ordered = new();
        reader = new TinyhandReader(TinyhandSerializer.Serialize(source.Dictionary));
        new GenericDictionaryFormatter<int, int, OrderedDictionary<int, int>>((count, comparer) => new(count, comparer)).Deserialize(ref reader, ref ordered, options);
        Assert.Equal(source.Dictionary, ordered);
        Assert.Equal(new OrderedDictionary<int, int>(Count).Capacity, ordered!.Capacity);

        // A larger instance keeps its capacity, and an empty collection does not allocate storage.
        Dictionary<int, int>? large = new(5_000);
        var capacity = large.Capacity;
        reader = new TinyhandReader(TinyhandSerializer.Serialize(source.Dictionary));
        options.Resolver.GetFormatter<Dictionary<int, int>>().Deserialize(ref reader, ref large, options);
        Assert.Equal(source.Dictionary, large);
        Assert.Equal(capacity, large!.Capacity);

        var empty = TinyhandSerializer.Deserialize<ReuseCapacityMembers>(TinyhandSerializer.Serialize(new ReuseCapacityMembers()))!;
        Assert.Equal(0, empty.Dictionary.Capacity);
        Assert.Equal(0, empty.Set.Capacity);
        Assert.Equal(0, empty.SortedList.Capacity);
    }

    [Fact]
    public void FormatterOfTheElementsIsUsedForReading()
    {// Memory<T>, ReadOnlyMemory<T>, ReadOnlySequence<T> and ArraySegment<T> must read the elements with the formatter that wrote them.
        var options = TinyhandSerializerOptions.Standard with { Resolver = new TextResolver() };
        int[] numbers = [1, 2, 3];
        string[] strings = ["a", "b"];

        var bytes = TinyhandSerializer.Serialize(new Memory<int>(numbers), options);
        Assert.Equal(Convert.FromHexString("93A131A132A133"), bytes); // ["1", "2", "3"]
        Assert.Equal(numbers, TinyhandSerializer.Deserialize<Memory<int>>(bytes, options).ToArray());
        Assert.Equal(numbers, TinyhandSerializer.Deserialize<ReadOnlyMemory<int>>(TinyhandSerializer.Serialize(new ReadOnlyMemory<int>(numbers), options), options).ToArray());
        Assert.Equal(numbers, TinyhandSerializer.Deserialize<ArraySegment<int>>(TinyhandSerializer.Serialize(new ArraySegment<int>(numbers), options), options).ToArray());
        Assert.Equal(numbers, TinyhandSerializer.Deserialize<ReadOnlySequence<int>>(TinyhandSerializer.Serialize(new ReadOnlySequence<int>(numbers), options), options).ToArray());

        bytes = TinyhandSerializer.Serialize(new Memory<string>(strings), options);
        Assert.Equal(Convert.FromHexString("92A22361A22362"), bytes); // ["#a", "#b"]
        Assert.Equal(strings, TinyhandSerializer.Deserialize<Memory<string>>(bytes, options).ToArray());
        Assert.Equal(strings, TinyhandSerializer.Deserialize<ReadOnlyMemory<string>>(TinyhandSerializer.Serialize(new ReadOnlyMemory<string>(strings), options), options).ToArray());
        Assert.Equal(strings, TinyhandSerializer.Deserialize<ArraySegment<string>>(TinyhandSerializer.Serialize(new ArraySegment<string>(strings), options), options).ToArray());
        Assert.Equal(strings, TinyhandSerializer.Deserialize<ReadOnlySequence<string>>(TinyhandSerializer.Serialize(new ReadOnlySequence<string>(strings), options), options).ToArray());
        Assert.Equal(["b"], TinyhandSerializer.Deserialize<ReadOnlyMemory<string>>(TinyhandSerializer.Serialize(new ReadOnlyMemory<string>(strings, 1, 1), options), options).ToArray());

        // The built-in formatters still read the data of the standard resolver.
        Assert.Equal(numbers, TinyhandSerializer.Deserialize<Memory<int>>(TinyhandSerializer.Serialize(numbers)).ToArray());
        Assert.Equal(["a", string.Empty], TinyhandSerializer.Deserialize<ReadOnlyMemory<string>>(Convert.FromHexString("92A161C0")).ToArray());
        Assert.True(TinyhandSerializer.Deserialize<Memory<int>>([0xC0]).IsEmpty);
        Assert.True(TinyhandSerializer.Deserialize<ReadOnlySequence<int>>([0xC0]).IsEmpty);
        Assert.Equal(5, TinyhandSerializer.Deserialize<ReadOnlyMemory<CloneItem>>(Convert.FromHexString("929105C0")).Span[0].Value);
        Assert.NotNull(TinyhandSerializer.Deserialize<ReadOnlyMemory<CloneItem>>(Convert.FromHexString("929105C0")).Span[1]);

        // nil keeps the segment of the caller.
        ArraySegment<int> segment = new(numbers);
        byte[] nil = [0xC0];
        var reader = new TinyhandReader(nil);
        new ArraySegmentFormatter<int>().Deserialize(ref reader, ref segment, TinyhandSerializerOptions.Standard);
        Assert.Same(numbers, segment.Array);
    }

    [Fact]
    public void CollectionsOfPrimitivesAreReadLikeArrays()
    {// These collections are created from an array. The formatter of the array reads primitive types at once, and the result must be the same as reading the elements one by one.
        CheckElements<bool>(1, true, false, true);
        CheckElements<sbyte>(1, 1, -100, sbyte.MinValue);
        CheckElements<short>(2, 1, -30_000);
        CheckElements<ushort>(2, 1, 60_000);
        CheckElements<int>(4, 1, int.MinValue, 100_000);
        CheckElements<uint>(4, 1, uint.MaxValue);
        CheckElements<long>(8, 1, long.MinValue);
        CheckElements<ulong>(8, 1, ulong.MaxValue);
        CheckElements<float>(4, 1, float.NaN);
        CheckElements<double>(8, 1, double.Epsilon);
        CheckElements<char>(2, 'a', (char)0xFFFF);
        CheckElements<DateTime>(8, DateTime.UnixEpoch, DateTime.MinValue);
        CheckElements<Int128>(16, 1, Int128.MinValue);
        CheckElements<UInt128>(16, 1, UInt128.MaxValue);

        // The formatter of the array would read other data (binary data, or empty strings instead of null), or does not exist.
        CheckElements<byte>(1, 1, 200);
        CheckElements<string?>(IntPtr.Size, "a", null, string.Empty);
        CheckElements<int?>(8, 1, null);
        CheckElements<decimal>(16, 1.5m, -2);
        CheckElements<DayOfWeek>(4, DayOfWeek.Friday, 0);

        // A formatter that replaces the built-in one reads the elements.
        var text = TinyhandSerializerOptions.Standard with { Resolver = new TextResolver() };
        Assert.Equal([1, 2], TinyhandSerializer.Deserialize<IEnumerable<int>>(TinyhandSerializer.Serialize<IEnumerable<int>>([1, 2], text), text)!);
        Assert.Equal([1, 2], TinyhandSerializer.Deserialize<ReadOnlyCollection<int>>(TinyhandSerializer.Serialize(new ReadOnlyCollection<int>([1, 2]), text), text)!);

        // A collection of these types is not a nesting level, like an array of them. Others are.
        var flat = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.TrustedData.WithMaximumObjectGraphDepth(0) };
        Assert.Equal([1, 2], TinyhandSerializer.Deserialize<int[]>([0x92, 1, 2], flat)!);
        Assert.Equal([1, 2], TinyhandSerializer.Deserialize<IEnumerable<int>>([0x92, 1, 2], flat)!);
        Assert.IsType<InsufficientExecutionStackException>(Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<IEnumerable<string>>([0x90], flat)).InnerException);

        static void CheckElements<T>(int elementBytes, params T[] elements)
        {
            Check(new InterfaceEnumerableFormatter<T>(), new List<T>(), elementBytes, elements);
            Check(new InterfaceReadOnlyListFormatter<T>(), new List<T>(), elementBytes, elements);
            Check(new InterfaceReadOnlyCollectionFormatter<T>(), new List<T>(), elementBytes, elements);
            Check(new ReadOnlyCollectionFormatter<T>(), new ReadOnlyCollection<T>([]), elementBytes, elements);
            Check(new ObservableCollectionFormatter<T>(), new ObservableCollection<T>(), elementBytes, elements);
            Check(new ReadOnlyObservableCollectionFormatter<T>(), new ReadOnlyObservableCollection<T>([]), elementBytes, elements);
            Check(new ImmutableListFormatter<T>(), [], elementBytes, elements);
            Check(new ImmutableQueueFormatter<T>(), [], elementBytes, elements);
            Check(new InterfaceImmutableListFormatter<T>(), ImmutableList<T>.Empty, elementBytes, elements);
            Check(new InterfaceImmutableQueueFormatter<T>(), ImmutableQueue<T>.Empty, elementBytes, elements);
        }

        static void Check<TElement, TCollection>(ITinyhandFormatter<TCollection> formatter, TCollection existing, int elementBytes, TElement[] elements)
            where TCollection : class, IEnumerable<TElement>
        {
            var builtin = TinyhandSerializerOptions.Standard;
            var individually = builtin with { Resolver = new ForwardingResolver<TElement>() }; // The formatter of the elements is not the built-in one.

            var bytes = SerializeElements(elements);
            var value = Read(bytes, builtin, 0)!;
            Assert.Equal(elements, value);
            Assert.NotSame(existing, value);
            Assert.Empty(Read([0x90], builtin, 0)!);
            Assert.Same(existing, Read([0xC0], builtin, 0)); // nil keeps the existing value.
            Assert.Equal(elements.Concat(elements), Read(SerializeElements([.. elements, .. elements]), builtin, 0)!);

            // The same value or error, at the same position.
            var many = SerializeElements(Enumerable.Repeat(elements, 10).SelectMany(x => x).ToArray()); // The header has 3 bytes.
            byte[][] inputs = [bytes, many, [0x90], [0xC0], [], [0x91, 0xC0], [0x91, 0xC1], [0x92, 1, 2], [0x92, 1, 0xA1, 0x61], [0x92, 0xC2, 0x90], [0x80], [0x81, 1, 2], [0xC4, 1, 1], [0xA1, 0x61], [1], [0xDC, 0xFF, 0xFF, 1], [0xDD, 0xFF, 0xFF, 0xFF, 0xFF, 1]];
            foreach (var input in inputs.Concat(Enumerable.Range(0, bytes.Length).Select(x => bytes[..x])))
            {
                Read(input, builtin, 0);
                Read(input, builtin, 1);
            }

            // The memory for the elements is reserved in the same way.
            var reserved = (long)elementBytes * elements.Length;
            Assert.Equal(elements, Read(bytes, WithCollectionBytes(reserved), 0)!);
            Assert.Same(existing, Read(bytes, WithCollectionBytes(reserved - 1), 0));

            TCollection? Read(byte[] data, TinyhandSerializerOptions options, int depth)
            {
                var result = ReadWith(data, options, depth, out var error, out var consumed);
                var expected = ReadWith(data, individually with { Security = options.Security }, depth, out var expectedError, out var expectedConsumed);
                Assert.Equal(expectedError?.GetType(), error?.GetType());
                Assert.Equal(expectedError?.Message, error?.Message);
                Assert.Equal(expectedConsumed, consumed);
                Assert.Equal(expected?.GetType(), result?.GetType());
                Assert.Equal(expected, result);
                return result;
            }

            TCollection? ReadWith(byte[] data, TinyhandSerializerOptions options, int depth, out Exception? error, out int consumed)
            {
                var reader = new TinyhandReader(data) { Depth = depth };
                TCollection? result = existing;
                error = null;
                try
                {
                    formatter.Deserialize(ref reader, ref result, options);
                }
                catch (Exception e)
                {
                    error = e;
                    Assert.Same(existing, result);
                }

                Assert.Equal(depth, reader.Depth);
                consumed = reader.Consumed;
                return result;
            }
        }

        static TinyhandSerializerOptions WithCollectionBytes(long bytes)
            => TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandDeserializationLimits.TrustedData with { MaximumTotalCollectionBytes = bytes }) };

        // Writes the elements one by one.
        static byte[] SerializeElements<T>(T[] elements)
        {
            var writer = TinyhandWriter.CreateFromBytePool();
            try
            {
                new ArrayFormatter<T>().Serialize(ref writer, elements, TinyhandSerializerOptions.Standard);
                return writer.FlushAndGetArray();
            }
            finally
            {
                writer.Dispose();
            }
        }
    }

    [Fact]
    public void InterfaceDictionariesAndSetsAreCopied()
    {
        var ignoreCase = StringComparer.OrdinalIgnoreCase;

        Dictionary<string, int> dictionary = new(ignoreCase) { ["a"] = 1, ["b"] = 2, ["c"] = 3 };
        dictionary.Remove("b"); // A free entry inside the table.
        dictionary["d"] = 4;
        foreach (var clone in new IEnumerable<KeyValuePair<string, int>>[] { TinyhandSerializer.Clone<IDictionary<string, int>>(dictionary)!, TinyhandSerializer.Clone<IReadOnlyDictionary<string, int>>(dictionary)! })
        {
            var d = Assert.IsType<Dictionary<string, int>>(clone);
            Assert.NotSame(dictionary, d);
            Assert.Same(ignoreCase, d.Comparer);
            Assert.Equal(dictionary.ToArray(), d.ToArray());
            d["e"] = 5;
            Assert.False(dictionary.ContainsKey("e"));
        }

        HashSet<string> set = new(ignoreCase) { "a", "b", "c" };
        set.Remove("b");
        set.Add("d");
        var s = Assert.IsType<HashSet<string>>(TinyhandSerializer.Clone<ISet<string>>(set));
        Assert.NotSame(set, s);
        Assert.Same(ignoreCase, s.Comparer);
        Assert.Equal(set.ToArray(), s.ToArray());
        s.Add("e");
        Assert.DoesNotContain("e", set);

        Assert.Empty(TinyhandSerializer.Clone<IDictionary<string, int>>(new Dictionary<string, int>())!);
        Assert.Empty(TinyhandSerializer.Clone<IReadOnlyDictionary<string, int>>(new Dictionary<string, int>())!);
        Assert.Empty(TinyhandSerializer.Clone<ISet<string>>(new HashSet<string>())!);

        // Untrusted data: the comparer is replaced, so the entries are added again.
        var resistant = Untrusted.Security.GetEqualityComparer<string>();
        Assert.Same(resistant, Assert.IsType<Dictionary<string, int>>(TinyhandSerializer.Clone<IDictionary<string, int>>(dictionary, Untrusted)).Comparer);
        Assert.Same(resistant, Assert.IsType<Dictionary<string, int>>(TinyhandSerializer.Clone<IReadOnlyDictionary<string, int>>(dictionary, Untrusted)).Comparer);
        Assert.Same(resistant, Assert.IsType<HashSet<string>>(TinyhandSerializer.Clone<ISet<string>>(set, Untrusted)).Comparer);
        Assert.Equal(dictionary.ToArray(), TinyhandSerializer.Clone<IDictionary<string, int>>(dictionary, Untrusted)!.ToArray());

        // A source that already has the comparer for untrusted data is copied.
        Dictionary<string, int> resistantDictionary = new(dictionary, resistant);
        HashSet<string> resistantSet = new(set, resistant);
        Assert.Same(resistant, Assert.IsType<Dictionary<string, int>>(TinyhandSerializer.Clone<IDictionary<string, int>>(resistantDictionary, Untrusted)).Comparer);
        Assert.Equal(resistantDictionary.ToArray(), TinyhandSerializer.Clone<IReadOnlyDictionary<string, int>>(resistantDictionary, Untrusted)!.ToArray());
        Assert.Equal(resistantSet.ToArray(), Assert.IsType<HashSet<string>>(TinyhandSerializer.Clone<ISet<string>>(resistantSet, Untrusted)).ToArray());

        // The keys of untrusted data must have a comparer that resists hash collisions.
        Assert.Throws<TypeAccessException>(() => TinyhandSerializer.Clone<IDictionary<decimal, int>>(new Dictionary<decimal, int> { [1] = 2 }, Untrusted));
        Assert.Throws<TypeAccessException>(() => TinyhandSerializer.Clone<IReadOnlyDictionary<decimal, int>>(new Dictionary<decimal, int> { [1] = 2 }, Untrusted));
        Assert.Throws<TypeAccessException>(() => TinyhandSerializer.Clone<ISet<decimal>>(new HashSet<decimal> { 1 }, Untrusted));

        // A formatter that replaces the built-in one clones the keys, the values and the elements.
        Assert.Equal([new(-1, 2)], TinyhandSerializer.Clone<IDictionary<decimal, int>>(new Dictionary<decimal, int> { [1] = 2 }, Negative)!);
        Assert.Equal([new(1, -2)], TinyhandSerializer.Clone<IDictionary<int, decimal>>(new Dictionary<int, decimal> { [1] = 2 }, Negative)!);
        Assert.Equal([new(-1, 2)], TinyhandSerializer.Clone<IReadOnlyDictionary<decimal, int>>(new Dictionary<decimal, int> { [1] = 2 }, Negative)!);
        Assert.Equal([new(1, -2)], TinyhandSerializer.Clone<IReadOnlyDictionary<int, decimal>>(new Dictionary<int, decimal> { [1] = 2 }, Negative)!);
        Assert.Equal([-2, -1], TinyhandSerializer.Clone<ISet<decimal>>(new HashSet<decimal> { 1, 2 }, Negative)!.Order());
    }

    [Fact]
    public void SortedCollectionsAreCopied()
    {
        var descending = Comparer<int>.Create((x, y) => y.CompareTo(x));

        var sortedDictionary = new SortedDictionary<int, int>(descending) { [1] = 1, [2] = 2, [3] = 3 };
        var sortedDictionaryClone = TinyhandSerializer.Clone(sortedDictionary)!;
        Assert.Same(descending, sortedDictionaryClone.Comparer);
        Assert.Equal(sortedDictionary.ToArray(), sortedDictionaryClone.ToArray());
        sortedDictionaryClone.Add(4, 4);
        Assert.Equal(3, sortedDictionary.Count);
        Assert.Equal([4, 3, 2, 1], sortedDictionaryClone.Keys);

        var sortedList = new SortedList<int, int>(descending) { [1] = 1, [2] = 2, [3] = 3 };
        var sortedListClone = TinyhandSerializer.Clone(sortedList)!;
        Assert.Same(descending, sortedListClone.Comparer);
        Assert.Equal(sortedList.ToArray(), sortedListClone.ToArray());
        sortedListClone.Add(4, 4);
        Assert.Equal(3, sortedList.Count);
        Assert.Equal([4, 3, 2, 1], sortedListClone.Keys);

        var sortedSet = new SortedSet<int>(descending) { 1, 2, 3, 4, 5 };
        var sortedSetClone = TinyhandSerializer.Clone(sortedSet)!;
        Assert.Same(descending, sortedSetClone.Comparer);
        Assert.Equal(sortedSet.ToArray(), sortedSetClone.ToArray());
        sortedSetClone.Add(6);
        Assert.Equal(5, sortedSet.Count);
        Assert.Equal([6, 5, 4, 3, 2, 1], sortedSetClone);

        // A view of a set is cloned as a set of its own elements.
        var view = sortedSet.GetViewBetween(4, 2);
        var viewClone = TinyhandSerializer.Clone(view)!;
        Assert.Equal([4, 3, 2], viewClone.ToArray());
        viewClone.Add(1); // Outside of the range of the view.
        Assert.Equal(5, sortedSet.Count);

        // Strings are copied too, with the comparer of the source.
        var ordinal = StringComparer.Ordinal;
        Assert.Equal(["B", "a"], TinyhandSerializer.Clone(new SortedDictionary<string, int>(ordinal) { ["a"] = 1, ["B"] = 2 })!.Keys);
        Assert.Equal(["B", "a"], TinyhandSerializer.Clone(new SortedList<string, int>(ordinal) { ["a"] = 1, ["B"] = 2 })!.Keys);
        Assert.Equal(["B", "a"], TinyhandSerializer.Clone(new SortedSet<string>(ordinal) { "a", "B" })!);

        Assert.Empty(TinyhandSerializer.Clone(new SortedDictionary<int, int>(descending))!);
        Assert.Empty(TinyhandSerializer.Clone(new SortedList<int, int>(descending))!);
        Assert.Empty(TinyhandSerializer.Clone(new SortedSet<int>(descending))!);

        // A formatter that replaces the built-in one clones the keys, the values and the elements.
        Assert.Equal([new(-2, 2), new(-1, 1)], TinyhandSerializer.Clone(new SortedDictionary<decimal, int> { [1] = 1, [2] = 2 }, Negative)!);
        Assert.Equal([new(1, -1), new(2, -2)], TinyhandSerializer.Clone(new SortedDictionary<int, decimal> { [1] = 1, [2] = 2 }, Negative)!);
        Assert.Equal([new(-2, 2), new(-1, 1)], TinyhandSerializer.Clone(new SortedList<decimal, int> { [1] = 1, [2] = 2 }, Negative)!);
        Assert.Equal([new(1, -1), new(2, -2)], TinyhandSerializer.Clone(new SortedList<int, decimal> { [1] = 1, [2] = 2 }, Negative)!);
        Assert.Equal([-2, -1], TinyhandSerializer.Clone(new SortedSet<decimal> { 1, 2 }, Negative)!);
    }

    [Fact]
    public void QueuesAndStacksAreCopied()
    {
        foreach (var length in new[] { 2, 7, 8, 100 })
        {// The elements of the queue wrap around the end of its buffer.
            var queue = new Queue<int>(Enumerable.Range(0, length));
            queue.Dequeue();
            queue.Enqueue(length);

            var queueClone = TinyhandSerializer.Clone(queue)!;
            Assert.NotSame(queue, queueClone);
            Assert.Equal(Enumerable.Range(1, length), queueClone);
            queueClone.Enqueue(-1);
            queue.Dequeue();
            Assert.Equal(length - 1, queue.Count);
            Assert.Equal(length + 1, queueClone.Count);
            Assert.Equal(1, queueClone.Dequeue());
        }

        var stack = new Stack<int>(Enumerable.Range(0, 100));
        var stackClone = TinyhandSerializer.Clone(stack)!;
        Assert.NotSame(stack, stackClone);
        Assert.Equal(stack.ToArray(), stackClone.ToArray());
        Assert.Equal(99, stackClone.Pop()); // The top stays the top.
        stackClone.Push(-1);
        Assert.Equal(100, stack.Count);
        Assert.Equal(99, stack.Peek());

        // Strings, with a count that is not the size of a pooled array.
        var strings = Enumerable.Range(0, 1_000).Select(x => "Item" + x).ToArray();
        Assert.Equal(strings, TinyhandSerializer.Clone(new Queue<string>(strings))!);
        Assert.Equal(Enumerable.Reverse(strings), TinyhandSerializer.Clone(new Stack<string>(strings))!);
        var rented = ArrayPool<string>.Shared.Rent(strings.Length);
        Assert.All(rented, x => Assert.Null(x)); // The copy does not leave the elements in the pool.
        ArrayPool<string>.Shared.Return(rented);

        Assert.Equal(["a", null], TinyhandSerializer.Clone(new Queue<string?>(["a", null]))!);
        Assert.Equal([null, "a"], TinyhandSerializer.Clone(new Stack<string?>(["a", null]))!);
        Assert.Empty(TinyhandSerializer.Clone(new Queue<int>())!);
        Assert.Empty(TinyhandSerializer.Clone(new Stack<int>())!);
        Assert.Empty(TinyhandSerializer.Clone(new Queue<string>())!);

        // The elements of other types are cloned individually.
        var items = new Queue<CloneItem>([new() { Value = 1 }]);
        var itemsClone = TinyhandSerializer.Clone(items)!;
        items.Peek().Value = 2;
        Assert.Equal(1, itemsClone.Peek().Value);

        // A formatter that replaces the built-in one clones the elements.
        Assert.Equal([-1, -2], TinyhandSerializer.Clone(new Queue<decimal>([1, 2]), Negative)!);
        Assert.Equal([-2, -1], TinyhandSerializer.Clone(new Stack<decimal>([1, 2]), Negative)!);
    }

    [Fact]
    public void ArraysWithLowerBoundsAreCloned()
    {// The elements that are not copied at once were read with indexes that start at 0.
        var options = TinyhandSerializerOptions.Standard;
        var two = (int[,][])Array.CreateInstance(typeof(int[]), [2, 3], [1, 1]);
        var three = (int[,,][])Array.CreateInstance(typeof(int[]), [2, 1, 3], [1, -1, 2]);
        var four = (int[,,,][])Array.CreateInstance(typeof(int[]), [1, 2, 1, 3], [3, 2, 1, -2]);
        var number = 0;
        for (var i = 0; i < 2; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                two[1 + i, 1 + j] = [number];
                three[1 + i, -1, 2 + j] = [number];
                four[3, 2 + i, 1, -2 + j] = [number++];
            }
        }

        var clone2 = TinyhandSerializer.Clone(two)!;
        Assert.Equal([0, 1, 2, 3, 4, 5], clone2.Cast<int[]>().Select(x => x[0]));
        Assert.NotSame(two[1, 1], clone2[0, 0]);
        Assert.Equal(5, clone2[1, 2][0]); // The clone starts at 0, like a deserialized array.

        var clone3 = new ThreeDimensionalArrayFormatter<int[]>().Clone(three, options)!;
        Assert.Equal([0, 1, 2, 3, 4, 5], clone3.Cast<int[]>().Select(x => x[0]));
        Assert.NotSame(three[1, -1, 2], clone3[0, 0, 0]);
        Assert.Equal(5, clone3[1, 0, 2][0]);

        var clone4 = new FourDimensionalArrayFormatter<int[]>().Clone(four, options)!;
        Assert.Equal([0, 1, 2, 3, 4, 5], clone4.Cast<int[]>().Select(x => x[0]));
        Assert.NotSame(four[3, 2, 1, -2], clone4[0, 0, 0, 0]);
        Assert.Equal(5, clone4[0, 1, 0, 2][0]);

        // Ordinary arrays.
        var items = new CloneItem[2, 2, 2, 2];
        items[1, 0, 1, 0] = new() { Value = 1 };
        var itemsClone = TinyhandSerializer.Clone(items)!;
        Assert.Equal(1, itemsClone[1, 0, 1, 0].Value);
        Assert.NotSame(items[1, 0, 1, 0], itemsClone[1, 0, 1, 0]);
        Assert.Empty(new TwoDimensionalArrayFormatter<int[]>().Clone(new int[0, 3][], options)!);
    }

    [Fact]
    public void SetWithoutEqualityComparerBecomesHashSet()
    {
        ISet<int> sorted = new SortedSet<int> { 3, 1, 2 };
        var clone = TinyhandSerializer.Clone(sorted)!;
        Assert.IsType<HashSet<int>>(clone);
        Assert.Equal([1, 2, 3], clone.Order());

        // A member that is initialized with a SortedSet<int> is replaced as well.
        var x = TinyhandSerializer.Deserialize<SortedSetMember>(TinyhandSerializer.Serialize(new SortedSetMember { Set = new SortedSet<int> { 3, 1, 2 } }))!;
        Assert.IsType<HashSet<int>>(x.Set);
        Assert.Equal([1, 2, 3], x.Set.Order());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10_922)]
    [InlineData(32_767)]
    [InlineData(100_000)]
    public void CharMemoryIsWrittenAsCharArray(int length)
    {// The segments of the writer are the blocks of LZ4, so the compressed data is compared as well.
        var random = new Random(length);
        var chars = new char[length];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = (char)(random.Next(3) switch { 0 => random.Next(0x20, 0x7F), 1 => random.Next(0x80, 0x100), _ => random.Next(0x100, 0xD800) });
        }

        foreach (var options in new[] { TinyhandSerializerOptions.Standard, TinyhandSerializerOptions.Lz4 })
        {
            var expected = TinyhandSerializer.Serialize(chars, options);
            Assert.Equal(expected, TinyhandSerializer.Serialize(new Memory<char>(chars), options));
            Assert.Equal(expected, TinyhandSerializer.Serialize(new ReadOnlyMemory<char>(chars), options));
            Assert.Equal(chars, TinyhandSerializer.Deserialize<Memory<char>>(expected, options).ToArray());
            Assert.Equal(chars, TinyhandSerializer.Deserialize<ReadOnlyMemory<char>>(expected, options).ToArray());
        }

        // A part of an array, and a string.
        var half = length / 2;
        Assert.Equal(TinyhandSerializer.Serialize(chars[half..]), TinyhandSerializer.Serialize(new Memory<char>(chars, half, length - half)));
        Assert.Equal(TinyhandSerializer.Serialize("abc".ToCharArray()), TinyhandSerializer.Serialize("abc".AsMemory()));
    }

    [Fact]
    public void NullElementsOfListsAreKept()
    {// A list keeps null elements. An array of a class type replaces them with new objects, unless it is a member (see the cautions in README.md).
        var bytes = TinyhandSerializer.Serialize(new List<CloneItem?> { null, new() { Value = 3 } });
        var list = TinyhandSerializer.Deserialize<List<CloneItem?>>(bytes)!;
        Assert.Null(list[0]);
        Assert.Equal(3, list[1]!.Value);
        var map = TinyhandSerializer.Deserialize<Dictionary<int, List<CloneItem?>>>(TinyhandSerializer.Serialize(new Dictionary<int, List<CloneItem?>> { [1] = [null] }))!;
        Assert.Null(map[1][0]);

        var array = TinyhandSerializer.Deserialize<CloneItem?[]>(bytes)!;
        Assert.Equal(0, array[0]!.Value);
        Assert.Equal(3, array[1]!.Value);
        var arrayMap = TinyhandSerializer.Deserialize<Dictionary<int, CloneItem?[]>>(TinyhandSerializer.Serialize(new Dictionary<int, CloneItem?[]> { [1] = [null] }))!;
        Assert.NotNull(arrayMap[1][0]);
        var member = TinyhandSerializer.Deserialize<NullableArrayMember>(TinyhandSerializer.Serialize(new NullableArrayMember { Array = [null] }))!;
        Assert.Null(member.Array[0]);
    }

    private sealed class ReuseCapacityDictionary : Dictionary<int, int>
    {
    }

    private sealed class TextResolver : IFormatterResolver
    {
        public ITinyhandFormatter<T>? TryGetFormatter<T>()
        {
            if (typeof(T) == typeof(int))
            {
                return (ITinyhandFormatter<T>)(object)new TextInt32Formatter();
            }
            else if (typeof(T) == typeof(string))
            {
                return (ITinyhandFormatter<T>)(object)new PrefixFormatter();
            }

            return TinyhandSerializerOptions.Standard.Resolver.TryGetFormatter<T>();
        }

        public void RegisterInstantiableTypes()
        {
        }
    }

    // Writes a number as text.
    private sealed class TextInt32Formatter : ITinyhandFormatter<int>
    {
        public void Serialize(ref TinyhandWriter writer, int value, TinyhandSerializerOptions options) => writer.Write(value.ToString());

        public void Deserialize(ref TinyhandReader reader, ref int value, TinyhandSerializerOptions options) => value = int.Parse(reader.ReadString()!);

        public int Reconstruct(TinyhandSerializerOptions options) => 0;

        public int Clone(int value, TinyhandSerializerOptions options) => value;
    }

    // Writes a string with a prefix, and removes it when reading.
    private sealed class PrefixFormatter : ITinyhandFormatter<string>
    {
        public void Serialize(ref TinyhandWriter writer, string? value, TinyhandSerializerOptions options) => writer.Write("#" + value);

        public void Deserialize(ref TinyhandReader reader, ref string? value, TinyhandSerializerOptions options) => value = reader.ReadString()![1..];

        public string Reconstruct(TinyhandSerializerOptions options) => string.Empty;

        public string? Clone(string? value, TinyhandSerializerOptions options) => value;
    }

    // Replaces the formatter of the elements with one that calls the built-in formatter.
    private sealed class ForwardingResolver<TElement> : IFormatterResolver
    {
        private readonly ITinyhandFormatter<TElement> formatter = new ForwardingFormatter<TElement>();

        public ITinyhandFormatter<T>? TryGetFormatter<T>() => this.formatter as ITinyhandFormatter<T> ?? TinyhandSerializerOptions.Standard.Resolver.TryGetFormatter<T>();

        public void RegisterInstantiableTypes()
        {
        }
    }

    private sealed class ForwardingFormatter<T> : ITinyhandFormatter<T>
    {
        private readonly ITinyhandFormatter<T> formatter = TinyhandSerializerOptions.Standard.Resolver.GetFormatter<T>();

        public void Serialize(ref TinyhandWriter writer, T? value, TinyhandSerializerOptions options) => this.formatter.Serialize(ref writer, value, options);

        public void Deserialize(ref TinyhandReader reader, ref T? value, TinyhandSerializerOptions options) => this.formatter.Deserialize(ref reader, ref value, options);

        public T Reconstruct(TinyhandSerializerOptions options) => this.formatter.Reconstruct(options);

        public T? Clone(T? value, TinyhandSerializerOptions options) => this.formatter.Clone(value, options);
    }

    private sealed class NegativeResolver : IFormatterResolver
    {
        public ITinyhandFormatter<T>? TryGetFormatter<T>()
            => typeof(T) == typeof(decimal) ? (ITinyhandFormatter<T>)(object)new NegativeFormatter() : TinyhandSerializerOptions.Standard.Resolver.TryGetFormatter<T>();

        public void RegisterInstantiableTypes()
        {
        }
    }

    // Changes the sign of a number when it is cloned.
    private sealed class NegativeFormatter : ITinyhandFormatter<decimal>
    {
        public void Serialize(ref TinyhandWriter writer, decimal value, TinyhandSerializerOptions options) => throw new NotSupportedException();

        public void Deserialize(ref TinyhandReader reader, ref decimal value, TinyhandSerializerOptions options) => throw new NotSupportedException();

        public decimal Reconstruct(TinyhandSerializerOptions options) => 0;

        public decimal Clone(decimal value, TinyhandSerializerOptions options) => -value;
    }
}

[TinyhandObject]
public partial class ReuseCapacityMembers
{
    [Key(0)]
    public Dictionary<int, int> Dictionary { get; set; } = new();

    [Key(1)]
    public HashSet<int> Set { get; set; } = new();

    [Key(2)]
    public IDictionary<int, int> InterfaceDictionary { get; set; } = new Dictionary<int, int>();

    [Key(3)]
    public ISet<int> InterfaceSet { get; set; } = new HashSet<int>();

    [Key(4)]
    public SortedList<int, int> SortedList { get; set; } = new();
}

/// <summary>
/// The same data as <see cref="ReuseCapacityMembers"/>, but every collection is created when it is read.
/// </summary>
[TinyhandObject]
public partial class ReuseCapacityNullableMembers
{
    [Key(0)]
    public Dictionary<int, int>? Dictionary { get; set; }

    [Key(1)]
    public HashSet<int>? Set { get; set; }

    [Key(2)]
    public IDictionary<int, int>? InterfaceDictionary { get; set; }

    [Key(3)]
    public ISet<int>? InterfaceSet { get; set; }

    [Key(4)]
    public SortedList<int, int>? SortedList { get; set; }
}

[TinyhandObject]
public partial class NullableArrayMember
{
    [Key(0)]
    public CloneItem?[] Array { get; set; } = [];
}

[TinyhandObject]
public partial class SortedSetMember
{
    [Key(0)]
    public ISet<int> Set { get; set; } = new SortedSet<int>();
}
