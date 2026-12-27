// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Text;
using Arc.Collections;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Resolvers;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Collections of immutable elements are copied at once. The clone must be equal to the source, and independent of it.
/// </summary>
public class CollectionCloneTest
{
    [Fact]
    public void ArraysAreCopied()
    {
        Check<decimal>([1.5m, -2m]);
        Check<Guid>([Guid.NewGuid(), default]);
        Check<string>(["a", null!, string.Empty]);
        Check<TimeSpan>([TimeSpan.FromSeconds(1)]);
        Check<int>([]);
        Check<int?>([1, null]);
        Check<BigInteger>([1, -BigInteger.Pow(10, 60)]);

        static void Check<T>(T[] source)
        {
            var expected = source.ToArray();
            var clone = TinyhandSerializer.Clone(source)!;
            var list = TinyhandSerializer.Clone(source.ToList())!;
            var interfaceList = TinyhandSerializer.Clone<IList<T>>(source.ToList())!;
            var collection = TinyhandSerializer.Clone<ICollection<T>>(source.ToHashSet())!;
            var enumerable = TinyhandSerializer.Clone<IEnumerable<T>>(source)!;
            var observable = TinyhandSerializer.Clone(new ObservableCollection<T>(source))!;
            Array.Clear(source);

            Assert.Equal(expected, clone);
            Assert.Equal(expected, list);
            Assert.Equal(expected, interfaceList);
            Assert.Equal(expected, collection);
            Assert.Equal(expected, enumerable);
            Assert.Equal(expected, observable);

            interfaceList.Add(default!); // The clone of an interface is a List<T> even if the source is an array.
            Assert.Equal(expected.Length + 1, interfaceList.Count);
            Assert.IsType<List<T>>(collection);
        }
    }

    [Fact]
    public void MultiDimensionalArraysAreCopied()
    {
        var two = new int[2, 3];
        var three = new string[2, 3, 4];
        var four = new Guid[2, 3, 4, 5];
        two[1, 2] = 1;
        three[1, 2, 3] = "a";
        four[1, 2, 3, 4] = new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);

        var clone2 = TinyhandSerializer.Clone(two)!;
        var clone3 = TinyhandSerializer.Clone(three)!;
        var clone4 = TinyhandSerializer.Clone(four)!;
        Assert.Equal(two, clone2);
        Assert.Equal(three, clone3);
        Assert.Equal(four, clone4);

        two[1, 2] = 2;
        three[1, 2, 3] = "b";
        four[1, 2, 3, 4] = default;
        Assert.Equal(1, clone2[1, 2]);
        Assert.Equal("a", clone3[1, 2, 3]);
        Assert.NotEqual(default, clone4[1, 2, 3, 4]);

