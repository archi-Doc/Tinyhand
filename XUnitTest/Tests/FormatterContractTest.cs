// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Text;
using Arc;
using Arc.Collections;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Resolvers;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Checks what every built-in formatter has to provide: a value survives the conversion to binary and text, a clone is equal but independent,
/// null is kept, and reconstruction yields the documented default.
/// </summary>
public class FormatterContractTest
{
    [Fact]
    public void Scalars()
    {
        Scalar<byte>(200, 0);
        Scalar<sbyte>(-100, 0);
        Scalar<ushort>(60_000, 0);
        Scalar<short>(-30_000, 0);
        Scalar<uint>(4_000_000_000, 0);
        Scalar<int>(-2_000_000_000, 0);
        Scalar<ulong>(ulong.MaxValue, 0);
        Scalar<long>(long.MinValue, 0);
        Scalar<float>(1.5f, 0);
        Scalar<double>(-1.25e100, 0);
        Scalar<bool>(true, false);
        Scalar<char>('漢', '\0');
        Scalar<DateTime>(new DateTime(2026, 12, 24, 1, 2, 3, DateTimeKind.Utc), default);
        Scalar<Int128>(Int128.MinValue, 0);
        Scalar<UInt128>(UInt128.MaxValue, 0);
        Scalar<decimal>(-79228162514264337593543950335m, 0);
        Scalar<TimeSpan>(TimeSpan.FromTicks(-1), default);
        Scalar<DateTimeOffset>(new DateTimeOffset(2026, 12, 24, 1, 2, 3, TimeSpan.FromHours(9)), default);
        Scalar<Guid>(new Guid("0b7ba9ec-9f1b-4bd7-a7a8-6cd48a26bf6c"), default);
        Scalar<BigInteger>(-BigInteger.Pow(10, 60), 0);
        Scalar<Complex>(new Complex(1.5, -2), default);
        Scalar<Struct128>(new Struct128(1, 2), default);
        Scalar<Struct256>(new Struct256(1, 2, 3, 4), default);
        Scalar<KeyValuePair<int, string>>(new(1, "a"), default);
        Scalar<ContractEnum>(ContractEnum.B, ContractEnum.A);
    }

    [Fact]
    public void ReferenceTypes()
    {
        Check("text", string.Empty);
        Check(new Uri("https://example.com/a?b=c"), new Uri("about:blank"));
        Check(new Version(1, 2, 3, 4), new Version());
        Check(new StringBuilder("text"), new StringBuilder(), independent: true);
        Check(new BitArray([true, false, true, true, false, false, true, true, true]), new BitArray(0), independent: true);
        Check(IPAddress.Parse("192.168.0.1"), IPAddress.None);
        Check(IPAddress.Parse("2001:db8::1"), IPAddress.None);
        Check(new IPEndPoint(IPAddress.Loopback, 65535), new IPEndPoint(IPAddress.None, 0), independent: true);
        Check(new IPEndPoint(IPAddress.IPv6Loopback, 1), new IPEndPoint(IPAddress.None, 0), independent: true);
        Check<byte[]>([1, 2, 3], [], independent: true);
        Check<string[]>(["a", "b"], [], independent: true);
        Check<List<string>>(["a", "b"], [], independent: true);
        Check<List<byte>>([1, 2], [], independent: true);
        Check<ContractClass[]>([new() { X = 1 }, new() { X = 2 }], [], independent: true);
        Check<List<ContractClass>>([new() { X = 1 }, new() { X = 2 }], [], independent: true);
        Check(new Lazy<string>(() => "text"), new Lazy<string>(() => string.Empty));
    }

