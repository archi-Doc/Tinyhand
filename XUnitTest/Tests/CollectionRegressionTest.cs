// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arc.Collections;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

public class CollectionRegressionTest
{
    [Fact]
    public void NullElementsOfNullableStructsAreKept()
    {
        // Null became the default value of the underlying type.
        Check<int>([null, 1, null, 0]);
        Check<Guid>([null, Guid.Empty]);
        Check<decimal>([1.5m, null]);
        Check<DateTime>([null, DateTime.UnixEpoch]);
        Check<ContractEnum>([ContractEnum.B, null]);
        Check<(int X, string Y)>([null, (1, "a")]);
        Assert.Equal([null, 1], TinyhandSerializer.Deserialize<Memory<int?>>(TinyhandSerializer.Serialize<Memory<int?>>(new int?[] { null, 1 })).ToArray());
        Assert.Equal([null, 2], TinyhandSerializer.Deserialize<Dictionary<string, int?[]>>(TinyhandSerializer.Serialize(new Dictionary<string, int?[]> { ["a"] = [null, 2] }))!["a"]);
        Assert.Equal([null, 3], TinyhandSerializer.Deserialize<Tuple<int?[]>>(TinyhandSerializer.Serialize(Tuple.Create(new int?[] { null, 3 })))!.Item1);

        var value = new NullableElements<int?> { Array = [null, 1] };
        Assert.Equal([null, 1], TinyhandSerializer.Deserialize<NullableElements<int?>>(TinyhandSerializer.Serialize(value))!.Array);

        // The nil elements of a reference type are still reconstructed.
        Assert.Equal([string.Empty, "a"], TinyhandSerializer.Deserialize<string[]>(TinyhandSerializer.Serialize<string?[]>([null, "a"]))!);

        static void Check<T>(T?[] value)
            where T : struct
        {
            var binary = TinyhandSerializer.Serialize(value);
            Assert.Equal(value, TinyhandSerializer.Deserialize<T?[]>(binary));
            Assert.Equal(value, TinyhandSerializer.DeserializeFromString<T?[]>(TinyhandSerializer.SerializeToString(value)));
            Assert.Equal(value, TinyhandSerializer.Clone(value));
        }
    }

    [Fact]
    public void NullValuesOfUtf16HashtableAreKept()
    {
        var table = new Utf16Hashtable<int?>();
        table.TryAdd("a", null);
        table.TryAdd("b", 1);
        foreach (var x in new[] { TinyhandSerializer.Deserialize<Utf16Hashtable<int?>>(TinyhandSerializer.Serialize(table))!, TinyhandSerializer.Clone(table)! })
        {
            Assert.True(x.TryGetValue("a", out var value));
            Assert.Null(value);
            Assert.True(x.TryGetValue("b", out value));
            Assert.Equal(1, value);
        }

        // A clone is an exact copy.
        var strings = new Utf16Hashtable<string?>();
        strings.TryAdd("a", null);
        Assert.True(TinyhandSerializer.Clone(strings)!.TryGetValue("a", out var text));
        Assert.Null(text);
    }

    [Fact]
    public async Task ConcurrentCollectionsBehindInterfacesAreConsistent()
    {
        // The count and the elements were read separately, so that the header did not match the elements.
        var dictionary = new ConcurrentDictionary<int, int>();
        var queue = new ConcurrentQueue<int>();
        var completed = false;
        var modification = Task.Run(() =>
        {
            for (var i = 0; !Volatile.Read(ref completed); i++)
            {
                dictionary[i % 64] = i;
                dictionary.TryRemove((i + 32) % 64, out _);
                queue.Enqueue(i);
                if (queue.Count > 64)
                {
                    queue.TryDequeue(out _);
                    queue.TryDequeue(out _);
                }
            }
        }, TestContext.Current.CancellationToken);

        try
        {
            for (var i = 0; i < 2_000; i++)
            {
                Consistent<IDictionary<int, int>>(dictionary);
                Consistent<IReadOnlyDictionary<int, int>>(dictionary);
                Consistent<IEnumerable<int>>(queue);
                Consistent<IReadOnlyCollection<int>>(queue);
                ConsistentOrFailed<ICollection<KeyValuePair<int, int>>>(dictionary);
                ConsistentOrFailed<object>(dictionary);
                ConsistentOrFailed<object>(queue);
            }
        }
        finally
        {
            Volatile.Write(ref completed, true);
            await modification;
        }

        static void Consistent<T>(T value)
        {
            var binary = TinyhandSerializer.Serialize(value);
            var reader = new TinyhandReader(binary);
            Assert.True(reader.TrySkip());
            Assert.True(reader.End);
            Assert.NotNull(TinyhandSerializer.Clone(value));
        }

        static void ConsistentOrFailed<T>(T value)
        {
            try
            {
                Consistent(value);
            }
            catch (TinyhandException ex)
            {
                Assert.Contains("modified", ex.InnerException?.Message ?? ex.Message);
            }
        }
    }

