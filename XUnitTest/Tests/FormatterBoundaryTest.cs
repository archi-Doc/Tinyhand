// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Arc.Collections;
using Tinyhand;
using Tinyhand.Formatters;
using Tinyhand.IO;
using Tinyhand.Resolvers;
using Xunit;

namespace XUnitTest.Tests;

[TinyhandObject]
public partial class StringArrayMembers
{
    [Key(0)]
    public string[] Array { get; set; } = ["initial"];

    [Key(1)]
    public string[]? NullableArray { get; set; }

    [Key(2)]
    public string?[] ArrayOfNullable { get; set; } = ["initial"];

    [Key(3)]
    public string?[]? NullableArrayOfNullable { get; set; }

    [Key(4)]
    public List<string>? List { get; set; }
}

/// <summary>
/// Null, empty, and invalid values are handled by every formatter.
/// </summary>
public class FormatterBoundaryTest
{
    private static readonly TinyhandSerializerOptions Options = TinyhandSerializerOptions.Standard;

    private delegate void WriterAction(ref TinyhandWriter writer);

    [Fact]
    public void NullAndEmptyArraysAreCloned()
    {
        Check<byte>(Builtin.CloneUInt8Array, [1, 200]);
        Check<sbyte>(Builtin.CloneInt8Array, [1, -100]);
        Check<ushort>(Builtin.CloneUInt16Array, [1, 60000]);
        Check<short>(Builtin.CloneInt16Array, [1, -30000]);
        Check<uint>(Builtin.CloneUInt32Array, [1, uint.MaxValue]);
        Check<int>(Builtin.CloneInt32Array, [1, int.MinValue]);
        Check<ulong>(Builtin.CloneUInt64Array, [1, ulong.MaxValue]);
        Check<long>(Builtin.CloneInt64Array, [1, long.MinValue]);
        Check<float>(Builtin.CloneSingleArray, [1, float.NaN]);
        Check<double>(Builtin.CloneDoubleArray, [1, double.Epsilon]);
        Check<bool>(Builtin.CloneBooleanArray, [true, false]);
        Check<char>(Builtin.CloneCharArray, ['a', char.MaxValue]);
        Check<DateTime>(Builtin.CloneDateTimeArray, [DateTime.UnixEpoch, DateTime.MaxValue]);
        Check<Int128>(Builtin.CloneInt128Array, [1, Int128.MinValue]);
        Check<UInt128>(Builtin.CloneUInt128Array, [1, UInt128.MaxValue]);
        Check<string>(Builtin.CloneStringArray, ["a", string.Empty]);

        static void Check<T>(Func<T[]?, T[]?> clone, T[] values)
        {
            Assert.Null(clone(null));
            Assert.Empty(clone([])!);
            var copy = clone(values);
            Assert.Equal(values, copy);
            Assert.NotSame(values, copy);
        }
    }

    [Fact]
    public void ByteListsOfNumbersAreSupported()
    {
        // The formatter of List<byte> writes binary data. These methods treat the elements as numbers, like those of the other types.
        Assert.Equal([MessagePackCode.Nil], Write((ref w) => Builtin.SerializeUInt8List(ref w, null)));
        Assert.Equal([0x90], Write((ref w) => Builtin.SerializeUInt8List(ref w, [])));
        Assert.Equal([0x92, 1, MessagePackCode.UInt8, 200], Write((ref w) => Builtin.SerializeUInt8List(ref w, [1, 200])));
        Assert.Equal([1, 200], Read([0x92, 1, MessagePackCode.UInt8, 200]));
        Assert.Equal([], Read([0x90]));
        Assert.Null(Read([MessagePackCode.Nil]));
        Assert.Equal([MessagePackCode.Nil], Write((ref w) => Builtin.SerializeUInt8Array(ref w, null)));

        static List<byte>? Read(byte[] bytes)
        {
            var reader = new TinyhandReader(bytes);
            return Builtin.DeserializeUInt8List(ref reader);
        }
    }

