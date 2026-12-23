// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Globalization;
using System.Linq;
using System.Text;
using Arc.Collections;
using Arc.IO;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Checks every way of getting the written data from a writer, over every kind of buffer.
/// </summary>
public class WriterBufferTest
{
    private const int InitialSize = 64;

    private delegate byte[] FlushFunction(ref TinyhandWriter writer);

    [Fact]
    public void EveryBufferReturnsTheWrittenBytes()
    {
        FlushFunction[] functions =
        [
            static (ref w) => w.FlushAndGetArray(),
            static (ref w) =>
            {
                w.FlushAndGetArray(out var array, out var written, out var isInitialBuffer);
                Assert.True(isInitialBuffer || array.Length == written);
                return array.AsSpan(0, written).ToArray();
            },
            static (ref w) =>
            {
                w.FlushAndGetMemory(out var memory, out _);
                return memory.ToArray();
            },
            static (ref w) =>
            {
                w.FlushAndGetReadOnlySpan(out var span, out _);
                return span.ToArray();
            },
            static (ref w) => w.FlushAndGetReadOnlySequence().ToArray(),
            static (ref w) =>
            {
                var memory = w.FlushAndGetRentMemory();
                var array = memory.Span.ToArray();
                memory.Return();
                return array;
            },
            static (ref w) => w.PeekWrittenSpan().ToArray(),
        ];

        foreach (var length in new[] { 0, 1, InitialSize - 1, InitialSize, InitialSize + 1, 1_000, 32 * 1024, (32 * 1024) + 1, 200_000 })
        {
            var data = new byte[length];
            new Random(length).NextBytes(data);
            foreach (var function in functions)
            {
                for (var kind = 0; kind < 5; kind++)
                {
                    foreach (var chunk in new[] { 7, 5_000, int.MaxValue })
                    {
                        var writer = Create(kind);
                        try
                        {
                            Write(ref writer, data, chunk);
                            Assert.Equal(length, writer.Written);
                            Assert.True(data.AsSpan().SequenceEqual(function(ref writer)));
                        }
                        finally
                        {
                            writer.Dispose();
                        }
                    }
                }
            }
        }

        static TinyhandWriter Create(int kind)
            => kind switch
            {
                0 => new(new byte[InitialSize]),
                1 => new(BytePool.Default.Rent(InitialSize)),
                2 => TinyhandWriter.CreateFromBytePool(),
                3 => TinyhandWriter.CreateFromThreadStaticBuffer(),
                _ => default,
            };
    }

    [Fact]
    public void AnExternalWriterReceivesTheBytes()
    {
        foreach (var length in new[] { 0, 1, 255, 256, 257, 100_000 })
        {
            var data = new byte[length];
            new Random(length).NextBytes(data);
            foreach (var chunk in new[] { 7, 5_000, int.MaxValue })
            {
                var external = new ArrayBufferWriter<byte>();
                var writer = new TinyhandWriter(external);
                Write(ref writer, data, chunk);
                writer.Flush();
                writer.Dispose();
                Assert.True(data.AsSpan().SequenceEqual(external.WrittenSpan));
            }
        }

        // The data belongs to the external writer.
        ThrowsInvalidOperation(static (ref w) => w.FlushAndGetArray());
        ThrowsInvalidOperation(static (ref w) => w.PeekWrittenSpan().ToArray());
        ThrowsInvalidOperation(static (ref w) => w.FlushAndGetReadOnlySequence().ToArray());
        ThrowsInvalidOperation(static (ref w) => w.FlushAndGetRentMemory().Span.ToArray());
        ThrowsInvalidOperation(static (ref w) =>
        {
            w.FlushAndGetArray(out var array, out _, out _);
            return array;
        });
        ThrowsInvalidOperation(static (ref w) =>
        {
            w.FlushAndGetMemory(out var memory, out _);
            return memory.ToArray();
        });
        ThrowsInvalidOperation(static (ref w) =>
        {
            w.FlushAndGetReadOnlySpan(out var span, out _);
            return span.ToArray();
        });

        static void ThrowsInvalidOperation(FlushFunction function)
            => Assert.Throws<InvalidOperationException>(() =>
            {
                var writer = new TinyhandWriter(new ArrayBufferWriter<byte>());
                writer.Write(1);
                return function(ref writer);
            });
    }