    [Fact]
    public void ModifiedCollectionIsRejected()
    {
        foreach (var difference in new[] { -1, 1 })
        {
            // The number of elements differs from the count.
            Rejected<ICollection<int>>(new WrongCount<int>([1, 2, 3], difference));
            Rejected<IReadOnlyCollection<int>>(new WrongCount<int>([1, 2, 3], difference));
            Rejected<IEnumerable<int>>(new WrongCount<int>([1, 2, 3], difference));
            Rejected<IDictionary<int, int>>(new WrongCountDictionary<int, int>(new() { [1] = 2, [3] = 4 }, difference));
            Rejected<object>(new WrongCount<int>([1, 2, 3], difference));
        }

        static void Rejected<T>(T value)
        {
            Assert.Contains("modified", Assert.Throws<TinyhandException>(() => TinyhandSerializer.Serialize(value)).InnerException!.Message);
            Assert.Contains("modified", Assert.Throws<TinyhandException>(() => TinyhandSerializer.Clone(value)).Message);
        }
    }

    [Fact]
    public void SequenceIsEnumeratedOnceWhenCloned()
    {
        // The sequence was enumerated to count its elements, and then again to clone them.
        var queue = new Queue<int>([1, 2, 3]);
        Assert.Equal([1, 2, 3], TinyhandSerializer.Clone(Consuming())!);
        Assert.Empty(queue);

        var count = 0;
        Assert.Equal([1, 2], TinyhandSerializer.Clone(Growing())!);
        Assert.Equal(1, count);
        Assert.Equal(TinyhandSerializer.Serialize(new[] { 1, 2, 3 }), TinyhandSerializer.Serialize(Growing()));

        IEnumerable<int> Consuming()
        {
            while (queue.TryDequeue(out var x))
            {
                yield return x;
            }
        }

        IEnumerable<int> Growing()
        {
            count++;
            for (var i = 0; i <= count; i++)
            {
                yield return i + 1;
            }
        }
    }