    [Fact]
    public void NilIsReadAsNullByTheArrayMethods()
    {
        // Generated code tests nil before it calls these methods, and nothing in the library reads byte[] as an array of numbers.
        var reader = new TinyhandReader([MessagePackCode.Nil, MessagePackCode.Nil, 0x91, MessagePackCode.Nil]);
        Assert.Null(Builtin.DeserializeNullableStringArray(ref reader));
        Assert.Null(Builtin.DeserializeUInt8Array(ref reader));
        Assert.Equal([string.Empty], Builtin.DeserializeNullableStringArray(ref reader)!); // A nil element is an empty string.
        Assert.True(reader.End);
    }

    [Fact]
    public void StringArrayMembersKeepNull()
    {
        var value = new StringArrayMembers { Array = ["a", string.Empty], NullableArray = ["b"], ArrayOfNullable = ["c", null], NullableArrayOfNullable = [null, "d"], List = ["e"], };
        foreach (var x in new[] { TinyhandSerializer.Deserialize<StringArrayMembers>(TinyhandSerializer.Serialize(value))!, TinyhandSerializer.Clone(value)! })
        {
            Assert.Equal(value.Array, x.Array);
            Assert.Equal(value.NullableArray, x.NullableArray);
            Assert.Equal(value.ArrayOfNullable, x.ArrayOfNullable);
            Assert.Equal(value.NullableArrayOfNullable, x.NullableArrayOfNullable);
            Assert.Equal(value.List, x.List);
            Assert.NotSame(value.Array, x.Array);
            Assert.NotSame(value.NullableArray, x.NullableArray);
            Assert.NotSame(value.ArrayOfNullable, x.ArrayOfNullable);
        }

        value = new() { NullableArray = [], NullableArrayOfNullable = [], };
        var empty = TinyhandSerializer.Deserialize<StringArrayMembers>(TinyhandSerializer.Serialize(value))!;
        Assert.Empty(empty.NullableArray!);
        Assert.Empty(empty.NullableArrayOfNullable!);

        value = new();
        var bytes = TinyhandSerializer.Serialize(value);
        Assert.Equal([0x95, 0x91, 0xA7, .. "initial"u8, MessagePackCode.Nil, 0x91, 0xA7, .. "initial"u8, MessagePackCode.Nil], bytes[..^1]);
        var none = TinyhandSerializer.Deserialize<StringArrayMembers>(bytes)!;
        Assert.Null(none.NullableArray);
        Assert.Null(none.NullableArrayOfNullable);
        Assert.Null(TinyhandSerializer.Clone(value)!.NullableArray);

        // A nil element of a non-nullable type is an empty string.
        none = TinyhandSerializer.Deserialize<StringArrayMembers>([0x95, 0x91, MessagePackCode.Nil, 0x91, MessagePackCode.Nil, 0x91, MessagePackCode.Nil, 0x91, MessagePackCode.Nil, 0x91, MessagePackCode.Nil])!;
        Assert.Equal([string.Empty], none.Array);
        Assert.Equal([string.Empty], none.NullableArray!);
        Assert.Equal([null], none.ArrayOfNullable);
        Assert.Equal([null], none.NullableArrayOfNullable!);
        Assert.Equal([string.Empty], none.List!);
    }

