// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Net;
using System.Text;
using Arc.Collections;
using Tinyhand;
using Tinyhand.Formatters;
using Tinyhand.IO;
using Tinyhand.Resolvers;
using Tinyhand.Tests;
using Xunit;

namespace XUnitTest.Tests;

[TinyhandObject]
public partial class Utf8StringLengthClass
{
    [Key(0)]
    public Utf8String Utf8 { get; set; }

    [Key(1)]
    public Utf8String? NullableUtf8 { get; set; }

    [Key(2)]
    public Utf8String[] Utf8Array { get; set; } = [];

    [Key(3)]
    public List<Utf8String> Utf8List { get; set; } = [];
}

/// <summary>
/// The formatters of Utf8String, IP addresses, object, immutable collections, and the lists of Arc.Collections.
/// </summary>
public class OtherFormattersTest
{
    private static readonly TinyhandSerializerOptions Options = TinyhandSerializerOptions.Standard;
    private static readonly TinyhandSerializerOptions Untrusted = Options with { Security = TinyhandSecurity.UntrustedData };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(31)]
    [InlineData(32)] // str 8, which was written but could not be read.
    [InlineData(100)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(65_535)]
    [InlineData(65_536)]
    public void Utf8StringOfEveryLengthIsRead(int length)
    {
        var text = new string('a', length);
        var value = new Utf8String(Encoding.UTF8.GetBytes(text));
        var binary = TinyhandSerializer.Serialize(value);
        Assert.Equal(TinyhandSerializer.Serialize(text), binary); // A normal string.
        Assert.Equal(value, TinyhandSerializer.Deserialize<Utf8String>(binary));
        Assert.Equal(value, TinyhandSerializer.Deserialize<Utf8String?>(binary));
        Assert.Equal(value, TinyhandSerializer.Deserialize<Utf8String>(binary, Untrusted));
        Assert.Equal(value, TinyhandSerializer.DeserializeFromString<Utf8String>(TinyhandSerializer.SerializeToString(value)));
        Assert.Equal(value, TinyhandSerializer.Clone(value));

        // Generated code reads the members itself.
        var source = new Utf8StringLengthClass { Utf8 = value, NullableUtf8 = value, Utf8Array = [value, default], Utf8List = [value] };
        Check(TinyhandSerializer.Deserialize<Utf8StringLengthClass>(TinyhandSerializer.Serialize(source))!);
        Check(TinyhandSerializer.Deserialize<Utf8StringLengthClass>(TinyhandSerializer.Serialize(source), Untrusted)!);
        Check(TinyhandSerializer.DeserializeFromString<Utf8StringLengthClass>(TinyhandSerializer.SerializeToString(source))!);
        Check(TinyhandSerializer.Clone(source)!);

        void Check(Utf8StringLengthClass x)
        {
            Assert.Equal(value, x.Utf8);
            Assert.Equal(value, x.NullableUtf8);
            Assert.Equal(source.Utf8Array, x.Utf8Array);
            Assert.Equal(source.Utf8List, x.Utf8List);
        }
    }

    [Fact]
    public void Utf8StringReadsBinaryDataAndNil()
    {
        var bytes = Enumerable.Range(0, 40).Select(x => (byte)x).ToArray();
        var binary = TinyhandSerializer.Serialize(bytes); // bin 8
        Assert.Equal(MessagePackCode.Bin8, binary[0]);
        Assert.Equal(new Utf8String(bytes), TinyhandSerializer.Deserialize<Utf8String>(binary));
        Assert.Equal(new Utf8String(bytes), TinyhandSerializer.Deserialize<Utf8String?>(binary));
        Assert.Equal(new Utf8String(bytes), TinyhandSerializer.DeserializeFromString<Utf8String>(TinyhandSerializer.SerializeToString(bytes)));
        Assert.True(TinyhandSerializer.Deserialize<Utf8String>([MessagePackCode.Nil]).Span.IsEmpty);
        Assert.NotNull(TinyhandSerializer.Deserialize<Utf8String>([MessagePackCode.Nil]).Value);
        Assert.Null(TinyhandSerializer.Deserialize<Utf8String?>([MessagePackCode.Nil]));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8String>([1]));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8String?>([1]));

        // Generated code: [bin "A", bin "B", [bin "C"], [bin "D"]], and [nil, nil, [nil], [nil]].
        var x = TinyhandSerializer.Deserialize<Utf8StringLengthClass>([0x94, 0xC4, 1, (byte)'A', 0xC4, 1, (byte)'B', 0x91, 0xC4, 1, (byte)'C', 0x91, 0xC4, 1, (byte)'D'])!;
        Assert.Equal(new Utf8String("A"u8), x.Utf8);
        Assert.Equal(new Utf8String("B"u8), x.NullableUtf8);
        Assert.Equal([new Utf8String("C"u8)], x.Utf8Array);
        Assert.Equal([new Utf8String("D"u8)], x.Utf8List);

        x = TinyhandSerializer.Deserialize<Utf8StringLengthClass>([0x94, 0xC0, 0xC0, 0x91, 0xC0, 0x91, 0xC0])!;
        Assert.True(x.Utf8.Span.IsEmpty);
        Assert.Null(x.NullableUtf8);
        Assert.True(x.Utf8Array[0].Span.IsEmpty);
        Assert.True(x.Utf8List[0].Span.IsEmpty);
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8StringLengthClass>([0x94, 1, 0xC0, 0x90, 0x90]));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8StringLengthClass>([0x94, 0xC0, 1, 0x90, 0x90]));
    }

    [Fact]
    public void Utf8StringIsCheckedLikeAString()
    {
        byte[] invalid = [0xA2, 0xFF, 0xFE]; // A string of two bytes that are not UTF-8.
        Assert.Equal(2, TinyhandSerializer.Deserialize<Utf8String>(invalid).Span.Length);
        Assert.Equal(2, TinyhandSerializer.Deserialize<Utf8StringLengthClass>([0x94, .. invalid, .. invalid, 0x90, 0x90])!.NullableUtf8!.Value.Span.Length);

        // The validation was skipped unless the whole input was checked in advance, as it is for untrusted data.
        var validating = Options with { Security = TinyhandSecurity.TrustedData.WithValidateStringValues(true) };
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<string>(invalid, validating));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8String>(invalid, validating));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8String?>(invalid, validating));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8StringLengthClass>([0x94, .. invalid, 0xC0, 0x90, 0x90], validating));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8StringLengthClass>([0x94, 0xA0, .. invalid, 0x90, 0x90], validating));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8String>(invalid, Untrusted));

        // Binary data is not text.
        byte[] binary = [0xC4, 2, 0xFF, 0xFE];
        Assert.Equal(2, TinyhandSerializer.Deserialize<Utf8String>(binary, validating).Span.Length);
        Assert.Equal(2, TinyhandSerializer.Deserialize<Utf8String>(binary, Untrusted).Span.Length);

        // A string counts as a string, and binary data as binary data.
        var text = TinyhandSerializer.Serialize(new string('a', 20));
        var bytes = TinyhandSerializer.Serialize(new byte[20]);
        var shortStrings = Options with { Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandSecurity.TrustedData.Limits with { MaximumStringBytes = 10 }) };
        var shortBinary = Options with { Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandSecurity.TrustedData.Limits with { MaximumBinaryBytes = 10 }) };
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<string>(text, shortStrings));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8String>(text, shortStrings));
        Assert.Equal(20, TinyhandSerializer.Deserialize<Utf8String>(bytes, shortStrings).Span.Length);
        Assert.Equal(20, TinyhandSerializer.Deserialize<Utf8String>(text, shortBinary).Span.Length);
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Utf8String>(bytes, shortBinary));
    }

    [Fact]
    public void AddressBytesArePinned()
    {
        // The port is written in the byte order of the computer, which is little-endian here.
        Assert.Equal("C404C0A80001", Convert.ToHexString(TinyhandSerializer.Serialize(IPAddress.Parse("192.168.0.1"))));
        Assert.Equal("C41000000000000000000000000000000001", Convert.ToHexString(TinyhandSerializer.Serialize(IPAddress.IPv6Loopback)));
        Assert.Equal("C408C0A80001D2040000", Convert.ToHexString(TinyhandSerializer.Serialize(new IPEndPoint(IPAddress.Parse("192.168.0.1"), 1234))));
        Assert.Equal("C41400000000000000000000000000000001D2040000", Convert.ToHexString(TinyhandSerializer.Serialize(new IPEndPoint(IPAddress.IPv6Loopback, 1234))));
        Assert.Equal([MessagePackCode.Nil], TinyhandSerializer.Serialize<IPAddress?>(null));
        Assert.Equal([MessagePackCode.Nil], TinyhandSerializer.Serialize<IPEndPoint?>(null));

        // An address with a scope has 16 bytes too.
        var scoped = IPAddress.Parse("fe80::1%3");
        Assert.Equal(18, TinyhandSerializer.Serialize(scoped).Length);
        Assert.Equal(22, TinyhandSerializer.Serialize(new IPEndPoint(scoped, 1)).Length);
    }

    [Fact]
    public void ImmutableSortedCollectionsKeepTheComparerWhenElementsAreCloned()
    {
        // The elements must be cloned here, so the collection is built again. It was built with the default comparer.
        var byFirst = Comparer<int[]>.Create((x, y) => y[0].CompareTo(x[0]));
        var sortedSet = ImmutableSortedSet.Create<int[]>(byFirst, [1], [2], [3]);
        var sortedSetClone = TinyhandSerializer.Clone(sortedSet)!;
        Assert.Same(sortedSet.KeyComparer, sortedSetClone.KeyComparer);
        Assert.Equal([3, 2, 1], sortedSetClone.Select(x => x[0]));
        Assert.NotSame(sortedSet[0], sortedSetClone[0]);

        var ignoreCase = StringComparer.OrdinalIgnoreCase;
        var byLength = EqualityComparer<int[]>.Create((x, y) => x!.Length == y!.Length, x => x.Length);
        var sortedMap = ImmutableSortedDictionary.Create<string, int[]>(ignoreCase, byLength).Add("a", [1]).Add("B", [2]);
        var sortedMapClone = TinyhandSerializer.Clone(sortedMap)!;
        Assert.Same(sortedMap.KeyComparer, sortedMapClone.KeyComparer);
        Assert.Same(sortedMap.ValueComparer, sortedMapClone.ValueComparer);
        Assert.Equal(["a", "B"], sortedMapClone.Keys);
        Assert.True(sortedMapClone.ContainsKey("A"));
        Assert.NotSame(sortedMap["a"], sortedMapClone["a"]);

        // Entries were lost when the default comparer treats keys as equal that the comparer of the collection distinguishes.
        var softHyphen = "a" + (char)0xAD + "b";
        var ordinalMap = ImmutableSortedDictionary.Create<string, int[]>(StringComparer.Ordinal).Add("ab", [1]).Add(softHyphen, [2]);
        Assert.Equal(2, TinyhandSerializer.Clone(ordinalMap)!.Count);
        var ordinalSet = ImmutableSortedSet.Create(Comparer<(string, int)>.Create((x, y) => string.CompareOrdinal(x.Item1, y.Item1)), ("ab", 1), (softHyphen, 1));
        Assert.Equal(2, TinyhandSerializer.Clone(ordinalSet)!.Count);

        // Collections that need no clone of their elements are their own clone.
        var numbers = ImmutableSortedSet.Create(Comparer<int>.Create((x, y) => y.CompareTo(x)), 1, 2, 3);
        Assert.Same(numbers, TinyhandSerializer.Clone(numbers));
    }

    [Fact]
    public void OrderedListIsBuiltAsWithAdd()
    {
        // The formatter appends an element that belongs at the end, and copies elements at once. The result must be the list that Add() builds.
        var random = new Random(1);
        foreach (var count in new[] { 0, 1, 2, 15, 16, 17, 300 })
        {
            foreach (var mode in new[] { 0, 1, 2 })
            {// Random keys, sorted keys with duplicates, descending keys. The second number tells equal keys apart.
                var keys = Enumerable.Range(0, count).Select(i => mode == 0 ? random.Next(5) : (mode == 1 ? i / 3 : count - i)).ToArray();
                foreach (var options in new[] { Options, Untrusted })
                {
                    // Elements that are cloned one by one.
                    Check(Comparer<(int Key, int Seq)>.Create((x, y) => x.Key.CompareTo(y.Key)), keys.Select((x, i) => (x, i)).ToArray(), options);
                    Check(Comparer<(int Key, int Seq)>.Create((x, y) => y.Key.CompareTo(x.Key)), keys.Select((x, i) => (x, i)).ToArray(), options);

                    // Elements that are copied at once.
                    Check(Comparer<long>.Create((x, y) => (x >> 32).CompareTo(y >> 32)), keys.Select((x, i) => ((long)x << 32) | (uint)i).ToArray(), options);
                    Check(null, keys, options);
                    Check(null, keys.Select(x => x * 0.5).ToArray(), options);
                    Check(null, keys.Select(x => x == 1 ? double.NaN : x * 0.5).ToArray(), options); // NaN is the smallest number.

                    // A comparer that ignores the case, and null.
                    var strings = keys.Select((x, i) => x == 1 ? null : ((i & 1) == 0 ? "k" : "K") + (char)('a' + (x % 26))).ToArray();
                    Check(StringComparer.OrdinalIgnoreCase, strings, options);
                    Check(null, strings, options);

                    // A reference type that is only comparable at run time: the list does not use its comparer.
                    Check(null, keys.Select((x, i) => x == 1 ? null : (object)new RuntimeComparable(x, i)).ToArray(), options with { Resolver = RuntimeComparableResolver.Instance });
                }
            }
        }

        Assert.Equal([1, 2, 2, 3], TinyhandSerializer.Clone(new OrderedList<int> { 2, 3, 1, 2 })!);
        Assert.Equal([null, "a", "b"], TinyhandSerializer.Deserialize<OrderedList<string?>>(TinyhandSerializer.Serialize(new string?[] { "b", null, "a" }))!);

        // Elements that must be cloned are cloned.
        var arrays = new OrderedList<int[]>(Comparer<int[]>.Create((x, y) => x[0].CompareTo(y[0]))) { new[] { 2 }, new[] { 1 } };
        var arraysClone = TinyhandSerializer.Clone(arrays)!;
        Assert.Equal([1, 2], arraysClone.Select(x => x[0]));
        Assert.NotSame(arrays[0], arraysClone[0]);

        static void Check<T>(IComparer<T>? comparer, T[] input, TinyhandSerializerOptions options)
        {
            var expected = new OrderedList<T>(comparer);
            foreach (var x in input)
            {
                expected.Add(x);
            }

            var formatter = new OrderedListFormatter<T>();
            var elementFormatter = options.Resolver.GetFormatter<T>();
            var writer = TinyhandWriter.CreateFromBytePool();
            byte[] bytes;
            try
            {
                writer.WriteArrayHeader(input.Length);
                foreach (var x in input)
                {
                    elementFormatter.Serialize(ref writer, x, options);
                }

                bytes = writer.FlushAndGetArray();
            }
            finally
            {
                writer.Dispose();
            }

            // A list that is reused keeps its comparer.
            OrderedList<T>? list = new(comparer);
            if (input.Length > 0)
            {
                list.Add(input[0]);
            }

            var reused = list;
            var reader = new TinyhandReader(bytes);
            formatter.Deserialize(ref reader, ref list, options);
            Assert.True(reader.End);
            Assert.Same(reused, list);
            Assert.True(expected.SequenceEqual(list!), $"Deserialize {typeof(T).Name}[{input.Length}]");

            var clone = formatter.Clone(list, options)!;
            Assert.NotSame(list, clone);
            Assert.Same(list!.Comparer, clone.Comparer);
            Assert.True(expected.SequenceEqual(clone), $"Clone {typeof(T).Name}[{input.Length}]");

            // The clone of a list whose order was broken through its base type is sorted, as Add() sorts it.
            var broken = new OrderedList<T>(comparer);
            ((UnorderedList<T>)broken).AddRange(input);
            Assert.True(expected.SequenceEqual(formatter.Clone(broken, options)!), $"Clone of unsorted {typeof(T).Name}[{input.Length}]");
        }
    }

    [Fact]
    public void OrderedKeyValueListCloneKeepsEqualKeysInOrder()
    {
        var descending = Comparer<int>.Create((x, y) => y.CompareTo(x));
        var source = new OrderedKeyValueList<int, int>(descending) { { 1, 10 }, { 2, 20 }, { 1, 11 }, { 1, 12 } };
        var clone = TinyhandSerializer.Clone(source)!;
        Assert.NotSame(source, clone);
        Assert.Same(source.Comparer, clone.Comparer);
        KeyValuePair<int, int>[] expected = [new(2, 20), new(1, 10), new(1, 11), new(1, 12)];
        Assert.Equal(expected, clone.ToArray());

        // The copy is independent, and still sorted.
        clone.Add(3, 30);
        Assert.Equal(4, source.Count);
        Assert.Equal(3, clone.First().Key);

        // Values that must be cloned are cloned.
        var arrays = new OrderedKeyValueList<int, int[]>(descending) { { 1, [1] }, { 2, [2] } };
        var arraysClone = TinyhandSerializer.Clone(arrays)!;
        Assert.Same(descending, arraysClone.Comparer);
        Assert.Equal([2, 1], arraysClone.Keys);
        Assert.NotSame(arrays.Values.First(), arraysClone.Values.First());
        Assert.Equal(arrays.Values.First(), arraysClone.Values.First());
        Assert.Empty(TinyhandSerializer.Clone(new OrderedKeyValueList<int, int>())!);
    }

    [Fact]
    public void ImmutableArraysOfPrimitivesAreReadLikeArrays()
    {
        Check<bool>([true, false, true]);
        Check<sbyte>([1, -100]);
        Check<short>([1, -30000]);
        Check<ushort>([1, 60000]);
        Check<int>([1, int.MinValue, 100_000]);
        Check<uint>([1, uint.MaxValue]);
        Check<long>([1, long.MinValue]);
        Check<ulong>([1, ulong.MaxValue]);
        Check<float>([1, float.NaN]);
        Check<double>([1, double.Epsilon]);
        Check<char>(['a', char.MaxValue]);
        Check<DateTime>([DateTime.UnixEpoch, DateTime.MinValue]);
        Check<Int128>([1, Int128.MinValue]);
        Check<UInt128>([1, UInt128.MaxValue]);
        Check<byte>([1, 200]); // An array of numbers, not binary data.
        Check<Guid>([Guid.Empty, Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e")]);
        Check<DayOfWeek>([DayOfWeek.Friday]);
        Check<string>(["a", "b"]);
        Check<int[]>([[1], [2, 3]]);

        // A nil element is not a number, and a nil string stays null.
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<ImmutableArray<int>>([0x92, 1, MessagePackCode.Nil]));
        Assert.Null(TinyhandSerializer.Deserialize<ImmutableArray<string>>([0x92, 0xA1, (byte)'a', MessagePackCode.Nil])[1]);
        Assert.Equal([1, 2], TinyhandSerializer.Deserialize<ImmutableArray<int>>([0xDC, 0, 2, 1, 2])); // array 16
        Assert.True(TinyhandSerializer.Deserialize<ImmutableArray<int>>([0xDC, 0, 0]) == ImmutableArray<int>.Empty);
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<ImmutableArray<int>>([0x92, 1]));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<ImmutableArray<int>>([0xC4, 1, 1]));

        // The storage of the elements is counted.
        var limited = Options with { Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandSecurity.TrustedData.Limits with { MaximumTotalCollectionBytes = 7 }) };
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<ImmutableArray<int>>([0x92, 1, 2], limited));
        limited = Options with { Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandSecurity.TrustedData.Limits with { MaximumTotalCollectionBytes = 8 }) };
        Assert.Equal([1, 2], TinyhandSerializer.Deserialize<ImmutableArray<int>>([0x92, 1, 2], limited));

        // Numbers cannot nest, so they do not count as a level of nesting.
        var flat = Options with { Security = TinyhandSecurity.TrustedData.WithMaximumObjectGraphDepth(0) };
        Assert.Equal([1, 2], TinyhandSerializer.Deserialize<int[]>([0x92, 1, 2], flat)!);
        Assert.Equal([1, 2], TinyhandSerializer.Deserialize<ImmutableArray<int>>([0x92, 1, 2], flat));

        // A formatter that replaces the built-in one is used, and a resolver without a formatter for the elements still reads an empty array.
        var negative = Options with { Resolver = CompositeResolver.Create([new NegativeIntFormatter()], [Options.Resolver]) };
        Assert.Equal([-1, -2], TinyhandSerializer.Deserialize<ImmutableArray<int>>([0x92, 1, 2], negative));
        var empty = Options with { Resolver = CompositeResolver.Create(new ImmutableArrayFormatter<int>()) };
        Assert.True(TinyhandSerializer.Deserialize<ImmutableArray<int>>([0x90], empty).IsEmpty);
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<ImmutableArray<int>>([0x91, 1], empty));

        static void Check<T>(T[] values)
        {
            var formatter = new ImmutableArrayFormatter<T>();
            foreach (var options in new[] { Options, Untrusted })
            {
                var writer = TinyhandWriter.CreateFromBytePool();
                byte[] bytes;
                try
                {
                    formatter.Serialize(ref writer, ImmutableArray.Create(values), options);
                    bytes = writer.FlushAndGetArray();
                }
                finally
                {
                    writer.Dispose();
                }

                var reader = new TinyhandReader(bytes);
                Assert.Equal(values, formatter.Deserialize(ref reader, options));
                Assert.True(reader.End);
                Assert.Equal(0, reader.Depth);

                reader = new TinyhandReader([0x90]);
                Assert.True(formatter.Deserialize(ref reader, options) == ImmutableArray<T>.Empty);

                // Nil keeps the value.
                var existing = ImmutableArray.Create(values);
                reader = new TinyhandReader([MessagePackCode.Nil]);
                formatter.Deserialize(ref reader, ref existing, options);
                Assert.Equal(values, existing);
                reader = new TinyhandReader([MessagePackCode.Nil]);
                Assert.True(formatter.Deserialize(ref reader, options).IsDefault);
            }
        }
    }

    [Fact]
    public void ObjectFormatterDoesNotBoxDictionaryEntries()
    {
        var table = new Hashtable();
        var dictionary = new Dictionary<string, object>();
        for (var i = 0; i < 100; i++)
        {
            table["key" + i] = "value";
            dictionary["key" + i] = "value";
        }

        foreach (object value in new object[] { table, dictionary })
        {
            var bytes = TinyhandSerializer.Serialize(value);
            var restored = (IDictionary)TinyhandSerializer.Deserialize<object>(bytes)!;
            var clone = (IDictionary)TinyhandSerializer.Clone(value)!;
            Assert.Equal(100, restored.Count);
            Assert.Equal(100, clone.Count);
            Assert.Equal("value", restored["key42"]);
            Assert.Equal("value", clone["key42"]);

            // A boxed DictionaryEntry has 32 bytes. Besides the result, only the enumerator is allocated.
            var perCall = TestHelper.MeasureAllocation(() => TinyhandSerializer.Serialize(value)) / 1000;
            Assert.True(perCall - bytes.Length < 16 * 100, $"{perCall} bytes were allocated for a result of {bytes.Length} bytes.");

            var copy = TestHelper.MeasureAllocation(() => Copy((IDictionary)value)) / 1000;
            perCall = TestHelper.MeasureAllocation(() => TinyhandSerializer.Clone(value)) / 1000;
            Assert.True(perCall - copy < 16 * 100, $"{perCall} bytes were allocated for a clone of {copy} bytes.");
        }

        static object Copy(IDictionary source)
        {
            var copy = new Dictionary<object, object>(source.Count);
            var e = source.GetEnumerator();
            while (e.MoveNext())
            {
                copy.Add(e.Key, e.Value!);
            }

            return copy;
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void ObjectFormatterRejectsADictionaryWithAWrongCount(int difference)
    {
        // The header would not match the entries.
        var table = new WrongCountTable(difference) { ["a"] = 1, ["b"] = 2 };
        Assert.Contains("modified", Assert.Throws<TinyhandException>(() => TinyhandSerializer.Serialize<object>(table)).InnerException!.Message);

        // A clone is built from the entries, so it has no count that could be wrong.
        Assert.Equal(2, ((IDictionary)TinyhandSerializer.Clone<object>(table)!).Count);
    }

    [Fact]
    public void KeyValueListReadsNil()
    {
        Assert.Null(TinyhandSerializer.Deserialize<KeyValueList<int, string>>([MessagePackCode.Nil]));

        // Nil leaves an existing instance as it is.
        var formatter = new KeyValueListFormatter<int, string>();
        KeyValueList<int, string>? reused = new() { new(5, "c") };
        var instance = reused;
        var reader = new TinyhandReader([MessagePackCode.Nil]);
        formatter.Deserialize(ref reader, ref reused, Options);
        Assert.Same(instance, reused);
        Assert.Equal(new KeyValuePair<int, string>(5, "c"), Assert.Single(reused!));
        Assert.True(reader.End);

        reused = null;
        reader = new TinyhandReader([MessagePackCode.Nil]);
        formatter.Deserialize(ref reader, ref reused, Options);
        Assert.Null(reused);
    }

    // The list orders these elements by IComparable<object>. The default comparer of object would use IComparable, which has the opposite order.
    // The second number tells elements with the same key apart.
    private sealed class RuntimeComparable(int key, int seq) : IComparable<object>, IComparable
    {
        public int Key => key;

        public int Seq => seq;

        int IComparable<object>.CompareTo(object? other) => key.CompareTo(((RuntimeComparable)other!).Key);

        int IComparable.CompareTo(object? obj) => obj is RuntimeComparable other ? other.Key.CompareTo(key) : 1;

        public override bool Equals(object? obj) => obj is RuntimeComparable other && other.Key == key && other.Seq == seq;

        public override int GetHashCode() => HashCode.Combine(key, seq);
    }

    private sealed class RuntimeComparableResolver : IFormatterResolver, ITinyhandFormatter<object>
    {
        public static readonly RuntimeComparableResolver Instance = new();

        public ITinyhandFormatter<T>? TryGetFormatter<T>()
            => typeof(T) == typeof(object) ? (ITinyhandFormatter<T>)(object)this : Options.Resolver.TryGetFormatter<T>();

        public void RegisterInstantiableTypes()
        {
        }

        public void Serialize(ref TinyhandWriter writer, object? value, TinyhandSerializerOptions options)
        {
            if (value is RuntimeComparable x)
            {
                writer.Write(((long)x.Key << 32) | (uint)x.Seq);
            }
            else
            {
                writer.WriteNil();
            }
        }

        public void Deserialize(ref TinyhandReader reader, ref object? value, TinyhandSerializerOptions options)
        {
            if (reader.TryReadNil())
            {
                value = null;
            }
            else
            {
                var x = reader.ReadInt64();
                value = new RuntimeComparable((int)(x >> 32), (int)x);
            }
        }

        public object Reconstruct(TinyhandSerializerOptions options) => new RuntimeComparable(0, 0);

        public object? Clone(object? value, TinyhandSerializerOptions options) => value is RuntimeComparable x ? new RuntimeComparable(x.Key, x.Seq) : null;
    }

    private sealed class NegativeIntFormatter : ITinyhandFormatter<int>
    {
        public void Serialize(ref TinyhandWriter writer, int value, TinyhandSerializerOptions options) => writer.Write(-value);

        public void Deserialize(ref TinyhandReader reader, ref int value, TinyhandSerializerOptions options) => value = -reader.ReadInt32();

        public int Reconstruct(TinyhandSerializerOptions options) => 0;

        public int Clone(int value, TinyhandSerializerOptions options) => value;
    }

    private sealed class WrongCountTable(int difference) : Hashtable
    {
        public override int Count => base.Count + difference;
    }
}