    [Fact]
    public void CloneKeepsTheComparer()
    {
        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        var descending = Comparer<int>.Create((x, y) => y.CompareTo(x));

        Assert.Contains("A", TinyhandSerializer.Clone(new HashSet<string>(ignoreCase) { "a" })!);
        Assert.Contains("A", TinyhandSerializer.Clone<ISet<string>>(new HashSet<string>(ignoreCase) { "a" })!);
        Assert.Contains("A", TinyhandSerializer.Clone(ImmutableHashSet.Create(ignoreCase, "a"))!);
        Assert.Contains("A", TinyhandSerializer.Clone<IImmutableSet<string>>(ImmutableHashSet.Create(ignoreCase, "a"))!);
        Assert.Equal([3, 2, 1], TinyhandSerializer.Clone(ImmutableSortedSet.Create(descending, 1, 2, 3))!.ToArray());
        Assert.Equal([3, 2, 1], TinyhandSerializer.Clone(new SortedSet<int>(descending) { 1, 2, 3 })!.ToArray());
        Assert.Equal([3, 2, 1], TinyhandSerializer.Clone(new OrderedList<int>(descending) { 1, 2, 3 })!.ToArray());

        Dictionary<string, int> dictionary = new(ignoreCase) { ["a"] = 1 };
        Assert.True(TinyhandSerializer.Clone(dictionary)!.ContainsKey("A"));
        Assert.True(TinyhandSerializer.Clone<IDictionary<string, int>>(dictionary)!.ContainsKey("A"));
        Assert.True(TinyhandSerializer.Clone<IReadOnlyDictionary<string, int>>(dictionary)!.ContainsKey("A"));
        Assert.True(TinyhandSerializer.Clone<IDictionary<string, int>>(new ConcurrentDictionary<string, int>(dictionary, ignoreCase))!.ContainsKey("A"));
        Assert.True(TinyhandSerializer.Clone<IReadOnlyDictionary<string, int>>(new ConcurrentDictionary<string, int>(dictionary, ignoreCase))!.ContainsKey("A"));
        Assert.True(TinyhandSerializer.Clone(new ConcurrentDictionary<string, int>(dictionary, ignoreCase))!.ContainsKey("A"));
        Assert.True(TinyhandSerializer.Clone(new OrderedDictionary<string, int>(dictionary, ignoreCase))!.ContainsKey("A"));
        Assert.True(TinyhandSerializer.Clone(dictionary.ToImmutableDictionary(ignoreCase))!.ContainsKey("A"));
        Assert.True(TinyhandSerializer.Clone<IImmutableDictionary<string, int>>(dictionary.ToImmutableDictionary(ignoreCase))!.ContainsKey("A"));

        KeyValuePair<int, int>[] pairs = [new(1, 1), new(2, 2), new(3, 3)];
        Assert.Equal([3, 2, 1], TinyhandSerializer.Clone(pairs.ToImmutableSortedDictionary(descending))!.Keys);
        Assert.Equal([3, 2, 1], TinyhandSerializer.Clone(new SortedDictionary<int, int>(new Dictionary<int, int>(pairs), descending))!.Keys);
        Assert.Equal([3, 2, 1], TinyhandSerializer.Clone(new SortedList<int, int>(new Dictionary<int, int>(pairs), descending))!.Keys);
        Assert.Equal([3, 2, 1], TinyhandSerializer.Clone(new OrderedKeyValueList<int, int>(new Dictionary<int, int>(pairs), descending))!.Keys);
    }

