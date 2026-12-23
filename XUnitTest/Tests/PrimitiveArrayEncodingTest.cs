// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Writes the elements of an array individually.
/// </summary>
[TinyhandObject]
public partial class IndividualElements : ITinyhandSerializable<IndividualElements>
{
    public delegate void WriteFunction(ref TinyhandWriter writer);

    [IgnoreMember]
    public WriteFunction? Function { get; set; }

    static void ITinyhandSerializable<IndividualElements>.Serialize(ref TinyhandWriter writer, scoped ref IndividualElements? value, TinyhandSerializerOptions options)
        => value!.Function!(ref writer);

    static void ITinyhandSerializable<IndividualElements>.Deserialize(ref TinyhandReader reader, scoped ref IndividualElements? value, TinyhandSerializerOptions options)
        => throw new NotSupportedException();
}

/// <summary>
/// The elements of primitive arrays and lists are encoded in chunks. The result must be the same as writing the elements individually.
/// </summary>
public class PrimitiveArrayEncodingTest
{
    private delegate void WriteElement<T>(ref TinyhandWriter writer, T value);

    [Fact]
    public void ArraysHaveTheSameEncodingAsTheirElements()
    {
        Check<sbyte>([0, 1, -1, -32, -33, 127, -128], static (ref TinyhandWriter w, sbyte x) => w.Write(x));
        Check<ushort>([0, 1, 127, 128, 255, 256, 65535], static (ref TinyhandWriter w, ushort x) => w.Write(x));
        Check<short>([0, 127, 128, 255, 256, short.MaxValue, -1, -32, -33, -128, -129, short.MinValue], static (ref TinyhandWriter w, short x) => w.Write(x));
        Check<uint>([0, 127, 128, 255, 256, 65535, 65536, uint.MaxValue], static (ref TinyhandWriter w, uint x) => w.Write(x));
        Check<int>([0, 127, 128, 255, 256, 65535, 65536, int.MaxValue, -1, -32, -33, -128, -129, -32768, -32769, int.MinValue], static (ref TinyhandWriter w, int x) => w.Write(x));
        Check<ulong>([0, 127, 128, 255, 256, 65535, 65536, uint.MaxValue, 1UL + uint.MaxValue, ulong.MaxValue], static (ref TinyhandWriter w, ulong x) => w.Write(x));
        Check<long>(
            [0, 127, 128, 255, 256, 65535, 65536, uint.MaxValue, 1L + uint.MaxValue, long.MaxValue, -1, -32, -33, -128, -129, -32768, -32769, int.MinValue, int.MinValue - 1L, long.MinValue],
            static (ref TinyhandWriter w, long x) => w.Write(x));
        Check<float>([0, -0f, 1.5f, float.MinValue, float.Epsilon, float.NaN, float.PositiveInfinity], static (ref TinyhandWriter w, float x) => w.Write(x));
        Check<double>([0, -0d, 1.5, double.MinValue, double.Epsilon, double.NaN, double.NegativeInfinity], static (ref TinyhandWriter w, double x) => w.Write(x));
        Check<bool>([true, false], static (ref TinyhandWriter w, bool x) => w.Write(x));
        Check<char>(['\0', 'a', '\u007F', '\u0080', '\u00FF', '\u0100', '\uFFFF'], static (ref TinyhandWriter w, char x) => w.Write(x));
        Check<DateTime>(
            [default, DateTime.MaxValue, new(2026, 12, 24, 1, 2, 3, DateTimeKind.Utc), new(2026, 12, 24, 1, 2, 3, DateTimeKind.Unspecified)],
            static (ref TinyhandWriter w, DateTime x) => w.Write(x));
        Check<Int128>(
            [0, 127, 128, long.MaxValue, 1 + (Int128)long.MaxValue, ulong.MaxValue, Int128.MaxValue, -1, long.MinValue, long.MinValue - (Int128)1, Int128.MinValue],
            static (ref TinyhandWriter w, Int128 x) => w.Write(x));
        Check<UInt128>([0, 127, 128, ulong.MaxValue, 1 + (UInt128)ulong.MaxValue, UInt128.MaxValue], static (ref TinyhandWriter w, UInt128 x) => w.Write(x));

        static void Check<T>(T[] values, WriteElement<T> write)
        {
            foreach (var length in new int[] { 0, 1, 2, values.Length, 255, 256, 257, 1000, 40_000 })
            {
                var array = Enumerable.Range(0, length).Select(x => values[x % values.Length]).ToArray();
                var expected = new TinyhandWriter(new byte[16]);
                try
                {
                    expected.WriteArrayHeader(length);
                    foreach (var x in array)
                    {
                        write(ref expected, x);
                    }

                    var bytes = expected.FlushAndGetArray();
                    Assert.Equal(bytes, TinyhandSerializer.Serialize(array));
                    Assert.Equal(bytes, TinyhandSerializer.Serialize(array.ToList()));

                    foreach (var minimumSize in new int[] { 1, 64, 300 })
                    {
                        var buffer = new SmallBufferWriter(minimumSize);
                        TinyhandSerializer.Serialize(buffer, array);
                        Assert.Equal(bytes, buffer.ToArray());
                    }

                    var fixedBuffer = new FixedBufferWriter(bytes.Length);
                    TinyhandSerializer.Serialize(fixedBuffer, array);
                    Assert.Equal(bytes, fixedBuffer.ToArray());
                    Assert.Throws<TinyhandException>(() => TinyhandSerializer.Serialize(new FixedBufferWriter(bytes.Length - 1), array));

                    // Each buffer of the writer becomes an LZ4 block.
                    var individual = new IndividualElements { Function = WriteAll };
                    Assert.Equal(bytes, TinyhandSerializer.Serialize(individual));
                    Assert.Equal(TinyhandSerializer.Serialize(individual, TinyhandSerializerOptions.Lz4), TinyhandSerializer.Serialize(array, TinyhandSerializerOptions.Lz4));

                    Assert.Equal(array, TinyhandSerializer.Deserialize<T[]>(bytes));
                    Assert.Equal(array, TinyhandSerializer.Deserialize<List<T>>(bytes));
                }
                finally
                {
                    expected.Dispose();
                }

                void WriteAll(ref TinyhandWriter writer)
                {
                    writer.WriteArrayHeader(length);
                    foreach (var x in array)
                    {
                        write(ref writer, x);
                    }
                }
            }
        }
    }

