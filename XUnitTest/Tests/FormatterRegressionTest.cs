// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arc.Collections;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

public class FormatterRegressionTest
{
    private static readonly TinyhandSerializerOptions Options = TinyhandSerializerOptions.Standard;

    [Fact]
    public void StringFormatterConsumesTheValueWhenReusing()
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            writer.Write("new");
            writer.Write(5);
            var reader = new TinyhandReader(writer.FlushAndGetArray());
            string? value = "old";
            Options.Resolver.GetFormatter<string>().Deserialize(ref reader, ref value, Options);
            value.Is("new");
            reader.ReadInt32().Is(5);
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Fact]
    public async Task ConcurrentCollectionsAreWrittenFromOneSnapshot()
    {
        // The count and the elements must agree while another thread modifies the collections.
        var dictionary = new ConcurrentDictionary<int, int>();
        var queue = new ConcurrentQueue<int>();
        var bag = new ConcurrentBag<int>();
        var stack = new ConcurrentStack<int>();
        using var cts = new CancellationTokenSource();
        var task = Task.Run(() =>
        {
            for (var i = 0; !cts.IsCancellationRequested; i++)
            {
                dictionary[i % 64] = i;
                dictionary.TryRemove((i + 32) % 64, out _);
                queue.Enqueue(i);
                stack.Push(i);
                bag.Add(i);
                if ((i & 63) == 0)
                {
                    queue.Clear();
                    stack.Clear();
                    bag.Clear();
                }
            }
        }, TestContext.Current.CancellationToken);

        try
        {
            for (var n = 0; n < 1000; n++)
            {
                SerializeAndReadBack(dictionary);
                SerializeAndReadBack(queue);
                SerializeAndReadBack(bag);
                SerializeAndReadBack(stack);
                Options.Resolver.GetFormatter<ConcurrentDictionary<int, int>>().Clone(dictionary, Options);
                Options.Resolver.GetFormatter<ConcurrentStack<int>>().Clone(stack, Options);
            }
        }
        finally
        {
            cts.Cancel();
            await task;
        }

        static void SerializeAndReadBack<T>(T value)
        {
            var formatter = Options.Resolver.GetFormatter<T>();
            var writer = TinyhandWriter.CreateFromBytePool();
            try
            {
                formatter.Serialize(ref writer, value, Options);
                writer.Write(12345);
                var reader = new TinyhandReader(writer.FlushAndGetArray());
                formatter.Deserialize(ref reader, Options);
                reader.ReadInt32().Is(12345);
                reader.End.IsTrue();
            }
            finally
            {
                writer.Dispose();
            }
        }
    }

    [Fact]
    public void ArcMapCloneCopiesTheValues()
    {
        var orderedMap = new OrderedMap<int, List<int>>();
        orderedMap.Add(1, new() { 1 });
        var orderedMapClone = TinyhandSerializer.Clone(orderedMap)!;
        orderedMapClone.TryGetValue(1, out var list).IsTrue();
        list!.IsNotSameReferenceAs(orderedMap[1]);
        list.Is(1);

        var unorderedMap = new UnorderedMap<int, List<int>>();
        unorderedMap.Add(1, new() { 1 });
        var unorderedMapClone = TinyhandSerializer.Clone(unorderedMap)!;
        unorderedMapClone.TryGetValue(1, out list).IsTrue();
        list!.IsNotSameReferenceAs(unorderedMap[1]);

        var multiMap = new OrderedMultiMap<int, List<int>>();
        multiMap.Add(1, new() { 1 });
        var multiMapClone = TinyhandSerializer.Clone(multiMap)!;
        multiMapClone.TryGetValue(1, out list).IsTrue();
        list!.IsNotSameReferenceAs(multiMap[1]);
    }

    [Fact]
    public void CloneKeepsTheComparer()
    {
        var set = TinyhandSerializer.Clone(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "A" })!;
        set.Contains("a").IsTrue();

        var dictionary = TinyhandSerializer.Clone(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["A"] = 1 })!;
        dictionary.ContainsKey("a").IsTrue();

        var concurrent = TinyhandSerializer.Clone(new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["A"] = 1 })!;
        concurrent.ContainsKey("a").IsTrue();

        var reverse = Comparer<int>.Create((x, y) => y.CompareTo(x));
        var sorted = TinyhandSerializer.Clone(new SortedDictionary<int, int>(reverse) { [1] = 1, [2] = 2 })!;
        sorted.Keys.Is(2, 1);
        var sortedList = TinyhandSerializer.Clone(new SortedList<int, int>(reverse) { [1] = 1, [2] = 2 })!;
        sortedList.Keys.Is(2, 1);
    }

    [Fact]
    public void CloneOfUriLazyAndTuple()
    {
        var relative = new Uri("/a/b", UriKind.Relative);
        TinyhandSerializer.Clone(relative).Is(relative);

        // The clone is taken at the time of cloning.
        var lazy = new Lazy<List<int>>(() => new() { 1 });
        var lazyClone = TinyhandSerializer.Clone(lazy)!;
        lazy.Value.Add(2);
        lazyClone.Value.Is(1);

        var tuple = TinyhandSerializer.Reconstruct<Tuple<int, int, int, int, int, int, int, Tuple<int>>>();
        tuple.Rest.IsNotNull();
    }

    [Theory]
    [InlineData(new[] { -1, -1 }, 1)]
    [InlineData(new[] { -1, -1, 1 }, 1)]
    [InlineData(new[] { -1, -1, -1, -1 }, 1)]
    [InlineData(new[] { 1 << 20, 1 << 22, 1 << 22 }, 0)]
    [InlineData(new[] { 65536, 65536, 65536, 65536 }, 0)]
    public void MalformedMultiDimensionalArrayIsRejected(int[] dimensions, int count)
    {
        // Negative dimensions, or dimensions whose product wraps around to the element count, are rejected before allocating the array.
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            writer.WriteArrayHeader(dimensions.Length + 1);
            foreach (var x in dimensions)
            {
                writer.Write(x);
            }

            writer.WriteArrayHeader(count);
            for (var i = 0; i < count; i++)
            {
                writer.Write(0);
            }

            var bytes = writer.FlushAndGetArray();
            var ex = Assert.Throws<TinyhandException>(() => dimensions.Length switch
            {
                2 => (object?)TinyhandSerializer.Deserialize<int[,]>(bytes),
                3 => TinyhandSerializer.Deserialize<int[,,]>(bytes),
                _ => TinyhandSerializer.Deserialize<int[,,,]>(bytes),
            });

            Assert.IsType<TinyhandException>(ex.InnerException);
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Fact]
    public void ElementsOfTheConstructorAreNotAddedToTheData()
    {
        // The elements that the constructor adds were kept, and hid the entries of the data with the same key.
        var dictionary = new PresetDictionary() { ["a"] = 5 };
        var list = new PresetList();
        list.Clear();
        list.Add(5);

        Assert.Equal(dictionary, Copy(dictionary));
        Assert.Equal(list, Copy(list));
        Assert.Equal(dictionary, TinyhandSerializer.Clone(dictionary));
        Assert.Equal(list, TinyhandSerializer.Clone(list));
        Assert.Equal(list, Copy(new List<PresetList>() { list })![0]);
        Assert.Equal(dictionary, TinyhandSerializer.DeserializeFromString<PresetDictionary>(TinyhandSerializer.SerializeToString(dictionary)));

        var rejectDuplicates = Options with { Security = Options.Security.WithRejectDuplicateKeys(true) };
        Assert.Equal(dictionary, TinyhandSerializer.Deserialize<PresetDictionary>(TinyhandSerializer.Serialize(dictionary), rejectDuplicates));

        // A new instance has the elements of its constructor.
        Assert.Equal(100, Assert.Single(TinyhandSerializer.Reconstruct<PresetList>()));
        Assert.Equal(1, TinyhandSerializer.Reconstruct<PresetDictionary>()["a"]);
    }

    [Fact]
    public void ComparersOfInterfacesAreKept()
    {
        var value = TinyhandSerializer.Deserialize<ComparerInterfaces>(TinyhandSerializer.Serialize(new ComparerInterfaces().Fill()))!;
        Check(value);
        Check(TinyhandSerializer.Clone(new ComparerInterfaces().Fill())!);

        KeyValuePair<string, int>[] pairs = [new("Key", 1)];
        var comparer = StringComparer.OrdinalIgnoreCase;
        IDictionary<string, int>[] dictionaries =
        [
            new Dictionary<string, int>(pairs, comparer), new ConcurrentDictionary<string, int>(pairs, comparer), new OrderedDictionary<string, int>(pairs, comparer),
            pairs.ToFrozenDictionary(comparer), ImmutableDictionary.CreateRange(comparer, pairs),
        ];
        foreach (var x in dictionaries)
        {
            Assert.True(TinyhandSerializer.Clone(x)!.ContainsKey("KEY"));
            Assert.True(TinyhandSerializer.Clone((IReadOnlyDictionary<string, int>)x)!.ContainsKey("KEY"));
        }

        string[] keys = ["Key"];
        foreach (var x in new ISet<string>[] { new HashSet<string>(keys, comparer), keys.ToFrozenSet(comparer), ImmutableHashSet.Create(comparer, keys) })
        {
            Assert.True(TinyhandSerializer.Clone(x)!.Contains("KEY"));
        }

        // The security policy requires its own comparer.
        var untrusted = Options with { Security = TinyhandSecurity.UntrustedData };
        Assert.False(TinyhandSerializer.Clone(dictionaries[2], untrusted)!.ContainsKey("KEY"));
        Assert.False(TinyhandSerializer.Deserialize<ComparerInterfaces>(TinyhandSerializer.Serialize(new ComparerInterfaces().Fill()), untrusted)!.Map.ContainsKey("KEY"));

        static void Check(ComparerInterfaces value)
        {
            Assert.Equal(1, value.Map["KEY"]);
            Assert.Equal(2, value.Map2["KEY"]);
            Assert.Equal(3, value.Map3["KEY"]);
            Assert.Contains("KEY", value.Set);
        }
    }

    [Fact]
    public void LookupCanHaveANullKey()
    {
        var number = new[] { 1, 2, 3, 4 }.ToLookup(x => x % 2 == 0 ? (int?)null : x);
        Check(number, x => TinyhandSerializer.Deserialize<ILookup<int?, int>>(TinyhandSerializer.Serialize(x))!);
        Check(number, x => TinyhandSerializer.Clone(x)!);

        var text = new[] { "a", "b", "cc" }.ToLookup(x => x.Length == 1 ? x : null!);
        Check(text, x => TinyhandSerializer.Deserialize<ILookup<string, string>>(TinyhandSerializer.Serialize(x))!);

        var first = new[] { 2, 1 }.ToLookup(x => x == 2 ? (int?)null : x);
        Check(first, x => TinyhandSerializer.Clone(x)!);
        var only = new[] { 2 }.ToLookup(x => (int?)null);
        Check(only, x => TinyhandSerializer.Clone(x)!);

        var withoutNull = TinyhandSerializer.Clone(new[] { 1 }.ToLookup(x => (int?)x))!;
        Assert.False(withoutNull.Contains(null));
        Assert.Empty(withoutNull[null]);
        Assert.Empty(withoutNull[2]);

        // [[nil, [1]], [nil, [2]]]
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<ILookup<int?, int>>([0x92, 0x92, 0xC0, 0x91, 1, 0x92, 0xC0, 0x91, 2]));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<ILookup<int?, int>>([0x91, 0xC0]));

        static void Check<TKey, TElement>(ILookup<TKey, TElement> lookup, Func<ILookup<TKey, TElement>, ILookup<TKey, TElement>> copy)
        {
            var lookup2 = copy(lookup);
            Assert.Equal(lookup.Count, lookup2.Count);
            Assert.Equal(lookup.Select(x => x.Key), lookup2.Select(x => x.Key)); // The same order.
            foreach (var x in lookup)
            {
                Assert.True(lookup2.Contains(x.Key));
                Assert.Equal(x, lookup2[x.Key]);
            }

            Assert.Equal(TinyhandSerializer.Serialize(lookup), TinyhandSerializer.Serialize(lookup2));
        }
    }

    [Fact]
    public void SegmentsAndMemoryAreWrittenLikeArrays()
    {
        // An array of a derived type is valid for an array segment and for read-only memory.
        PresetList[] derived = [new(), new()];
        var expected = TinyhandSerializer.Serialize<List<int>[]>([new() { 100 }, new() { 100 }]);
        var segment = new ArraySegment<List<int>>(derived);
        Assert.Equal(expected, TinyhandSerializer.Serialize(segment));
        Assert.Equal(expected, TinyhandSerializer.Serialize(new ReadOnlyMemory<List<int>>(derived)));
        Assert.Equal(expected, TinyhandSerializer.Serialize(TinyhandSerializer.Clone(segment)));

        var random = new Random(1);
        foreach (var length in new[] { 0, 1, 15, 16, 1_000, 70_000 })
        {
            Check(Enumerable.Range(0, length).Select(x => random.Next()).ToArray());
            Check(Enumerable.Range(0, length).Select(x => (short)random.Next()).ToArray());
            Check(Enumerable.Range(0, length).Select(x => random.NextDouble()).ToArray());
            Check(Enumerable.Range(0, length).Select(x => (x & 3) == 0 ? null! : x.ToString()).ToArray());
            Check(Enumerable.Range(0, length).Select(x => (DayOfWeek)(x % 7)).ToArray());
        }

        static void Check<T>(T[] array)
        {
            foreach (var options in new[] { Options, TinyhandSerializerOptions.Lz4 })
            {
                var expected = TinyhandSerializer.Serialize(array, options);
                Assert.Equal(expected, TinyhandSerializer.Serialize(new Memory<T>(array), options));
                Assert.Equal(expected, TinyhandSerializer.Serialize(new ReadOnlyMemory<T>(array), options));
                Assert.Equal(expected, TinyhandSerializer.Serialize(new ArraySegment<T>(array), options));
                Assert.Equal(expected, TinyhandSerializer.Serialize(ImmutableArray.Create(array), options));
            }

            T[] padded = [default!, .. array, default!];
            var slice = TinyhandSerializer.Serialize(array);
            Assert.Equal(slice, TinyhandSerializer.Serialize(new ReadOnlyMemory<T>(padded, 1, array.Length)));
            Assert.Equal(slice, TinyhandSerializer.Serialize(new ArraySegment<T>(padded, 1, array.Length)));
        }
    }

    [Fact]
    public void ImmutableArrayOfBytesIsAnArrayOfNumbers()
        => Assert.Equal([0x92, 1, 0xCC, 200], TinyhandSerializer.Serialize(ImmutableArray.Create<byte>(1, 200)));

    [Fact]
    public void DefaultArraySegmentOfBytesIsNil()
    {
        Assert.Equal([0xC0], TinyhandSerializer.Serialize(default(ArraySegment<byte>)));
        Assert.Null(TinyhandSerializer.Deserialize<ArraySegment<byte>>([0xC0]).Array);
        List<ArraySegment<byte>> list = [default, new([1, 2])];
        Assert.Equal(TinyhandSerializer.Serialize(list), TinyhandSerializer.Serialize(Copy(list)));
    }

    [Fact]
    public void CloneDoesNotKeepTheCapacity()
    {
        var map = new UnorderedMap<int, int>();
        var set = new UnorderedSet<int>();
        for (var i = 0; i < 1_000; i++)
        {
            map.Add(i, i);
            set.Add(i);
        }

        map.Clear();
        set.Clear();
        map.Add(1, 2);
        set.Add(3);
        var map2 = TinyhandSerializer.Clone(map)!;
        var set2 = TinyhandSerializer.Clone(set)!;
        Assert.Equal(map, map2);
        Assert.Equal(set, set2);
        Assert.True(map2.Capacity < map.Capacity);
        Assert.True(set2.Capacity < set.Capacity);
    }

    [Fact]
    public void ImmutableCollectionsOfImmutableElementsAreShared()
    {
        int[] numbers = [3, 1, 2];
        KeyValuePair<string, int>[] pairs = [new("a", 1), new("b", 2)];
        CheckShared(ImmutableList.Create(numbers), true);
        CheckShared(ImmutableQueue.Create(numbers), true);
        CheckShared(ImmutableStack.Create(numbers), true);
        CheckShared(ImmutableSortedSet.Create(numbers), true);
        CheckShared(ImmutableHashSet.Create(numbers), false);
        CheckShared(ImmutableDictionary.CreateRange(pairs), false);
        CheckShared(ImmutableSortedDictionary.CreateRange(pairs), true);
        CheckShared<IImmutableList<int>>(ImmutableList.Create(numbers), true);
        CheckShared<IImmutableQueue<int>>(ImmutableQueue.Create(numbers), true);
        CheckShared<IImmutableStack<int>>(ImmutableStack.Create(numbers), true);
        CheckShared<IImmutableSet<int>>(ImmutableHashSet.Create(numbers), false);
        CheckShared<IImmutableDictionary<string, int>>(ImmutableDictionary.CreateRange(pairs), false);

        var array = ImmutableArray.Create(numbers);
        Assert.True(array == TinyhandSerializer.Clone(array));

        // The elements must be cloned.
        var list = ImmutableList.Create(numbers, numbers);
        var list2 = TinyhandSerializer.Clone(list)!;
        Assert.Equal(list, list2);
        Assert.NotSame(list[0], list2[0]);
        var arrays = ImmutableArray.Create(numbers, numbers);
        Assert.NotSame(numbers, TinyhandSerializer.Clone(arrays)[1]);

        // Another type is converted to the type that is also created by deserialization.
        Assert.IsType<ImmutableList<int>>(TinyhandSerializer.Clone<IImmutableList<int>>(array));
        Assert.IsType<ImmutableHashSet<int>>(TinyhandSerializer.Clone<IImmutableSet<int>>(ImmutableSortedSet.Create(numbers)));

        static void CheckShared<T>(T value, bool sharedIfUntrusted)
            where T : class
        {
            Assert.Same(value, TinyhandSerializer.Clone(value));
            var clone = TinyhandSerializer.Clone(value, Options with { Security = TinyhandSecurity.UntrustedData });
            Assert.Equal(sharedIfUntrusted, ReferenceEquals(value, clone));
            Assert.Equal(TinyhandSerializer.Serialize(value).Length, TinyhandSerializer.Serialize(clone).Length);
        }
    }

    [Fact]
    public void InterfacesOfHashCollectionsAreWrittenLikeTheConcreteType()
    {
        var dictionary = Enumerable.Range(0, 100).ToDictionary(x => x, x => x.ToString());
        dictionary.Remove(50);
        var set = dictionary.Keys.ToHashSet();
        var expected = TinyhandSerializer.Serialize(dictionary);
        Assert.Equal(expected, TinyhandSerializer.Serialize<IDictionary<int, string>>(dictionary));
        Assert.Equal(expected, TinyhandSerializer.Serialize<IReadOnlyDictionary<int, string>>(dictionary));
        Assert.Equal(TinyhandSerializer.Serialize(set), TinyhandSerializer.Serialize<ISet<int>>(set));
        Assert.Equal(TinyhandSerializer.Serialize(set), TinyhandSerializer.Serialize<ICollection<int>>(set));
        Assert.Equal(TinyhandSerializer.Serialize(set), TinyhandSerializer.Serialize<IEnumerable<int>>(set));

        // The enumerators are not boxed. The minimum is checked, because a single measurement sometimes contains a one-off allocation of the runtime.
        TinyhandSerializer.Serialize<ISet<int>>(set);
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            var allocated = long.MaxValue;
            for (var i = 0; i < 3; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                TinyhandSerializer.Serialize<IDictionary<int, string>>(ref writer, dictionary);
                TinyhandSerializer.Serialize<ISet<int>>(ref writer, set);
                allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            Assert.Equal(0, allocated);
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Theory]
    [InlineData("1.2")]
    [InlineData("1.2.3")]
    [InlineData("1.2.3.4")]
    [InlineData("2147483647.2147483647.2147483647.2147483647")]
    public void VersionIsWrittenAsText(string text)
    {
        var version = Version.Parse(text);
        var binary = TinyhandSerializer.Serialize(version);
        Assert.Equal(TinyhandSerializer.Serialize(text), binary);
        Assert.Equal(version, TinyhandSerializer.Deserialize<Version>(binary));
    }

    private static T? Copy<T>(T value) => TinyhandSerializer.Deserialize<T>(TinyhandSerializer.Serialize(value));
}

public class PresetList : List<int>
{
    public PresetList() => this.Add(100);
}

public class PresetDictionary : Dictionary<string, int>
{
    public PresetDictionary() => this["a"] = 1;
}

[TinyhandObject]
public partial class ComparerInterfaces
{
    [Key(0)]
    public IReadOnlyDictionary<string, int> Map { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    [Key(1)]
    public IDictionary<string, int> Map2 { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    [Key(2)]
    public IDictionary<string, int> Map3 { get; set; } = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    [Key(3)]
    public ISet<string> Set { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public ComparerInterfaces Fill()
    {
        ((Dictionary<string, int>)this.Map)["Key"] = 1;
        this.Map2["Key"] = 2;
        this.Map3["Key"] = 3;
        this.Set.Add("Key");
        return this;
    }
}