    [Fact]
    public void DeserializationKeepsTheComparerOfAMember()
    {
        // The comparer of a dictionary was kept, but the comparer of a set was replaced by the default one.
        var source = new ComparerMembers();
        source.HashSet.Add("a");
        source.Set.Add("a");
        source.Dictionary.Add("a", 1);
        source.ImmutableHashSet = source.ImmutableHashSet.Add("a");
        source.ImmutableDictionary = source.ImmutableDictionary.Add("a", 1);
        source.ImmutableSet = source.ImmutableSet.Add("a");
        source.ImmutableMap = source.ImmutableMap.Add("a", 1);
        source.ImmutableSortedSet = source.ImmutableSortedSet.Union(["a", "b"]);
        source.ImmutableSortedDictionary = source.ImmutableSortedDictionary.Add("a", 1).Add("b", 2);

        foreach (var x in new[] { TinyhandSerializer.Deserialize<ComparerMembers>(TinyhandSerializer.Serialize(source))!, TinyhandSerializer.Clone(source)! })
        {
            Assert.Equal(["a"], x.HashSet);
            Assert.Contains("A", x.HashSet);
            Assert.Equal(["a"], x.Set);
            Assert.Contains("A", x.Set);
            Assert.Equal(["a"], x.Dictionary.Keys);
            Assert.True(x.Dictionary.ContainsKey("A"));
            Assert.Equal(["a"], x.ImmutableHashSet);
            Assert.Contains("A", x.ImmutableHashSet);
            Assert.Equal(["a"], x.ImmutableDictionary.Keys);
            Assert.True(x.ImmutableDictionary.ContainsKey("A"));
            Assert.Equal(["a"], x.ImmutableSet);
            Assert.Contains("A", x.ImmutableSet);
            Assert.Equal(["a"], x.ImmutableMap.Keys);
            Assert.True(x.ImmutableMap.ContainsKey("A"));
            Assert.Equal(["b", "a"], x.ImmutableSortedSet);
            Assert.Equal(["b", "a"], x.ImmutableSortedDictionary.Keys);
        }

        // An untrusted source must not use the comparer, because it may not be resistant to hash collisions.
        var options = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData };
        var untrusted = TinyhandSerializer.Deserialize<ComparerMembers>(TinyhandSerializer.Serialize(source), options)!;
        Assert.DoesNotContain("A", untrusted.HashSet);
        Assert.DoesNotContain("A", untrusted.Set);
        Assert.False(untrusted.Dictionary.ContainsKey("A"));
        Assert.DoesNotContain("A", untrusted.ImmutableHashSet);
        Assert.False(untrusted.ImmutableDictionary.ContainsKey("A"));
        Assert.DoesNotContain("A", untrusted.ImmutableSet);
        Assert.False(untrusted.ImmutableMap.ContainsKey("A"));
        Assert.Contains("a", untrusted.HashSet);
        Assert.True(untrusted.ImmutableMap.ContainsKey("a"));
    }

    [Fact]
    public void DefaultArraySegmentCanBeCloned()
    {
        Assert.Null(TinyhandSerializer.Clone(default(ArraySegment<byte>)).Array);
        Assert.Null(TinyhandSerializer.Clone(new SegmentMember())!.Segment.Array);
        Assert.Equal([2, 3], TinyhandSerializer.Clone(new ArraySegment<byte>([1, 2, 3, 4], 1, 2)).ToArray());
    }

    [Fact]
    public void Utf8StringHasAFormatter()
    {
        Utf8String value = new("漢字"u8);
        var binary = TinyhandSerializer.Serialize("漢字");
        Assert.Equal(binary, TinyhandSerializer.Serialize(value));
        Assert.Equal(value, TinyhandSerializer.Deserialize<Utf8String>(binary));
        Assert.Equal(value, TinyhandSerializer.Clone(value));
        Assert.Equal(default, TinyhandSerializer.Reconstruct<Utf8String>());
        Assert.Equal(binary, TinyhandSerializer.Serialize<Utf8String?>(value));
        Assert.Equal(value, TinyhandSerializer.Deserialize<Utf8String?>(binary));
        Assert.Null(TinyhandSerializer.Deserialize<Utf8String?>([MessagePackCode.Nil]));

        var map = new Dictionary<int, Utf8String> { [1] = value };
        Assert.Equal(map, TinyhandSerializer.Deserialize<Dictionary<int, Utf8String>>(TinyhandSerializer.Serialize(map)));

        var member = new Utf8StringMembers { Array = [value, default], List = [value], Map = map };
        foreach (var x in new[] { TinyhandSerializer.Deserialize<Utf8StringMembers>(TinyhandSerializer.Serialize(member))!, TinyhandSerializer.Clone(member)! })
        {
            Assert.Equal(member.Array, x.Array);
            Assert.Equal(member.List, x.List);
            Assert.Equal(member.Map, x.Map);
        }
    }

    [Fact]
    public void InvalidGroupsAreRejected()
    {
        // [key, nil] instead of [key, elements].
        byte[] grouping = [0x92, 1, MessagePackCode.Nil];
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<IGrouping<int, int>>(grouping));

        // A group is nil.
        byte[] lookup = [0x91, MessagePackCode.Nil];
        Assert.IsNotType<NullReferenceException>(Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<ILookup<int, int>>(lookup)).InnerException);
    }

    [Fact]
    public void LookupIsAskedForANullKey()
    {
        var lookup = TinyhandSerializer.Deserialize<ILookup<string, int>>(TinyhandSerializer.Serialize(new[] { 1, 2 }.ToLookup(x => x.ToString())))!;
        Assert.True(lookup.Contains("1"));
        Assert.Equal([1], lookup["1"]);
        Assert.False(lookup.Contains(null!));
        Assert.Empty(lookup[null!]);
        Assert.Empty(lookup["3"]);
    }

    [Fact]
    public void DuplicateKeysOfAnObjectMap()
    {
        // {1:2, 1:3}
        byte[] binary = [0x82, 1, 2, 1, 3];
        Assert.Equal(new Dictionary<int, int> { [1] = 2 }, TinyhandSerializer.Deserialize<Dictionary<int, int>>(binary));
        var map = Assert.IsType<Dictionary<object, object>>(TinyhandSerializer.Deserialize<object>(binary));
        Assert.Equal((byte)2, Assert.Single(map).Value);

        // {nil:1}
        Assert.Contains("nil", Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<object>([0x81, MessagePackCode.Nil, 1])).InnerException!.Message);
    }

    private sealed class WrongCount<T>(List<T> list, int difference) : ICollection<T>, ICollection, IReadOnlyCollection<T>
    {
        public int Count => list.Count + difference;

        public bool IsReadOnly => true;

        public bool IsSynchronized => false;

        public object SyncRoot => list;

        public void Add(T item) => throw new NotSupportedException();

        public void Clear() => throw new NotSupportedException();

        public bool Contains(T item) => list.Contains(item);

        public void CopyTo(T[] array, int arrayIndex) => list.CopyTo(array, arrayIndex);

        public void CopyTo(Array array, int index) => ((ICollection)list).CopyTo(array, index);

        public bool Remove(T item) => throw new NotSupportedException();

        public IEnumerator<T> GetEnumerator() => list.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => list.GetEnumerator();
    }

    private sealed class WrongCountDictionary<TKey, TValue>(Dictionary<TKey, TValue> dictionary, int difference) : IDictionary<TKey, TValue>
        where TKey : notnull
    {
        public int Count => dictionary.Count + difference;

        public bool IsReadOnly => true;

        public ICollection<TKey> Keys => dictionary.Keys;

        public ICollection<TValue> Values => dictionary.Values;

        public TValue this[TKey key]
        {
            get => dictionary[key];
            set => throw new NotSupportedException();
        }

        public void Add(TKey key, TValue value) => throw new NotSupportedException();

        public void Add(KeyValuePair<TKey, TValue> item) => throw new NotSupportedException();

        public void Clear() => throw new NotSupportedException();

        public bool Contains(KeyValuePair<TKey, TValue> item) => dictionary.Contains(item);

        public bool ContainsKey(TKey key) => dictionary.ContainsKey(key);

        public void CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex) => ((ICollection<KeyValuePair<TKey, TValue>>)dictionary).CopyTo(array, arrayIndex);

        public bool Remove(TKey key) => throw new NotSupportedException();

        public bool Remove(KeyValuePair<TKey, TValue> item) => throw new NotSupportedException();

        public bool TryGetValue(TKey key, out TValue value) => dictionary.TryGetValue(key, out value!);

        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => dictionary.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => dictionary.GetEnumerator();
    }
}

