// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Tinyhand;
using Tinyhand.Formatters;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// The elements of primitive arrays and lists are decoded in chunks. The result, the exception, and the position of the reader must be the same as reading the elements individually.
/// </summary>
public class PrimitiveArrayDecodingTest
{
    private delegate T ReadElement<T>(ref TinyhandReader reader);

    private delegate T[]? ReadArray<T>(ref TinyhandReader reader);

    private delegate List<T>? ReadList<T>(ref TinyhandReader reader);

    private enum Subject
    {
        Forms,
        RandomData,
        Storage,
    }

    // Every form of a number with values at the limits of the types, and values that are not numbers.
    private static readonly byte[][] Forms = new[]
    {
        "00", "01", "7F", "E0", "FF", // fixint: 0, 1, 127, -32, -1
        "CC00", "CC7F", "CC80", "CCFF", // UInt8
        "CD0000", "CD00FF", "CD7FFF", "CD8000", "CDFFFF", // UInt16
        "CE00000000", "CE0000FFFF", "CE7FFFFFFF", "CE80000000", "CEFFFFFFFF", // UInt32
        "CF0000000000000000", "CF00000000FFFFFFFF", "CF7FFFFFFFFFFFFFFF", "CF8000000000000000", "CFFFFFFFFFFFFFFFFF", // UInt64
        "D000", "D07F", "D080", "D0FF", // Int8
        "D10000", "D17FFF", "D18000", "D1FFFF", // Int16
        "D200000000", "D27FFFFFFF", "D280000000", "D2FFFFFFFF", // Int32
        "D30000000000000000", "D37FFFFFFFFFFFFFFF", "D38000000000000000", "D3FFFFFFFFFFFFFFFF", // Int64
        "CA3FC00000", "CA7FC00000", "CAFF800000", // Float32: 1.5, NaN, -Infinity
        "CB3FF8000000000000", "CB7FF8000000000000", "CB8000000000000000", // Float64: 1.5, NaN, -0
        "C2", "C3", // false, true
        "C0", "C1", "A161", "90", "80", "C400", // nil, an unused code, "a", an empty array, an empty map, empty binary data
    }.Select(Convert.FromHexString).ToArray();

    // The limits of the integer types, and their neighbours.
    private static readonly long[] Edges =
    [
        0, 1, -1, -32, -33, 127, 128, 255, 256, -128, -129, 32767, 32768, 65535, 65536, -32768, -32769,
        int.MaxValue, int.MinValue, 1L + int.MaxValue, int.MinValue - 1L, uint.MaxValue, 1L + uint.MaxValue, long.MaxValue, long.MinValue,
    ];

    [Fact]
    public void ArraysAreReadLikeTheirElements() => CheckAllTypes(Subject.Forms);

    [Fact]
    public void RandomDataIsReadLikeItsElements() => CheckAllTypes(Subject.RandomData);

    [Fact]
    public void StorageIsReservedForArraysAndLists() => CheckAllTypes(Subject.Storage);

    private static void CheckAllTypes(Subject subject)
    {
        Check<byte>(subject, static (ref TinyhandReader r) => r.ReadUInt8(), Builtin.DeserializeUInt8Array, Builtin.DeserializeUInt8List);
        Check<sbyte>(subject, static (ref TinyhandReader r) => r.ReadInt8(), Builtin.DeserializeInt8Array, Builtin.DeserializeInt8List);
        Check<ushort>(subject, static (ref TinyhandReader r) => r.ReadUInt16(), Builtin.DeserializeUInt16Array, Builtin.DeserializeUInt16List);
        Check<short>(subject, static (ref TinyhandReader r) => r.ReadInt16(), Builtin.DeserializeInt16Array, Builtin.DeserializeInt16List);
        Check<uint>(subject, static (ref TinyhandReader r) => r.ReadUInt32(), Builtin.DeserializeUInt32Array, Builtin.DeserializeUInt32List);
        Check<int>(subject, static (ref TinyhandReader r) => r.ReadInt32(), Builtin.DeserializeInt32Array, Builtin.DeserializeInt32List);
        Check<ulong>(subject, static (ref TinyhandReader r) => r.ReadUInt64(), Builtin.DeserializeUInt64Array, Builtin.DeserializeUInt64List);
        Check<long>(subject, static (ref TinyhandReader r) => r.ReadInt64(), Builtin.DeserializeInt64Array, Builtin.DeserializeInt64List);
        Check<float>(subject, static (ref TinyhandReader r) => r.ReadSingle(), Builtin.DeserializeSingleArray, Builtin.DeserializeSingleList);
        Check<double>(subject, static (ref TinyhandReader r) => r.ReadDouble(), Builtin.DeserializeDoubleArray, Builtin.DeserializeDoubleList);
        Check<bool>(subject, static (ref TinyhandReader r) => r.ReadBoolean(), Builtin.DeserializeBooleanArray, Builtin.DeserializeBooleanList);
        Check<char>(subject, static (ref TinyhandReader r) => r.ReadChar(), Builtin.DeserializeCharArray, Builtin.DeserializeCharList);
    }