    [Fact]
    public void MemoryTypes()
    {
        byte[] bytes = [1, 2, 3];
        char[] chars = ['a', '漢'];
        int[] integers = [1, 2, 3];
        Bytes<Memory<byte>>(bytes, Memory<byte>.Empty);
        Bytes<ReadOnlyMemory<byte>>(bytes, ReadOnlyMemory<byte>.Empty);
        Bytes<ReadOnlySequence<byte>>(new(bytes), ReadOnlySequence<byte>.Empty);
        Bytes<ArraySegment<byte>>(new(bytes, 1, 2), ArraySegment<byte>.Empty);
        Bytes<Memory<char>>(chars, Memory<char>.Empty);
        Bytes<ReadOnlyMemory<char>>(chars, ReadOnlyMemory<char>.Empty);
        Bytes<Memory<int>>(integers, Memory<int>.Empty);
        Bytes<ReadOnlyMemory<int>>(integers, ReadOnlyMemory<int>.Empty);
        Bytes<ReadOnlySequence<int>>(new(integers), ReadOnlySequence<int>.Empty);
        Bytes<ArraySegment<int>>(new(integers, 1, 2), ArraySegment<int>.Empty);
        Bytes<Memory<byte>?>(bytes, Memory<byte>.Empty);
        Bytes<ReadOnlyMemory<byte>?>(bytes, ReadOnlyMemory<byte>.Empty);
        Bytes<ReadOnlySequence<byte>?>(new(bytes), ReadOnlySequence<byte>.Empty);
        Bytes<ArraySegment<byte>?>(new(bytes, 1, 2), default(ArraySegment<byte>));

        // A clone does not share the memory.
        var clone = TinyhandSerializer.Clone(new Memory<byte>(bytes));
        bytes[0] = 9;
        Assert.Equal(1, clone.Span[0]);

        // An array segment without an array is nil.
        Assert.Equal([MessagePackCode.Nil], TinyhandSerializer.Serialize(default(ArraySegment<byte>)));
        Assert.Equal([MessagePackCode.Nil], TinyhandSerializer.Serialize(default(ArraySegment<int>)));
        Assert.Equal(0, TinyhandSerializer.Deserialize<ArraySegment<int>>([MessagePackCode.Nil]).Count);
        Assert.True(TinyhandSerializer.Deserialize<Memory<char>>([MessagePackCode.Nil]).IsEmpty);
        Assert.True(TinyhandSerializer.Deserialize<ReadOnlyMemory<char>>([MessagePackCode.Nil]).IsEmpty);
    }

    [Fact]
    public void Collections()
    {
        int[] values = [3, 1, 2];
        KeyValuePair<int, string>[] pairs = [new(3, "c"), new(1, "a"), new(2, "b")];
        Check(new LinkedList<int>(values), new LinkedList<int>(), independent: true);
        Check(new Queue<int>(values), new Queue<int>(), independent: true);
        Check(new Stack<int>(values), new Stack<int>(), independent: true);
        Check(new HashSet<int>(values), new HashSet<int>(), independent: true);
        Check(new SortedSet<int>(values), new SortedSet<int>(), independent: true);
        Check(new ObservableCollection<int>(values), new ObservableCollection<int>(), independent: true);
        Check(new ReadOnlyCollection<int>(values), new ReadOnlyCollection<int>([]), independent: true);
        Check(new ConcurrentQueue<int>(values), new ConcurrentQueue<int>(), independent: true);
        Check(new ConcurrentStack<int>(values), new ConcurrentStack<int>(), independent: true);
        Check(new Dictionary<int, string>(pairs), new Dictionary<int, string>(), independent: true);
        Check(new SortedDictionary<int, string>(new Dictionary<int, string>(pairs)), new SortedDictionary<int, string>(), independent: true);
        Check(new SortedList<int, string>(new Dictionary<int, string>(pairs)), new SortedList<int, string>(), independent: true);
        Check(new ConcurrentDictionary<int, string>(pairs), new ConcurrentDictionary<int, string>(), independent: true);
        Check(new ReadOnlyDictionary<int, string>(new Dictionary<int, string>(pairs)), new ReadOnlyDictionary<int, string>(new Dictionary<int, string>()), independent: true);
        Check<IEnumerable<int>>(values, []);
        Check<ICollection<int>>(values, [], independent: true);
        Check<IList<int>>(values, [], independent: true);
        Check<IReadOnlyCollection<int>>(values, [], independent: true);
        Check<IReadOnlyList<int>>(values, [], independent: true);
        Check<ISet<int>>(new HashSet<int>(values), new HashSet<int>(), independent: true);
        Check<IDictionary<int, string>>(new Dictionary<int, string>(pairs), new Dictionary<int, string>(), independent: true);
        Check<IReadOnlyDictionary<int, string>>(new Dictionary<int, string>(pairs), new Dictionary<int, string>(), independent: true);
        Check<ILookup<bool, int>>(values.ToLookup(x => x > 1), Array.Empty<int>().ToLookup(x => x > 1), independent: true);
        Check<IGrouping<bool, int>>(values.GroupBy(x => x > 0).Single(), default!);
    }