[TinyhandObject]
public partial class NullableElements<T>
{
    [Key(0)]
    public T[] Array { get; set; } = [];
}

[TinyhandObject]
public partial class SegmentMember
{
    [Key(0)]
    public ArraySegment<byte> Segment { get; set; }
}

[TinyhandObject]
public partial class Utf8StringMembers
{
    [Key(0)]
    public Utf8String[] Array { get; set; } = [];

    [Key(1)]
    public List<Utf8String> List { get; set; } = [];

    [Key(2)]
    public Dictionary<int, Utf8String> Map { get; set; } = [];
}

[TinyhandObject]
public partial class ComparerMembers
{
    private static readonly Comparer<string> Descending = Comparer<string>.Create((x, y) => string.CompareOrdinal(y, x));

    [Key(0)]
    public HashSet<string> HashSet { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [Key(1)]
    public ISet<string> Set { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    [Key(2)]
    public Dictionary<string, int> Dictionary { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [Key(3)]
    public ImmutableHashSet<string> ImmutableHashSet { get; set; } = ImmutableHashSet<string>.Empty.WithComparer(StringComparer.OrdinalIgnoreCase);

    [Key(4)]
    public ImmutableDictionary<string, int> ImmutableDictionary { get; set; } = ImmutableDictionary<string, int>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

    [Key(5)]
    public IImmutableSet<string> ImmutableSet { get; set; } = ImmutableHashSet<string>.Empty.WithComparer(StringComparer.OrdinalIgnoreCase);

    [Key(6)]
    public IImmutableDictionary<string, int> ImmutableMap { get; set; } = ImmutableDictionary<string, int>.Empty.WithComparers(StringComparer.OrdinalIgnoreCase);

    [Key(7)]
    public ImmutableSortedSet<string> ImmutableSortedSet { get; set; } = ImmutableSortedSet<string>.Empty.WithComparer(Descending);

    [Key(8)]
    public ImmutableSortedDictionary<string, int> ImmutableSortedDictionary { get; set; } = ImmutableSortedDictionary<string, int>.Empty.WithComparers(Descending);
}