    private static void Check<T>(Subject subject, ReadElement<T> readElement, ReadArray<T> readArray, ReadList<T> readList)
        where T : unmanaged
    {
        ReadArray<T> individually = (ref TinyhandReader r) =>
        {
            if (r.TryReadNil())
            {
                return null;
            }

            var values = new T[r.ReadArrayHeader()];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = readElement(ref r);
            }

            return values;
        };
        ReadArray<T> fromList = (ref TinyhandReader r) => readList(ref r)?.ToArray();

        var valid = Forms.Where(IsValid).ToArray();
        var invalid = Forms.Except(valid).ToArray();
        Assert.NotEmpty(valid);
        Assert.NotEmpty(invalid);

        if (subject == Subject.Forms)
        {
            CheckForms();
        }
        else if (subject == Subject.RandomData)
        {
            CheckRandomData();
        }
        else
        {
            CheckStorage();
        }

        void CheckForms()
        {
            Compare([MessagePackCode.Nil, 1]);
            foreach (var length in new[] { 0, 1, 2, 3, 4, 5, 8, 9, 10, 17, 18, 19, 20, 100, 70_000 })
            {
                // The forms rotate, so that each form is read at each distance from the end of the data.
                for (var shift = 0; shift < (length <= 20 ? valid.Length : 1); shift++)
                {
                    var elements = Enumerable.Range(0, length).Select(i => valid[(i + shift) % valid.Length]).ToArray();
                    foreach (var trailing in new[] { 0, 1, 8, 100 })
                    {
                        Compare(Build(elements, trailing));
                    }

                    if (shift == 0 && length is > 0 and <= 20)
                    {
                        foreach (var position in new[] { 0, length - 1 }.Distinct())
                        {
                            foreach (var x in invalid)
                            {// A value of another type, or a number that is too large.
                                var modified = elements.ToArray();
                                modified[position] = x;
                                Compare(Build(modified, 0));
                                Compare(Build(modified, 8));
                            }
                        }

                        var data = Build(elements, 0);
                        for (var i = 1; i < data.Length; i++)
                        {// The data ends too early.
                            Compare(data[..i]);
                        }
                    }
                }
            }
        }

        void CheckRandomData()
        {
            var random = new Random(12);
            var candidates = Enumerable.Range(0, 300).Select(_ => RandomValue(random)).ToArray();
            var other = candidates.Where(IsValid).Concat(valid).ToArray();
            var rejected = candidates.Where(x => !IsValid(x)).Concat(invalid).ToArray();
            for (var n = 0; n < 3_000; n++)
            {
                var kind = random.Next(8);
                var elements = new byte[random.Next(4) == 0 ? random.Next(300) : random.Next(20)][];
                for (var i = 0; i < elements.Length; i++)
                {
                    elements[i] = kind switch
                    {
                        < 4 => Written<T>(random), // The forms that the writer produces for the type.
                        < 6 => random.Next(8) == 0 ? other[random.Next(other.Length)] : Written<T>(random), // Some values have another form.
                        6 => other[random.Next(other.Length)],
                        _ => random.Next(10) == 0 ? rejected[random.Next(rejected.Length)] : Written<T>(random), // Some values cannot be read.
                    };
                }

                var data = Build(elements, random.Next(3) == 0 ? random.Next(1, 13) : 0);
                if (random.Next(5) == 0)
                {// The data ends too early.
                    data = data[..random.Next(1, data.Length)];
                }
                else if (random.Next(100) == 0)
                {
                    data = [MessagePackCode.Nil, .. data];
                }

                Compare(data);
            }
        }

        void CheckStorage()
        {
            // The collection limit counts the memory of the elements, and it is checked before the array or the list is created.
            const int Length = 20;
            var data = Build(Enumerable.Range(0, Length).Select(i => valid[i % valid.Length]).ToArray(), 0);
            var expected = Run(data, individually);
            Assert.Null(expected.Exception);
            foreach (var read in new[] { readArray, fromList })
            {
                Assert.Equal(expected, Run(data, read, Limit(Length * Unsafe.SizeOf<T>())));
                Assert.Equal(typeof(TinyhandException), Run(data, read, Limit((Length * Unsafe.SizeOf<T>()) - 1)).Exception);
            }

            static TinyhandSecurity Limit(long bytes)
                => TinyhandSecurity.UntrustedData.WithLimits(TinyhandSecurity.UntrustedData.Limits with { MaximumTotalCollectionBytes = bytes });
        }