    [Fact]
    public void MultiDimensionalArraysAreClonedDeeply()
    {
        Check(new TwoDimensionalArrayFormatter<int[]>(), 2, 3);
        Check(new TwoDimensionalArrayFormatter<int[]>(), 0, 3);
        Check(new TwoDimensionalArrayFormatter<int[]>(), 3, 1);
        Check(new ThreeDimensionalArrayFormatter<int[]>(), 2, 3, 4);
        Check(new ThreeDimensionalArrayFormatter<int[]>(), 2, 0, 4);
        Check(new ThreeDimensionalArrayFormatter<int[]>(), 3, 1, 1);
        Check(new FourDimensionalArrayFormatter<int[]>(), 2, 3, 4, 5);
        Check(new FourDimensionalArrayFormatter<int[]>(), 2, 3, 4, 0);
        Check(new FourDimensionalArrayFormatter<int[]>(), 3, 1, 1, 2);

        static void Check<T>(ITinyhandFormatter<T> formatter, params int[] lengths)
            where T : class
        {
            var source = Array.CreateInstance(typeof(int[]), lengths);
            var indices = new int[lengths.Length];
            for (var i = 0; i < source.Length; i++)
            {
                var n = i;
                for (var j = lengths.Length - 1; j >= 0; j--)
                {
                    n = Math.DivRem(n, lengths[j], out indices[j]);
                }

                source.SetValue(new[] { i, i * 1000 }, indices);
            }

            var value = (T)(object)source;
            var reader = new TinyhandReader(Write((ref w) => formatter.Serialize(ref w, value, Options)));
            T? deserialized = default;
            formatter.Deserialize(ref reader, ref deserialized, Options);
            Assert.True(reader.End);
            Assert.Null(formatter.Clone(null, Options));
            Assert.Empty((Array)(object)formatter.Reconstruct(Options)!);
            foreach (var copy in new[] { (Array)(object)formatter.Clone(value, Options)!, (Array)(object)deserialized! })
            {
                Assert.Equal(lengths, Enumerable.Range(0, copy.Rank).Select(copy.GetLength));
                foreach (var (x, y) in source.Cast<int[]>().Zip(copy.Cast<int[]>()))
                {
                    Assert.Equal(x, y);
                    Assert.NotSame(x, y);
                }
            }
        }
    }