    [Fact]
    public void SpaceThatIsNotUsedIsNotWritten()
    {
        foreach (var written in new[] { 0, 10, InitialSize, 40_000 })
        {
            var writer = new TinyhandWriter(new byte[InitialSize]);
            var data = Enumerable.Range(0, written).Select(static x => (byte)x).ToArray();
            writer.WriteRaw(data);

            // Each request is larger than the last one, which has not been used.
            foreach (var size in new[] { 100, 40_000, 100_000, 300_000 })
            {
                writer.Ensure(size);
                Assert.True(writer.GetSpan(1).Length >= size);
            }

            writer.Ensure(1);
            writer.WriteRaw([1, 2, 3]);
            Assert.Equal(written + 3, writer.Written);
            Assert.Equal([.. data, 1, 2, 3], writer.FlushAndGetArray());
            writer.Dispose();
        }
    }

    [Fact]
    public void SequencesReplaceUnusedBlocks()
    {
        using var sequence = new ByteSequence();
        sequence.GetSpan(10); // The first block is replaced.
        sequence.GetSpan(ByteSequence.DefaultVaultSize + 1)[0] = 1;
        sequence.Advance(1);
        sequence.GetMemory(100_000); // The second block is replaced.
        sequence.GetMemory(500_000).Span[0] = 2;
        sequence.Advance(1);
        sequence.GetSpan()[0] = 3;
        sequence.Advance(1);
        Assert.Equal([1, 2, 3], sequence.ToReadOnlySpan().ToArray());
        Assert.Equal([1, 2, 3], sequence.ToReadOnlySequence().ToArray());

        var remaining = sequence.GetSpan().Length;
        Assert.Throws<ArgumentOutOfRangeException>(() => sequence.Advance(remaining + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => sequence.Advance(-1));
    }

    [Fact]
    public void NestedWritersDoNotShareTheThreadStaticBuffer()
    {
        var outer = TinyhandWriter.CreateFromThreadStaticBuffer();
        outer.Write("outer");
        var secondary = TinyhandWriter.CreateFromThreadStaticBuffer2();
        secondary.Write("secondary");
        var inner = TinyhandWriter.CreateFromThreadStaticBuffer();
        inner.Write("inner");
        var inner2 = TinyhandWriter.CreateFromThreadStaticBuffer2();
        inner2.Write("inner2");

        Assert.Equal("A56F75746572", Convert.ToHexString(outer.FlushAndGetArray()));
        Assert.Equal("A97365636F6E64617279", Convert.ToHexString(secondary.FlushAndGetArray()));
        Assert.Equal("A5696E6E6572", Convert.ToHexString(inner.FlushAndGetArray()));
        Assert.Equal("A6696E6E657232", Convert.ToHexString(inner2.FlushAndGetArray()));
        inner2.Dispose();
        inner.Dispose();
        secondary.Dispose();
        outer.Dispose();
        outer.Dispose(); // It is harmless.

        // The buffer is available again.
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        writer.Write(1);
        writer.FlushAndGetReadOnlySpan(out _, out var isInitialBuffer);
        Assert.True(isInitialBuffer);
        writer.Dispose();
    }

    [Fact]
    public void RawWriterWritesBigEndianIntegers()
    {
        var writer = TinyhandRawWriter.CreateFromBytePool();
        writer.Ensure(100);
        writer.WriteInt8(-2);
        writer.WriteUInt8(0xFE);
        writer.WriteInt16(-0x0124);
        writer.WriteUInt16(0xFEDC);
        writer.WriteInt32(-0x01234568);
        writer.WriteUInt32(0xFEDCBA98);
        writer.WriteInt64(-0x0123456789ABCDF0);
        writer.WriteUInt64(0xFEDCBA9876543210);
        writer.WriteMessagePackInt32(-2);
        writer.WriteLineFeed();
        Assert.Equal("FEFEFEDCFEDCFEDCBA98FEDCBA98FEDCBA9876543210FEDCBA9876543210D2FFFFFFFE0A", Convert.ToHexString(writer.FlushAndGetArray()));
        writer.Dispose();
    }

    [Theory]
    [InlineData(double.NaN, "double.NaN")]
    [InlineData(double.PositiveInfinity, "double.PositiveInfinity")]
    [InlineData(double.NegativeInfinity, "double.NegativeInfinity")]
    [InlineData(-0d, "-0.0")]
    [InlineData(0d, "0")]
    [InlineData(-1.5d, "-1.5")]
    [InlineData(1234.5d, "1234.5")]
    public void RawWriterWritesFloatingPointText(double value, string expected)
    {
        var writer = TinyhandRawWriter.CreateFromBytePool();
        Assert.True(writer.TryWriteDoubleText(value));
        writer.WriteLineFeed();
        Assert.True(writer.TryWriteSingleText((float)value));
        Assert.Equal(expected + "\n" + expected, Encoding.UTF8.GetString(writer.FlushAndGetArray()));
        writer.Dispose();

        // The text is read back as the same bits.
        var parsed = ((Tinyhand.Tree.Group)TinyhandParser.Parse(expected)).ElementList[0];
        var actual = parsed is Tinyhand.Tree.LongValue l ? l.ValueLong : ((Tinyhand.Tree.DoubleValue)parsed).ValueDouble;
        Assert.Equal(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(actual));
    }

    [Fact]
    public void RawWriterWritesIntegerText()
    {
        foreach (var value in new[] { 0, 1, -1, 9, 10, -10, long.MaxValue, long.MinValue, int.MaxValue, 1_000_000_007 })
        {
            var writer = new TinyhandRawWriter(new byte[8]);
            Assert.True(writer.TryWriteInt64Text(value));
            writer.WriteLineFeed();
            Assert.True(writer.TryWriteUInt64Text(unchecked((ulong)value)));
            var expected = value.ToString(CultureInfo.InvariantCulture) + "\n" + unchecked((ulong)value).ToString(CultureInfo.InvariantCulture);
            Assert.Equal(expected, Encoding.UTF8.GetString(writer.FlushAndGetArray()));
            writer.Dispose();
        }
    }

    [Fact]
    public void RawWriterEscapesText()
    {
        var random = new Random(1);
        for (var i = 0; i < 5_000; i++)
        {
            var source = new byte[random.Next(60)];
            for (var j = 0; j < source.Length; j++)
            {
                source[j] = random.Next(6) == 0 ? (byte)random.Next(0x20) : random.Next(6) == 0 ? "\"\\'/"u8[random.Next(4)] : (byte)random.Next(0x20, 0x7F);
            }

            var writer = new TinyhandRawWriter(new byte[16]);
            writer.WriteEscapedUtf8(source);
            var escaped = writer.FlushAndGetArray();
            writer.Dispose();

            Assert.DoesNotContain(escaped, static x => x < 0x20);
            Assert.Equal(source, ((Tinyhand.Tree.StringValue)((Tinyhand.Tree.Group)TinyhandParser.Parse([(byte)'"', .. escaped, (byte)'"'])).ElementList[0]).Utf8);
        }
    }

    private static void Write(ref TinyhandWriter writer, byte[] data, int chunk)
    {
        for (var position = 0; position < data.Length;)
        {
            var count = Math.Min(chunk, data.Length - position);
            if (position % 2 == 0)
            {
                writer.WriteRaw(data.AsSpan(position, count));
            }
            else
            {
                data.AsSpan(position, count).CopyTo(writer.GetSpan(count));
                writer.Advance(count);
            }

            position += count;
        }
    }
}