    [Fact]
    public void ByteArrayOfNumbersIsSupported()
    {
        // byte[] is serialized as binary, but the public method writes an array of numbers.
        var writer = new TinyhandWriter(new byte[4]);
        try
        {
            Tinyhand.Formatters.Builtin.SerializeUInt8Array(ref writer, [0, 127, 128, 255]);
            var bytes = writer.FlushAndGetArray();
            Assert.Equal([0x94, 0, 127, MessagePackCode.UInt8, 128, MessagePackCode.UInt8, 255], bytes);

            var reader = new TinyhandReader(bytes);
            Assert.Equal([0, 127, 128, 255], Tinyhand.Formatters.Builtin.DeserializeUInt8Array(ref reader));
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Fact]
    public void BufferThatIsTooSmallIsRejected()
    {
        // The elements are written without individual checks, so the size of the provided buffer matters, not the requested size.
        var exception = Assert.ThrowsAny<Exception>(() => TinyhandSerializer.Serialize(new BrokenBufferWriter(), new double[100]));
        Assert.Contains(new Exception?[] { exception, exception.InnerException }, x => x is ArgumentOutOfRangeException or IndexOutOfRangeException);
    }

    [Fact]
    public void TruncatedValuesAreRejected()
    {
        Check(static (ref TinyhandWriter w) => w.Write(1.5f), static (ref TinyhandReader r) => r.ReadSingle());
        Check(static (ref TinyhandWriter w) => w.Write(1.5d), static (ref TinyhandReader r) => r.ReadDouble());
        Check(static (ref TinyhandWriter w) => w.Write(new DateTime(2026, 12, 24)), static (ref TinyhandReader r) => r.ReadDateTime());

        static void Check<T>(Write write, Read<T> read)
        {
            var writer = new TinyhandWriter(new byte[16]);
            write(ref writer);
            var bytes = writer.FlushAndGetArray();
            writer.Dispose();

            var reader = new TinyhandReader(bytes);
            read(ref reader);
            Assert.True(reader.End);

            for (var i = 0; i < bytes.Length; i++)
            {
                var truncated = bytes.AsSpan(0, i).ToArray(); // The array ends with the data.
                Assert.Throws<EndOfStreamException>(() =>
                {
                    var r = new TinyhandReader(truncated);
                    read(ref r);
                });
            }
        }
    }

    [Fact]
    public void ArrayOfOtherNumbersIsConverted()
    {
        // Every element can have another form than the usual one.
        var bytes = TinyhandSerializer.Serialize(new object[] { 1.5d, 2.5f, 3, -4, ulong.MaxValue, 1.5d });
        Assert.Equal([1.5d, 2.5d, 3d, -4d, ulong.MaxValue, 1.5d], TinyhandSerializer.Deserialize<double[]>(bytes)!);
        Assert.Equal([1.5f, 2.5f, 3f, -4f, ulong.MaxValue, 1.5f], TinyhandSerializer.Deserialize<float[]>(bytes)!);

        var date = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal([date, date], TinyhandSerializer.Deserialize<DateTime[]>(TinyhandSerializer.Serialize(new object[] { date, "2026-12-24" }))!);
        Assert.ThrowsAny<Exception>(() => TinyhandSerializer.Deserialize<DateTime[]>(TinyhandSerializer.Serialize(new object[] { date, 1.5d })));
    }

    private delegate void Write(ref TinyhandWriter writer);

    private delegate T Read<T>(ref TinyhandReader reader);

    /// <summary>
    /// Provides buffers of the requested size, or of the minimum size.
    /// </summary>
    private sealed class SmallBufferWriter(int minimumSize) : IBufferWriter<byte>
    {
        private readonly List<byte> written = [];
        private byte[] buffer = [];

        public void Advance(int count) => this.written.AddRange(this.buffer.AsSpan(0, count));

        public Memory<byte> GetMemory(int sizeHint = 0) => this.buffer = new byte[Math.Max(sizeHint, minimumSize)];

        public Span<byte> GetSpan(int sizeHint = 0) => this.GetMemory(sizeHint).Span;

        public byte[] ToArray() => this.written.ToArray();
    }

    /// <summary>
    /// Has a limited capacity, and rejects a request that exceeds the rest.
    /// </summary>
    private sealed class FixedBufferWriter(int capacity) : IBufferWriter<byte>
    {
        private readonly byte[] buffer = new byte[capacity];
        private int written;

        public void Advance(int count) => this.written += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            var memory = this.buffer.AsMemory(this.written);
            return memory.Length >= sizeHint ? memory : throw new InvalidOperationException("The buffer is full.");
        }

        public Span<byte> GetSpan(int sizeHint = 0) => this.GetMemory(sizeHint).Span;

        public byte[] ToArray() => this.buffer.AsSpan(0, this.written).ToArray();
    }

    /// <summary>
    /// Ignores the requested size.
    /// </summary>
    private sealed class BrokenBufferWriter : IBufferWriter<byte>
    {
        private readonly byte[] buffer = new byte[8];

        public void Advance(int count)
        {
        }

        public Memory<byte> GetMemory(int sizeHint = 0) => this.buffer;

        public Span<byte> GetSpan(int sizeHint = 0) => this.buffer;
    }
}