    [Fact]
    public void InvalidMultiDimensionalArraysAreRejected()
    {
        // [length, ..., [elements]]
        Reject(new TwoDimensionalArrayFormatter<int>(), "92019105", "9401019105C0", "93020293010101", "93FFFF9105", "9302009105", "93CE00010000CE0001000090");
        Reject(new ThreeDimensionalArrayFormatter<int>(), "9301019105", "940101029105", "94FFFF019105", "9400FFFF90", "94CE00010000CE00010000CE0001000090", "94CE00400000CE00400000CE0010000090");
        Reject(new FourDimensionalArrayFormatter<int>(), "940101019105", "95010101029105", "95FFFF01019105", "95FFFFFFFF9105", "95CE00010000CE00010000CE00010000CE0001000090", "95CE7FFFFFFFCE7FFFFFFFCE7FFFFFFFCE7FFFFFFF90");

        // The product of the lengths is 0, but the runtime cannot create such an array (it threw OutOfMemoryException).
        Reject(new TwoDimensionalArrayFormatter<int>(), "93CE7FFFFFFF0090", "9300CE7FFFFFFF90", "93CE7FFFFFC80090");
        Reject(new ThreeDimensionalArrayFormatter<int>(), "94CE00010000CE000100000090");
        Reject(new FourDimensionalArrayFormatter<int>(), "95CE00010000CE00010000000090");

        // Arrays without elements that the runtime can create.
        Assert.Equal(5, Deserialize(new TwoDimensionalArrayFormatter<int>(), TinyhandSerializer.Serialize(new int[0, 5]))!.GetLength(1));
        Assert.Equal(5, Deserialize(new TwoDimensionalArrayFormatter<int>(), TinyhandSerializer.Serialize(new int[5, 0]))!.GetLength(0));
        Assert.Equal(Array.MaxLength, Deserialize(new TwoDimensionalArrayFormatter<int>(), Convert.FromHexString("93CE7FFFFFC70090"))!.GetLength(0));
        Assert.Equal(65536, Deserialize(new ThreeDimensionalArrayFormatter<int>(), Convert.FromHexString("9400CE00010000CE0001000090"))!.GetLength(2));
        Assert.Equal(65535, Deserialize(new ThreeDimensionalArrayFormatter<int>(), Convert.FromHexString("94CE00010000CDFFFF0090"))!.GetLength(1));
        Assert.Equal(2, Deserialize(new FourDimensionalArrayFormatter<int>(), TinyhandSerializer.Serialize(new int[2, 0, 3, 4]))!.GetLength(0));

        static void Reject<T>(ITinyhandFormatter<T> formatter, params string[] hex)
        {
            foreach (var x in hex)
            {
                var exception = Record.Exception(() => Deserialize(formatter, Convert.FromHexString(x)));
                Assert.Contains("format", Assert.IsType<TinyhandException>(exception).Message, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void TuplesHaveAFixedLength()
    {
        Check(1, new TupleFormatter<int>(), Tuple.Create(1), new ValueTupleFormatter<int>(), ValueTuple.Create(1));
        Check(2, new TupleFormatter<int, int>(), Tuple.Create(1, 2), new ValueTupleFormatter<int, int>(), (1, 2));
        Check(3, new TupleFormatter<int, int, int>(), Tuple.Create(1, 2, 3), new ValueTupleFormatter<int, int, int>(), (1, 2, 3));
        Check(4, new TupleFormatter<int, int, int, int>(), Tuple.Create(1, 2, 3, 4), new ValueTupleFormatter<int, int, int, int>(), (1, 2, 3, 4));
        Check(5, new TupleFormatter<int, int, int, int, int>(), Tuple.Create(1, 2, 3, 4, 5), new ValueTupleFormatter<int, int, int, int, int>(), (1, 2, 3, 4, 5));
        Check(6, new TupleFormatter<int, int, int, int, int, int>(), Tuple.Create(1, 2, 3, 4, 5, 6), new ValueTupleFormatter<int, int, int, int, int, int>(), (1, 2, 3, 4, 5, 6));
        Check(7, new TupleFormatter<int, int, int, int, int, int, int>(), Tuple.Create(1, 2, 3, 4, 5, 6, 7), new ValueTupleFormatter<int, int, int, int, int, int, int>(), (1, 2, 3, 4, 5, 6, 7));
        Check(
            8,
            new TupleFormatter<int, int, int, int, int, int, int, Tuple<int>>(),
            Tuple.Create(1, 2, 3, 4, 5, 6, 7, 8),
            new ValueTupleFormatter<int, int, int, int, int, int, int, ValueTuple<int>>(),
            (1, 2, 3, 4, 5, 6, 7, 8));

        static void Check<TTuple, TValueTuple>(int count, ITinyhandFormatter<TTuple> tupleFormatter, TTuple tuple, ITinyhandFormatter<TValueTuple> valueTupleFormatter, TValueTuple valueTuple)
            where TTuple : class
            where TValueTuple : struct
        {
            var bytes = Write((ref w) => tupleFormatter.Serialize(ref w, tuple, Options));
            Assert.Equal(bytes, Write((ref w) => valueTupleFormatter.Serialize(ref w, valueTuple, Options)));
            Assert.Equal(0x90 + count, bytes[0]);
            Assert.Equal(tuple, Deserialize(tupleFormatter, bytes));
            Assert.Equal(valueTuple, Deserialize(valueTupleFormatter, bytes));
            Assert.Equal(tuple, tupleFormatter.Clone(tuple, Options));
            Assert.Equal(valueTuple, valueTupleFormatter.Clone(valueTuple, Options));

            Assert.Null(Deserialize(tupleFormatter, [MessagePackCode.Nil]));
            Assert.Contains("Nil", Assert.Throws<TinyhandException>(() => Deserialize(valueTupleFormatter, [MessagePackCode.Nil])).Message, StringComparison.Ordinal);
            for (var i = 0; i <= 9; i++)
            {
                if (i != count)
                {
                    byte[] invalid = [(byte)(0x90 + i), .. Enumerable.Repeat((byte)1, i)];
                    Assert.Contains("count", Assert.Throws<TinyhandException>(() => Deserialize(tupleFormatter, invalid)).Message, StringComparison.Ordinal);
                    Assert.Contains("count", Assert.Throws<TinyhandException>(() => Deserialize(valueTupleFormatter, invalid)).Message, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public void DictionariesNeedACount()
    {
        var pairs = new KeyValuePair<int, int>[] { new(3, 4), new(1, 2) };
        var formatter = new MapFormatter<ReadOnlyMap>(static x => new(x, 0));
        var map = new ReadOnlyMap(pairs, 0);
        Assert.Equal([0x82, 3, 4, 1, 2], Write((ref w) => formatter.Serialize(ref w, map, Options)));
        Assert.Equal(pairs, formatter.Clone(map, Options)!);
        Assert.Equal(pairs, Deserialize(formatter, [0x82, 3, 4, 1, 2])!);
        Assert.Equal([MessagePackCode.Nil], Write((ref w) => formatter.Serialize(ref w, null, Options)));
        Assert.Null(formatter.Clone(null, Options));
        Assert.Empty(formatter.Reconstruct(Options));

        // The entries are sorted by the default comparer before they are inserted.
        var sorted = Options with { Security = TinyhandSecurity.TrustedData.WithSortBeforeInsertion(true), };
        var reader = new TinyhandReader([0x82, 3, 4, 1, 2]);
        Assert.Equal(pairs.Reverse(), formatter.Deserialize(ref reader, sorted)!);

        // The count does not match the entries.
        foreach (var difference in new[] { -1, 1 })
        {
            var modified = new ReadOnlyMap(pairs, difference);
            Assert.ThrowsAny<Exception>(() => Write((ref w) => formatter.Serialize(ref w, modified, Options)));
            Assert.ThrowsAny<Exception>(() => formatter.Clone(modified, Options));
        }

        var formatter2 = new MapFormatter<IEnumerable<KeyValuePair<int, int>>>(static x => x);
        Assert.Throws<TinyhandException>(() => Write((ref w) => formatter2.Serialize(ref w, pairs.Where(static x => x.Key > 0), Options)));
        Assert.Throws<TinyhandException>(() => formatter2.Clone(pairs.Where(static x => x.Key > 0), Options));
    }

    [Fact]
    public void RegisteredDictionariesAreCreatedByTheirFactory()
    {
        GeneratedResolver.RegisterDictionary<string, int, SortedDictionaryOfStrings>(static (count, comparer) => new());
        var formatter = GeneratedResolver.Instance.TryGetFormatter<SortedDictionaryOfStrings>()!;
        var value = Deserialize(formatter, [0x82, 0xA1, (byte)'b', 1, 0xA1, (byte)'a', 2])!;
        Assert.Equal([new("a", 2), new("b", 1)], value);
        Assert.Equal(value, formatter.Clone(value, Options));
        Assert.Throws<ArgumentNullException>(() => GeneratedResolver.RegisterDictionary<string, int, SortedDictionaryOfStrings>(null!));
    }

    [Fact]
    public void KeysThatCannotBeComparedAreReportedLikeAnInsertion()
    {
        Check(new OrderedKeyValueListFormatter<int[], int>(), [0x82, 0x91, 1, 1, 0x91, 2, 2]);
        Check(new OrderedListFormatter<int[]>(), [0x92, 0x91, 1, 0x91, 2]);

        static void Check<T>(ITinyhandFormatter<T> formatter, byte[] bytes)
        {
            var exception = Record.Exception(() => Deserialize(formatter, bytes));
            Assert.NotNull(exception);
            var sorted = Record.Exception(() =>
            {
                var reader = new TinyhandReader(bytes);
                return formatter.Deserialize(ref reader, Options with { Security = TinyhandSecurity.TrustedData.WithSortBeforeInsertion(true), });
            });
            Assert.IsType(exception.GetType(), sorted);
            Assert.Equal(exception.Message, sorted.Message);
        }
    }

    [Fact]
    public void OtherCollectionsAreCopied()
    {
        // Neither an array nor a list.
        IList<int> list = new Collection<int> { 1, 2 };
        Assert.Equal(list, TinyhandSerializer.Clone(list)!);
        ICollection<int> collection = new LinkedList<int>([1, 2]);
        Assert.Equal(collection, TinyhandSerializer.Clone(collection)!);
        Assert.Equal([0x92, 1, 2], TinyhandSerializer.Serialize<IEnumerable<int>>(new Queue<int>([1, 2]))); // It has only a read-only count.
        Assert.Equal([1, 2], TinyhandSerializer.Clone<IEnumerable<int>>(new Queue<int>([1, 2]))!);

        var formatter = new GenericCollectionFormatter<int[], Collection<int[]>>();
        var source = new Collection<int[]> { new[] { 1 }, new[] { 2, 3 } };
        var clone = formatter.Clone(source, Options)!;
        Assert.Equal(source, clone);
        Assert.NotSame(source[0], clone[0]);

        Assert.Empty(CollectionCloneHelper.Clone(ReadOnlySequence<int>.Empty, Options));
        Assert.Empty(CollectionCloneHelper.Clone(ReadOnlySpan<int>.Empty, Options));
    }

    [Fact]
    public void GroupsAndLookupsAreEnumerated()
    {
        var formatter = new InterfaceGroupingFormatter<int, int>();
        var grouping = Deserialize(formatter, [0x92, 1, 0x92, 2, 3])!;
        Assert.Equal((1, 2), (grouping.Key, Count(grouping)));
        Assert.Equal((0, 0), (formatter.Reconstruct(Options).Key, formatter.Reconstruct(Options).Count()));
        Assert.Null(formatter.Clone(null, Options));
        Assert.Equal([MessagePackCode.Nil], Write((ref w) => formatter.Serialize(ref w, null, Options)));

        var lookupFormatter = new InterfaceLookupFormatter<int, int>();
        var lookup = Deserialize(lookupFormatter, [0x92, 0x92, 1, 0x91, 2, 0x92, 3, 0x92, 4, 5])!;
        Assert.Equal((2, 2), (lookup.Count, Count(lookup)));
        Assert.Equal([1, 3], lookup.Select(static x => x.Key));
        Assert.Equal([4, 5], lookup[3]);
        Assert.Contains("Duplicate", Assert.Throws<TinyhandException>(() => Deserialize(lookupFormatter, [0x92, 0x92, 1, 0x91, 2, 0x92, 1, 0x91, 3])).Message, StringComparison.Ordinal);

        static int Count(IEnumerable x)
        {
            var count = 0;
            foreach (var item in x)
            {
                Assert.NotNull(item);
                count++;
            }

            return count;
        }
    }

    [Fact]
    public void KeyValueListsAreReused()
    {
        var formatter = new KeyValueListFormatter<int, string>();
        Assert.Equal([MessagePackCode.Nil], Write((ref w) => formatter.Serialize(ref w, null, Options)));
        Assert.Null(formatter.Clone(null, Options));
        Assert.Empty(formatter.Reconstruct(Options));

        var value = new KeyValueList<int, string> { new(1, "a"), new(1, "b") };
        var bytes = Write((ref w) => formatter.Serialize(ref w, value, Options));
        Assert.Equal([0x82, 1, 0xA1, (byte)'a', 1, 0xA1, (byte)'b'], bytes);
        KeyValueList<int, string>? reused = new() { new(5, "c") };
        var instance = reused;
        var reader = new TinyhandReader(bytes);
        formatter.Deserialize(ref reader, ref reused, Options);
        Assert.Same(instance, reused);
        Assert.Equal(value, reused);
        Assert.Equal(value, formatter.Clone(value, Options)!);
    }

    [Fact]
    public void ValuesThatCannotBeNullAreReconstructed()
    {
        // A formatter that returns null for data that is not nil.
        var options = Options with { Resolver = CompositeResolver.Create(new NullFormatter()), };
        var reader = new TinyhandReader([1]);
        Assert.Equal("reconstructed", new LazyFormatter<string>().Deserialize(ref reader, options)!.Value);
        Assert.Equal("reconstructed", new LazyFormatter<string>().Reconstruct(options).Value);

        // A nil value of a map with reference types is replaced, and one of Nullable<T> is kept.
        var table = Deserialize(new Utf16HashtableFormatter<string>(), [0x82, 0xA1, (byte)'a', MessagePackCode.Nil, 0xA1, (byte)'b', 0xA1, (byte)'c'])!;
        Assert.True(table.TryGetValue("a", out var x) && table.TryGetValue("b", out var y) && x == string.Empty && y == "c");
        var table2 = Deserialize(new Utf16HashtableFormatter<int?>(), [0x81, 0xA1, (byte)'a', MessagePackCode.Nil])!;
        Assert.True(table2.TryGetValue("a", out var z) && z is null);
    }

    [Fact]
    public void InvalidScalarsAreRejected()
    {
        foreach (var length in new byte[] { 0, 15, 17 })
        {
            byte[] bytes = [MessagePackCode.Bin8, length, .. new byte[length]];
            Assert.Contains("Size", Assert.Throws<TinyhandException>(() => Deserialize(NativeGuidFormatter.Instance, bytes)).Message, StringComparison.Ordinal);
            Assert.Contains("Size", Assert.Throws<TinyhandException>(() => Deserialize(NativeDecimalFormatter.Instance, bytes)).Message, StringComparison.Ordinal);
        }

        Assert.Equal([MessagePackCode.Nil], Write(static (ref w) => IPAddressFormatter.Instance.Serialize(ref w, null, Options)));
        Assert.Equal([MessagePackCode.Nil], Write(static (ref w) => IPEndPointFormatter.Instance.Serialize(ref w, null, Options)));
        Assert.Null(IPAddressFormatter.Instance.Clone(null, Options));
        Assert.Null(IPEndPointFormatter.Instance.Clone(null, Options));

        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<object>([MessagePackCode.NeverUsed]));
        var options = Options with { Security = TinyhandSecurity.TrustedData.WithRejectDuplicateKeys(true), };
        var exception = Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<object>([0x82, 1, 2, 1, 3], options));
        Assert.Contains("Duplicate", exception.InnerException!.Message, StringComparison.Ordinal);
        Assert.Equal(2, Assert.IsType<Dictionary<object, object>>(TinyhandSerializer.Deserialize<object>([0x82, 1, 2, 2, 3], options)).Count);
    }

    private static byte[] Write(WriterAction action)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            action(ref writer);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static T? Deserialize<T>(ITinyhandFormatter<T> formatter, byte[] bytes)
    {
        var reader = new TinyhandReader(bytes);
        T? value = default;
        formatter.Deserialize(ref reader, ref value, Options);
        Assert.True(reader.End);
        return value;
    }

    private sealed class SortedDictionaryOfStrings : SortedDictionary<string, int>
    {
    }

    private sealed class NullFormatter : ITinyhandFormatter<string>
    {
        public void Serialize(ref TinyhandWriter writer, string? value, TinyhandSerializerOptions options) => writer.Write(1);

        public void Deserialize(ref TinyhandReader reader, ref string? value, TinyhandSerializerOptions options)
        {
            reader.Skip();
            value = null;
        }

        public string Reconstruct(TinyhandSerializerOptions options) => "reconstructed";

        public string? Clone(string? value, TinyhandSerializerOptions options) => value;
    }

    private sealed class ReadOnlyMap(IReadOnlyCollection<KeyValuePair<int, int>> pairs, int difference) : IReadOnlyCollection<KeyValuePair<int, int>>
    {
        public int Count => pairs.Count + difference;

        public IEnumerator<KeyValuePair<int, int>> GetEnumerator() => pairs.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

    private sealed class MapFormatter<TDictionary>(Func<List<KeyValuePair<int, int>>, TDictionary> complete) : DictionaryFormatterBase<int, int, List<KeyValuePair<int, int>>, TDictionary>
        where TDictionary : class, IEnumerable<KeyValuePair<int, int>>
    {
        protected override bool SortOnDeserialize => true;

        protected override List<KeyValuePair<int, int>> Create(TDictionary? reuse, int count, TinyhandSerializerOptions options) => new(count);

        protected override void Add(List<KeyValuePair<int, int>> collection, int index, int key, int value, TinyhandSerializerOptions options) => collection.Add(new(key, value));

        protected override TDictionary Complete(List<KeyValuePair<int, int>> intermediateCollection) => complete(intermediateCollection);
    }
}