        // The elements of other types are cloned individually.
        var items = new CloneItem[1, 1];
        items[0, 0] = new() { Value = 1 };
        var itemClone = TinyhandSerializer.Clone(items)!;
        items[0, 0].Value = 2;
        Assert.Equal(1, itemClone[0, 0].Value);
    }

    [Fact]
    public void DictionariesAndSetsAreCopied()
    {
        var dictionary = Enumerable.Range(0, 100).ToDictionary(x => "Key" + x, x => x, StringComparer.OrdinalIgnoreCase);
        dictionary.Remove("Key50"); // Leaves a free entry.
        var expected = dictionary.ToArray();
        var clone = TinyhandSerializer.Clone(dictionary)!;
        dictionary["Key1"] = -1;
        dictionary.Add("Added", 1);
        Assert.Equal(expected, clone);
        Assert.Same(StringComparer.OrdinalIgnoreCase, clone.Comparer);
        Assert.Equal(1, clone["KEY1"]);
        clone.Add("Added", 2);
        Assert.Equal(1, dictionary["added"]);

        var set = Enumerable.Range(0, 100).Select(x => "Item" + x).ToHashSet(StringComparer.OrdinalIgnoreCase);
        set.Remove("Item50");
        var expectedSet = set.ToArray();
        var setClone = TinyhandSerializer.Clone(set)!;
        set.Clear();
        Assert.Equal(expectedSet, setClone);
        Assert.Same(StringComparer.OrdinalIgnoreCase, setClone.Comparer);
        Assert.Contains("ITEM1", setClone);

        Assert.Empty(TinyhandSerializer.Clone(new Dictionary<string, int>())!);
        Assert.Empty(TinyhandSerializer.Clone(new HashSet<int>())!);

        // The values of other types are cloned individually.
        var items = new Dictionary<int, CloneItem>() { [1] = new() { Value = 1 }, };
        var itemsClone = TinyhandSerializer.Clone(items)!;
        items[1].Value = 2;
        Assert.Equal(1, itemsClone[1].Value);
    }

    [Fact]
    public void ConcurrentDictionaryKeepsItsEntries()
    {
        var source = new ConcurrentDictionary<string, int>(Enumerable.Range(0, 1_000).Select(x => new KeyValuePair<string, int>("Key" + x, x)), StringComparer.OrdinalIgnoreCase);
        var clone = TinyhandSerializer.Clone(source)!;
        Assert.Equal(source.OrderBy(x => x.Value), clone.OrderBy(x => x.Value));
        Assert.Equal(1, clone["KEY1"]);

        var deserialized = TinyhandSerializer.Deserialize<ConcurrentDictionary<string, int>>(TinyhandSerializer.Serialize(source))!;
        Assert.Equal(source.OrderBy(x => x.Value), deserialized.OrderBy(x => x.Value));
        Assert.True(deserialized.TryAdd("Added", 1));
        Assert.False(deserialized.TryAdd("Added", 2));
        Assert.Empty(TinyhandSerializer.Clone(new ConcurrentDictionary<int, int>())!);
    }

    [Fact]
    public void FormatterOfAnotherResolverIsUsed()
    {
        // The elements can only be copied at once if they are cloned by the built-in formatter.
        var options = TinyhandSerializerOptions.Standard with { Resolver = new NegativeResolver() };
        Assert.Equal([-1, -2], TinyhandSerializer.Clone(new decimal[] { 1, 2, }, options)!);
        Assert.Equal([-1, -2], TinyhandSerializer.Clone(new List<decimal>() { 1, 2, }, options)!);
        Assert.Equal([-1, -2], TinyhandSerializer.Clone<IList<decimal>>(new decimal[] { 1, 2, }, options)!);
        Assert.Equal([-1, -2], TinyhandSerializer.Clone<IEnumerable<decimal>>(new List<decimal>() { 1, 2, }, options)!);
        Assert.Equal([-1, -2], TinyhandSerializer.Clone(new HashSet<decimal>() { 1, 2, }, options)!);
        Assert.Equal([new(-1, 2)], TinyhandSerializer.Clone(new Dictionary<decimal, int>() { [1] = 2, }, options)!);
        Assert.Equal([new(1, -2)], TinyhandSerializer.Clone(new Dictionary<int, decimal>() { [1] = 2, }, options)!);
        var table = new decimal[1, 1];
        table[0, 0] = 1;
        Assert.Equal(-1, TinyhandSerializer.Clone(table, options)![0, 0]);
    }

    [Fact]
    public void FormatterOfTheElementsIsUsed()
    {// The fast path for arrays must not ignore a formatter that replaces the built-in one.
        var options = TinyhandSerializerOptions.Standard with { Resolver = new StarResolver() };
        string[] array = ["a", "b"];
        var expected = Convert.FromHexString("92A12AA12A"); // ["*", "*"]
        Assert.Equal(expected, TinyhandSerializer.Serialize(new ReadOnlyMemory<string>(array), options));
        Assert.Equal(expected, TinyhandSerializer.Serialize(new Memory<string>(array), options));
        Assert.Equal(expected, TinyhandSerializer.Serialize(new ArraySegment<string>(array), options));
        Assert.Equal(expected, TinyhandSerializer.Serialize(new ReadOnlyMemory<string>(["a", "b", "c"], 0, 2), options));
        Assert.Equal(expected, TinyhandSerializer.Serialize(array.ToImmutableArray(), options));

        Assert.Equal(TinyhandSerializer.Serialize(array), TinyhandSerializer.Serialize(new ReadOnlyMemory<string>(array)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(9)]
    [InlineData(20)]
    [InlineData(40)]
    public void OrderOfHashtableDoesNotDependOnTheCapacity(int count)
    {// The number of buckets decides the order of the entries, so a loaded table must grow like a new one.
        var table = new Utf16Hashtable<int>();
        for (var i = 0; i < count; i++)
        {
            table.TryAdd($"key{i}", i);
        }

        var expected = new Utf16Hashtable<int>();
        foreach (var x in table.ToKeyValuePairs())
        {
            expected.TryAdd(x.Key, x.Value);
        }

        var bytes = TinyhandSerializer.Serialize(expected);
        Assert.Equal(bytes, TinyhandSerializer.Serialize(TinyhandSerializer.Clone(table)));
        Assert.Equal(bytes, TinyhandSerializer.Serialize(TinyhandSerializer.Deserialize<Utf16Hashtable<int>>(TinyhandSerializer.Serialize(table))));
    }

    [Fact]
    public void LazyValueIsCreated()
    {
        var clone = TinyhandSerializer.Clone(new Lazy<string>(() => "a"))!;
        Assert.True(clone.IsValueCreated);
        Assert.Equal("a", clone.Value);

        var deserialized = TinyhandSerializer.Deserialize<Lazy<string>>(TinyhandSerializer.Serialize("b"))!;
        Assert.True(deserialized.IsValueCreated);
        Assert.Equal("b", deserialized.Value);
    }

    [Fact]
    public void StringBuilderWithSeveralChunks()
    {
        // The surrogate pair is divided into two chunks.
        var builder = new StringBuilder(16);
        builder.Append(new string('a', 15)).Append('\uD83D');
        builder.Append('\uDE00').Append(new string('b', 10_000));
        Assert.True(builder.GetChunks().GetEnumerator() is var e && e.MoveNext() && e.Current.Length < builder.Length);

        var text = builder.ToString();
        Assert.Equal(TinyhandSerializer.Serialize(text), TinyhandSerializer.Serialize(builder));
        Assert.Equal(text, TinyhandSerializer.Deserialize<StringBuilder>(TinyhandSerializer.Serialize(builder))!.ToString());

        var clone = TinyhandSerializer.Clone(builder)!;
        builder.Clear();
        Assert.Equal(text, clone.ToString());
        Assert.Equal(TinyhandSerializer.Serialize(string.Empty), TinyhandSerializer.Serialize(new StringBuilder()));
        Assert.Equal(string.Empty, TinyhandSerializer.Clone(new StringBuilder())!.ToString());
    }

    [Fact]
    public void LargeBigInteger()
    {
        foreach (var value in new BigInteger[] { 0, -1, 127, 128, -128, -129, BigInteger.Pow(3, 1_000), -BigInteger.Pow(3, 100_000) })
        {
            var bytes = TinyhandSerializer.Serialize(value);
            Assert.Equal(TinyhandSerializer.Serialize(value.ToByteArray()), bytes);
            Assert.Equal(value, TinyhandSerializer.Deserialize<BigInteger>(bytes));
        }
    }

    [Fact]
    public void AddressKeepsItsScope()
    {
        var address = IPAddress.Parse("fe80::1%5");
        var clone = TinyhandSerializer.Clone(address)!;
        Assert.NotSame(address, clone);
        Assert.Equal(address, clone);
        Assert.Equal(5, clone.ScopeId);
        Assert.Equal(new IPEndPoint(address, 80), TinyhandSerializer.Clone(new IPEndPoint(address, 80)));
        Assert.Equal(IPAddress.Loopback, TinyhandSerializer.Clone(IPAddress.Loopback));
    }

    private sealed class NegativeResolver : IFormatterResolver
    {
        public ITinyhandFormatter<T>? TryGetFormatter<T>()
            => typeof(T) == typeof(decimal) ? (ITinyhandFormatter<T>)(object)new NegativeFormatter() : TinyhandSerializerOptions.Standard.Resolver.TryGetFormatter<T>();

        public void RegisterInstantiableTypes()
        {
        }
    }

    private sealed class StarResolver : IFormatterResolver
    {
        public ITinyhandFormatter<T>? TryGetFormatter<T>()
            => typeof(T) == typeof(string) ? (ITinyhandFormatter<T>)(object)new StarFormatter() : TinyhandSerializerOptions.Standard.Resolver.TryGetFormatter<T>();

        public void RegisterInstantiableTypes()
        {
        }
    }

    private sealed class StarFormatter : ITinyhandFormatter<string>
    {
        public void Serialize(ref TinyhandWriter writer, string? value, TinyhandSerializerOptions options) => writer.Write("*");

        public void Deserialize(ref TinyhandReader reader, ref string? value, TinyhandSerializerOptions options) => value = reader.ReadString();

        public string Reconstruct(TinyhandSerializerOptions options) => string.Empty;

        public string? Clone(string? value, TinyhandSerializerOptions options) => value;
    }

    private sealed class NegativeFormatter : ITinyhandFormatter<decimal>
    {
        public void Serialize(ref TinyhandWriter writer, decimal value, TinyhandSerializerOptions options) => throw new NotSupportedException();

        public void Deserialize(ref TinyhandReader reader, ref decimal value, TinyhandSerializerOptions options) => throw new NotSupportedException();

        public decimal Reconstruct(TinyhandSerializerOptions options) => 0;

        public decimal Clone(decimal value, TinyhandSerializerOptions options) => -value;
    }
}

[TinyhandObject]
public partial class CloneItem
{
    [Key(0)]
    public int Value { get; set; }
}