    [Fact]
    public void ImmutableCollections()
    {
        int[] values = [3, 1, 2];
        KeyValuePair<int, string>[] pairs = [new(3, "c"), new(1, "a"), new(2, "b")];
        Check(ImmutableList.Create(values), []);
        Check(ImmutableQueue.Create(values), []);
        Check(ImmutableStack.Create(values), []);
        Check(ImmutableHashSet.Create(values), []);
        Check(ImmutableSortedSet.Create(values), []);
        Check(ImmutableDictionary.CreateRange(pairs), ImmutableDictionary<int, string>.Empty);
        Check(ImmutableSortedDictionary.CreateRange(pairs), ImmutableSortedDictionary<int, string>.Empty);
        Check<IImmutableList<int>>(ImmutableList.Create(values), ImmutableList<int>.Empty);
        Check<IImmutableQueue<int>>(ImmutableQueue.Create(values), ImmutableQueue<int>.Empty);
        Check<IImmutableStack<int>>(ImmutableStack.Create(values), ImmutableStack<int>.Empty);
        Check<IImmutableSet<int>>(ImmutableHashSet.Create(values), ImmutableHashSet<int>.Empty);
        Check<IImmutableDictionary<int, string>>(ImmutableDictionary.CreateRange(pairs), ImmutableDictionary<int, string>.Empty);
        Bytes(ImmutableArray.Create(values), ImmutableArray<int>.Empty);
        Bytes<ImmutableArray<int>?>(ImmutableArray.Create(values), default(ImmutableArray<int>));
        Assert.Equal([MessagePackCode.Nil], TinyhandSerializer.Serialize(default(ImmutableArray<int>)));
        Assert.True(TinyhandSerializer.Deserialize<ImmutableArray<int>>([MessagePackCode.Nil]).IsDefault);
    }

    [Fact]
    public void ArcCollections()
    {
        int[] values = [3, 1, 2];
        KeyValuePair<int, string>[] pairs = [new(3, "c"), new(1, "a"), new(2, "b")];
        Check(new OrderedMap<int, string>(new Dictionary<int, string>(pairs)), new OrderedMap<int, string>(), independent: true);
        Check(new OrderedSet<int>(values), new OrderedSet<int>(), independent: true);
        Check(new OrderedMultiMap<int, string>(new Dictionary<int, string>(pairs)), new OrderedMultiMap<int, string>(), independent: true);
        Check(new OrderedMultiSet<int>(values), new OrderedMultiSet<int>(), independent: true);
        var map = new UnorderedMap<int, string>();
        foreach (var x in pairs)
        {
            map.Add(x.Key, x.Value);
        }

        Check(map, new UnorderedMap<int, string>(), independent: true);
        Check(new UnorderedSet<int>(values), new UnorderedSet<int>(), independent: true);
        Check(new OrderedList<int>(values), new OrderedList<int>(), independent: true);
        Check(new UnorderedList<int>(values), new UnorderedList<int>(), independent: true);
        Check(new UnorderedLinkedList<int>(values), new UnorderedLinkedList<int>(), independent: true);
        Check(new OrderedKeyValueList<int, string>(new Dictionary<int, string>(pairs)), new OrderedKeyValueList<int, string>(), independent: true);

        var table = new Utf16Hashtable<string>();
        table.TryAdd("key", "value");
        Check(table, new Utf16Hashtable<string>(), independent: true);
    }

    [Fact]
    public void Tuples()
    {// The items of a reconstructed tuple have their default value.
        Check(Tuple.Create(1), Tuple.Create(0));
        Check(Tuple.Create(1, "a"), Tuple.Create(0, (string)null!));
        Check(Tuple.Create(1, "a", 3), Tuple.Create(0, (string)null!, 0));
        Check(Tuple.Create(1, "a", 3, 4L), Tuple.Create(0, (string)null!, 0, 0L));
        Check(Tuple.Create(1, "a", 3, 4L, true), Tuple.Create(0, (string)null!, 0, 0L, false));
        Check(Tuple.Create(1, "a", 3, 4L, true, 6), Tuple.Create(0, (string)null!, 0, 0L, false, 0));
        Check(Tuple.Create(1, "a", 3, 4L, true, 6, 7), Tuple.Create(0, (string)null!, 0, 0L, false, 0, 0));
        Check(Tuple.Create(1, "a", 3, 4L, true, 6, 7, 8), Tuple.Create(0, (string)null!, 0, 0L, false, 0, 0, 0));
        Scalar(ValueTuple.Create(1), ValueTuple.Create(0));
        Scalar((1, "a"), (0, (string)null!));
        Scalar((1, "a", 3), (0, (string)null!, 0));
        Scalar((1, "a", 3, 4L), (0, (string)null!, 0, 0L));
        Scalar((1, "a", 3, 4L, true), (0, (string)null!, 0, 0L, false));
        Scalar((1, "a", 3, 4L, true, 6), (0, (string)null!, 0, 0L, false, 0));
        Scalar((1, "a", 3, 4L, true, 6, 7), (0, (string)null!, 0, 0L, false, 0, 0));
        Scalar((1, "a", 3, 4L, true, 6, 7, 8), (0, (string)null!, 0, 0L, false, 0, 0, 0));
    }