        bool IsValid(byte[] element) => Run([0x91, .. element], individually).Exception is null;

        void Compare(byte[] data)
        {
            var expected = Run(data, individually);
            var array = Run(data, readArray);
            var list = Run(data, fromList);
            if (expected != array || expected != list)
            {
                var start = Convert.ToHexString(data.AsSpan(0, Math.Min(data.Length, 100)));
                Assert.Fail($"{typeof(T).Name}, {data.Length} bytes starting with {start}: the elements {Describe(expected)}, the array {Describe(array)}, the list {Describe(list)}");
            }
        }
    }

    private static byte[] Build(byte[][] elements, int trailing)
    {
        var count = elements.Length;
        byte[] header = count switch
        {
            < 16 => [(byte)(MessagePackCode.MinFixArray | count)],
            <= ushort.MaxValue => [MessagePackCode.Array16, (byte)(count >> 8), (byte)count],
            _ => [MessagePackCode.Array32, (byte)(count >> 24), (byte)(count >> 16), (byte)(count >> 8), (byte)count],
        };
        return [.. header, .. elements.SelectMany(static x => x), .. Enumerable.Repeat(MessagePackCode.NeverUsed, trailing)];
    }

    /// <summary>
    /// Creates a value of the type as its writer writes it.
    /// </summary>
    private static byte[] Written<T>(Random random)
        where T : unmanaged
    {
        if (typeof(T) == typeof(bool))
        {
            return TinyhandSerializer.Serialize(random.Next(2) == 0);
        }

        // Numbers of every size, with either sign.
        var bits = unchecked((ulong)random.NextInt64()) >> random.Next(63);
        if (random.Next(2) == 0)
        {
            bits = ~bits;
        }

        return TinyhandSerializer.Serialize(Unsafe.As<ulong, T>(ref bits));
    }

    /// <summary>
    /// Creates a value in any form: a number that fits the form or not, or a value that is not a number.
    /// </summary>
    private static byte[] RandomValue(Random random)
    {
        var value = random.Next(6) switch
        {
            0 => random.Next(-40, 140),
            1 => random.Next(-70_000, 70_000),
            2 => random.NextInt64(-5_000_000_000, 5_000_000_000),
            3 => random.NextInt64(long.MinValue, long.MaxValue),
            _ => Edges[random.Next(Edges.Length)],
        };

        // The content is the lower bytes of the number.
        (byte Code, int Size) form = random.Next(17) switch
        {
            0 => ((byte)(value & 0x7F), 0),
            1 => ((byte)(MessagePackCode.MinNegativeFixInt | (value & 0x1F)), 0),
            2 => (MessagePackCode.UInt8, 1),
            3 => (MessagePackCode.UInt16, 2),
            4 => (MessagePackCode.UInt32, 4),
            5 => (MessagePackCode.UInt64, 8),
            6 => (MessagePackCode.Int8, 1),
            7 => (MessagePackCode.Int16, 2),
            8 => (MessagePackCode.Int32, 4),
            9 => (MessagePackCode.Int64, 8),
            10 => (MessagePackCode.Float32, 4),
            11 => (MessagePackCode.Float64, 8),
            12 => (MessagePackCode.True, 0),
            13 => (MessagePackCode.False, 0),
            14 => (MessagePackCode.Nil, 0),
            15 => ((byte)(MessagePackCode.MinFixStr | 1), 1),
            _ => ((byte)random.Next(256), 0), // Any code. If it needs content, the next element is its content.
        };

        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return [form.Code, .. bytes.AsSpan(8 - form.Size)];
    }

    private static (string? Values, Type? Exception, string? Message, int Consumed) Run<T>(byte[] data, ReadArray<T> read, TinyhandSecurity? security = null)
        where T : unmanaged
    {
        var reader = security is null ? new TinyhandReader(data) : new TinyhandReader(data, security);
        try
        {
            var values = read(ref reader);
            return (values is null ? null : Convert.ToHexString(MemoryMarshal.AsBytes(values.AsSpan())), null, null, reader.Consumed);
        }
        catch (Exception e)
        {
            return (null, e.GetType(), e.Message, reader.Consumed);
        }
    }

    private static string Describe((string? Values, Type? Exception, string? Message, int Consumed) result)
    {
        if (result.Exception is { } exception)
        {
            return $"threw {exception.Name} ({result.Message}) after {result.Consumed} bytes";
        }

        var values = result.Values is null ? "null" : result.Values.Substring(0, Math.Min(result.Values.Length, 200));
        return $"read {result.Consumed} bytes as {values}";
    }
}