    [Fact]
    public void NilTypeIsAlwaysNil()
    {
        Assert.Equal([MessagePackCode.Nil], TinyhandSerializer.Serialize(Nil.Default));
        Assert.Equal([MessagePackCode.Nil], TinyhandSerializer.Serialize<Nil?>(Nil.Default));
        Assert.Equal(Nil.Default, TinyhandSerializer.Deserialize<Nil>([MessagePackCode.Nil]));
        Assert.Equal(Nil.Default, TinyhandSerializer.Deserialize<Nil?>([MessagePackCode.Nil]));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Nil>([1]));
        Assert.Equal(Nil.Default, TinyhandSerializer.Reconstruct<Nil>());
        Assert.Equal(Nil.Default, TinyhandSerializer.Reconstruct<Nil?>());
        Assert.Equal(Nil.Default, TinyhandSerializer.Clone(Nil.Default));
        Assert.Equal(Nil.Default, TinyhandSerializer.Clone<Nil?>(Nil.Default));
        Assert.Equal("()", Nil.Default.ToString());
        Assert.Equal(0, Nil.Default.GetHashCode());
        Assert.True(Nil.Default.Equals((object)default(Nil)));
        Assert.False(Nil.Default.Equals((object)0));
    }

    [Fact]
    public void WrongElementCountsAreRejected()
    {
        // The fixed-size values are arrays, so a different length must not be read as a valid value.
        foreach (var data in new byte[][] { [0x91, 1], [0x93, 1, 1, 1], [0x90] })
        {
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<KeyValuePair<int, int>>(data));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<DateTimeOffset>(data));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Complex>(data));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<IGrouping<int, int>>(data));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Tuple<int, int>>(data));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<(int, int)>(data));
        }

        foreach (var data in new byte[][] { [0xc4, 3, 1, 2, 3], [0xc4, 0] })
        {
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Struct128>(data));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<Struct256>(data));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<IPAddress>(data));
        }
    }

    [Fact]
    public void PrimitiveObjectsKeepTheirType()
    {
        object[] values =
        [
            true, 'a', (sbyte)-100, (byte)200, (short)-1000, (ushort)1000, -100_000, 100_000u, -10_000_000_000L, 10_000_000_000UL,
            1.5f, 2.5, new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc), "text",
        ];
        foreach (var options in new[] { new TinyhandSerializerOptions(PrimitiveObjectResolver.Instance), TinyhandSerializerOptions.Standard })
        {
            foreach (var value in values)
            {
                var result = TinyhandSerializer.Deserialize<object>(TinyhandSerializer.Serialize(value, options), options)!;
                if (value is char character)
                {// A character is an unsigned integer.
                    Assert.Equal((byte)character, result);
                }
                else
                {
                    Assert.Equal(value, result);
                    Assert.Equal(value.GetType(), result.GetType());
                }

                Assert.Same(value, TinyhandSerializer.Clone(value, options));
            }

            object[] enums = [EnumInt8.A, EnumUInt8.A, EnumInt16.A, EnumUInt16.A, EnumInt32.A, EnumUInt32.A, EnumInt64.A, EnumUInt64.A];
            foreach (var value in enums)
            {
                var result = TinyhandSerializer.Deserialize<object>(TinyhandSerializer.Serialize(value, options), options)!;
                Assert.Equal(Enum.GetUnderlyingType(value.GetType()), result.GetType());
                Assert.Equal(value, Enum.ToObject(value.GetType(), result));
                Assert.Same(value, TinyhandSerializer.Clone(value, options));
            }

            Assert.Equal((byte[])[1, 2], TinyhandSerializer.Deserialize<object>(TinyhandSerializer.Serialize<object>(new byte[] { 1, 2 }, options), options));
            Assert.Empty(Assert.IsType<object[]>(TinyhandSerializer.Deserialize<object>(TinyhandSerializer.Serialize<object>(new List<int>(), options), options)));
            Assert.Null(TinyhandSerializer.Deserialize<object>([MessagePackCode.Nil], options));
            Assert.Null(TinyhandSerializer.Reconstruct<object>(options));
            Assert.Null(TinyhandSerializer.Clone<object>(null, options));

            // Only the time stamp extension is an object, and a type without a primitive representation is not supported.
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<object>([MessagePackCode.FixExt1, 1, 2], options));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Serialize<object>(1.5m, options));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Clone<object>(1.5m, options));
        }
    }

    [Fact]
    public void PrimitiveObjectCollectionsAreClonedDeeply()
    {
        byte[] bytes = [1, 2];
        var inner = new List<object> { bytes, "a" };
        var source = new Dictionary<object, object> { ["list"] = inner, [1] = 2.5 };
        var clone = Assert.IsType<Dictionary<object, object>>(TinyhandSerializer.Clone<object>(source));
        Assert.Equal(2, clone.Count);
        Assert.Equal(2.5, clone[1]);
        var innerClone = Assert.IsType<object[]>(clone["list"]);
        Assert.Equal("a", innerClone[1]);
        Assert.NotSame(bytes, innerClone[0]);
        Assert.Equal(bytes, innerClone[0]);
        Assert.Equal(TinyhandSerializer.Serialize<object>(source), TinyhandSerializer.Serialize<object>(clone));
    }

    private static void Scalar<T>(T value, T reconstructed)
        where T : struct
    {
        // The value itself.
        var binary = TinyhandSerializer.Serialize(value);
        Assert.Equal(value, TinyhandSerializer.Deserialize<T>(binary));
        Assert.Equal(value, TinyhandSerializer.DeserializeFromString<T>(TinyhandSerializer.SerializeToString(value)));
        Assert.Equal(value, TinyhandSerializer.Clone(value));
        Assert.Equal(reconstructed, TinyhandSerializer.Reconstruct<T>());

        // The nullable counterpart has the same representation.
        Assert.Equal(binary, TinyhandSerializer.Serialize<T?>(value));
        Assert.Equal(value, TinyhandSerializer.Deserialize<T?>(binary));
        Assert.Equal(value, TinyhandSerializer.Clone<T?>(value));
        Assert.Equal([MessagePackCode.Nil], TinyhandSerializer.Serialize<T?>(null));
        Assert.Null(TinyhandSerializer.Deserialize<T?>([MessagePackCode.Nil]));
        Assert.Null(TinyhandSerializer.Clone<T?>(null));
        Assert.Equal(default(T), TinyhandSerializer.Reconstruct<T?>());
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<T?>([]));
    }

    private static void Check<T>(T value, T reconstructed, bool independent = false)
        where T : class
    {
        Bytes(value, reconstructed);
        Assert.Equal([MessagePackCode.Nil], TinyhandSerializer.Serialize<T?>(null));
        Assert.Null(TinyhandSerializer.Deserialize<T>([MessagePackCode.Nil]));
        Assert.Null(TinyhandSerializer.Clone<T?>(null));
        if (independent)
        {
            Assert.NotSame(value, TinyhandSerializer.Clone(value));
        }
    }

    private static void Bytes<T>(T value, T reconstructed)
    {
        // Many of the types compare by reference, so that the binary representations are compared.
        var binary = TinyhandSerializer.Serialize(value);
        Assert.NotEqual([MessagePackCode.Nil], binary);
        Assert.Equal(binary, TinyhandSerializer.Serialize(TinyhandSerializer.Deserialize<T>(binary)));
        Assert.Equal(binary, TinyhandSerializer.Serialize(TinyhandSerializer.DeserializeFromString<T>(TinyhandSerializer.SerializeToString(value))));
        Assert.Equal(binary, TinyhandSerializer.Serialize(TinyhandSerializer.Clone(value)));
        if (reconstructed is not null)
        {
            Assert.Equal(TinyhandSerializer.Serialize(reconstructed), TinyhandSerializer.Serialize(TinyhandSerializer.Reconstruct<T>()));
        }
    }

    private enum EnumInt8 : sbyte
    {
        A = -5,
    }

    private enum EnumUInt8 : byte
    {
        A = 200,
    }

    private enum EnumInt16 : short
    {
        A = -500,
    }

    private enum EnumUInt16 : ushort
    {
        A = 500,
    }

    private enum EnumInt32
    {
        A = -100_000,
    }

    private enum EnumUInt32 : uint
    {
        A = 100_000,
    }

    private enum EnumInt64 : long
    {
        A = -10_000_000_000,
    }

    private enum EnumUInt64 : ulong
    {
        A = 10_000_000_000,
    }
}

public enum ContractEnum
{
    A,
    B,
}

[TinyhandObject]
public partial class ContractClass
{
    [Key(0)]
    public int X { get; set; }
}
