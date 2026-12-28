// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Arc;
using Arc.IO;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Resolvers;
using Xunit;

namespace XUnitTest.Tests;

public class SerializerRegressionTest
{
    [Fact]
    public void EveryOperationStartsWithItsOwnBudget()
    {
        // The value consumes the whole budget, so state kept from another operation would be noticed.
        var options = Limited(TinyhandDeserializationLimits.UntrustedData with { MaximumTotalElements = 3, MaximumTotalPayloadBytes = 6 });
        string[] value = ["aa", "bb", "cc"];
        var binary = TinyhandSerializer.Serialize(value);
        var text = TinyhandSerializer.SerializeToString(value);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(value, TinyhandSerializer.Deserialize<string[]>(binary, options));
            Assert.Equal(value, TinyhandSerializer.Deserialize<string[]>(binary, out _, options));
            Assert.Equal(value, TinyhandSerializer.DeserializeFromString<string[]>(text, options));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<string[]>(TinyhandSerializer.Serialize(new[] { "aa", "bb", "ccc" }), options));
        }
    }

    [Fact]
    public void CompressedOperationChargesItsEnvelopeOnce()
    {
        string[] value = ["aa", "bb", "cc"];
        var compressed = TinyhandSerializer.Serialize(value, TinyhandSerializerOptions.Lz4);

        // The envelope is an array of two elements: an extension with the block length (one byte), and the block.
        var blockLength = compressed.Length - 1 - 3 - 5;
        var limits = TinyhandDeserializationLimits.UntrustedData with { MaximumTotalElements = 2 + 3, MaximumTotalPayloadBytes = 1 + blockLength + 6, MaximumDecompressedBytes = 10 };
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(value, TinyhandSerializer.Deserialize<string[]>(compressed, Compressed(limits)));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<string[]>(compressed, Compressed(limits with { MaximumTotalElements = limits.MaximumTotalElements - 1 })));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<string[]>(compressed, Compressed(limits with { MaximumTotalPayloadBytes = limits.MaximumTotalPayloadBytes - 1 })));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<string[]>(compressed, Compressed(limits with { MaximumDecompressedBytes = limits.MaximumDecompressedBytes - 1 })));
        }

        static TinyhandSerializerOptions Compressed(TinyhandDeserializationLimits limits)
            => Limited(limits) with { Flags = TinyhandSerializerOptions.SerializationFlags.Lz4Compress };
    }

    [Fact]
    public void NestedOperationHasAnIndependentBudget()
    {
        var options = Limited(TinyhandDeserializationLimits.UntrustedData with { MaximumTotalElements = 3 }) with
        {
            Resolver = CompositeResolver.Create([new NestedDeserializationFormatter()], [TinyhandSerializerOptions.Standard.Resolver]),
        };

        // The outer value has one element, and the nested operation consumes the three elements of its own budget.
        byte[] data = [0x91, 0xc4, 4, 0x93, 1, 2, 3];
        Assert.Equal([1, 2, 3], TinyhandSerializer.Deserialize<NestedDeserialization[]>(data, options)![0].Values!);
        data = [0x91, 0xc4, 5, 0x94, 1, 2, 3, 4];
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<NestedDeserialization[]>(data, options));
    }

    [Fact]
    public void InputLimitDoesNotApplyToSerialization()
    {
        // The limits protect deserialization, so they must not reject the text conversion of an own value.
        var options = TinyhandSerializerOptions.ConvertToString with
        {
            Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandDeserializationLimits.TrustedData with { MaximumInputBytes = 8, MaximumDecompressedBytes = 8 }),
        };
        var value = new string('a', 100);
        var instance = new RegressionText { Name = value };
        foreach (var x in new[] { options, options with { Flags = options.Flags | TinyhandSerializerOptions.SerializationFlags.Lz4Compress } })
        {
            Assert.Equal('"' + value + '"', TinyhandSerializer.SerializeToString(value, x));
            var expected = TinyhandSerializer.SerializeToUtf8(instance);
            Assert.Equal(expected, TinyhandSerializer.SerializeToUtf8(instance, x));
            Assert.Equal(expected, TinyhandSerializer.SerializeObjectToUtf8(instance, x));
            var writer = new ArrayBufferWriter<byte>();
            TinyhandSerializer.SerializeToUtf8(writer, instance, x);
            Assert.Equal(expected, writer.WrittenSpan.ToArray());
            var rented = TinyhandSerializer.SerializeObjectToUtf8RentMemory(instance, x);
            Assert.Equal(expected, rented.Span.ToArray());
            rented.Return();
        }

        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<string>(TinyhandSerializer.Serialize(value), options));
    }

    [Fact]
    public void UnexpectedTypeOfAStringIsReported()
    {
        // The error was reported as the end of the stream, without the position in the text.
        foreach (var code in new byte[] { 0x05, 0x80, 0x90, 0xc3, 0xc4, 0xca, 0xcf, 0xd4, 0xdc, 0xde, 0xe0 })
        {
            byte[] data = [code, 0, 0, 0, 0, 0, 0, 0, 0, 0];
            Assert.Throws<TinyhandUnexpectedCodeException>(() => new TinyhandReader(data).ReadString());
            var exception = Assert.Throws<TinyhandUnexpectedCodeException>(() =>
            {
                new TinyhandReader(data).ReadStringSpan();
            });
            Assert.Equal(MessagePackType.String, exception.ExpectedType);
            Assert.Equal(MessagePackCode.ToMessagePackType(code), exception.ActualType);
        }

        var error = Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<RegressionText>("Number = 1\nName = 5"));
        Assert.Contains("expected: String actual: Integer (Line:2 BytePosition:8)", error.InnerException!.Message);
    }

    [Fact]
    public void SerializationErrorsOfTextApisAreWrapped()
    {
        var value = new RegressionFailure();
        Assert.IsType<InvalidOperationException>(Assert.Throws<TinyhandException>(() => TinyhandSerializer.SerializeObjectToUtf8(value)).InnerException);
        Assert.IsType<InvalidOperationException>(Assert.Throws<TinyhandException>(() => TinyhandSerializer.SerializeObjectToUtf8RentMemory(value)).InnerException);
        Assert.IsType<InvalidOperationException>(Assert.Throws<TinyhandException>(() => TinyhandSerializer.SerializeToUtf8(value)).InnerException);
        Assert.IsType<InvalidOperationException>(Assert.Throws<TinyhandException>(() => TinyhandSerializer.SerializeToString(value)).InnerException);
        Assert.IsType<InvalidOperationException>(Assert.Throws<TinyhandException>(() => TinyhandSerializer.SerializeToUtf8(new ArrayBufferWriter<byte>(), value)).InnerException);
    }

    [Fact]
    public void EmptyWriterReturnsAnEmptyArray()
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        var derived = writer.CreateWithSameSettings();
        try
        {
            derived.FlushAndGetArray(out var array, out var written, out _);
            Assert.NotNull(array);
            Assert.Equal(0, written);
        }
        finally
        {
            derived.Dispose();
            writer.Dispose();
        }
    }

    [Theory]
    [InlineData(100)]
    [InlineData(400_000)] // The bytes are counted before a buffer is rented.
    public void TextOfAnyLengthIsDeserialized(int length)
    {
        var value = string.Concat(Enumerable.Repeat("aé漢😀", length / 5));
        Assert.Equal(value, TinyhandSerializer.DeserializeFromString<string>('"' + value + '"'));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<string>('"' + value + "\uD800\""));
    }

    [Fact]
    public void ContiguousBufferGrowsAndReturnsItsArray()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => default(ContiguousBuffer).Advance(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => default(ContiguousBuffer).GetSpan(-1).Clear());

        // The request is larger than an array can be. The message tells the check of the buffer from the one of the runtime.
        Assert.Contains("contiguous", Assert.Throws<OutOfMemoryException>(() => default(ContiguousBuffer).GetSpan(int.MaxValue).Clear()).Message, StringComparison.Ordinal);

        var buffer = default(ContiguousBuffer);
        Assert.True(buffer.WrittenSpan.IsEmpty);
        buffer.Dispose(); // Nothing was rented.
        try
        {
            for (var i = 0; i < 100_000; i++)
            {
                buffer.GetSpan(i % 3)[0] = unchecked((byte)i);
                buffer.Advance(1);
            }

            Assert.Equal(100_000, buffer.WrittenCount);
            Assert.Equal(Enumerable.Range(0, 100_000).Select(x => unchecked((byte)x)), buffer.WrittenSpan.ToArray());

            Assert.True(buffer.GetMemory(1_000_000).Length >= 1_000_000);
            Assert.Equal(100_000, buffer.WrittenCount);
            Assert.Equal(unchecked((byte)99_999), buffer.WrittenSpan[^1]);

            // The written data and the request together do not fit into an array. Nothing is rented before the exception, so a copy can be used.
            var copy = buffer;
            Assert.Throws<OutOfMemoryException>(() => { copy.GetMemory(Array.MaxLength); });
            Assert.Equal(100_000, buffer.WrittenCount);
            Assert.Equal(unchecked((byte)99_999), buffer.WrittenSpan[^1]);
        }
        finally
        {
            buffer.Dispose();
        }

        Assert.Equal(0, buffer.WrittenCount);
        buffer.Dispose();
    }

    private static TinyhandSerializerOptions Limited(TinyhandDeserializationLimits limits)
        => TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData.WithLimits(limits) };

    public sealed class NestedDeserialization
    {
        public int[]? Values { get; set; }
    }

    private sealed class NestedDeserializationFormatter : ITinyhandFormatter<NestedDeserialization>
    {
        public void Serialize(ref TinyhandWriter writer, NestedDeserialization? value, TinyhandSerializerOptions options)
            => writer.Write(TinyhandSerializer.Serialize(value?.Values, options));

        public void Deserialize(ref TinyhandReader reader, ref NestedDeserialization? value, TinyhandSerializerOptions options)
            => value = new() { Values = TinyhandSerializer.Deserialize<int[]>(reader.ReadBytesToArray(), options) };

        public NestedDeserialization Reconstruct(TinyhandSerializerOptions options) => new();

        public NestedDeserialization? Clone(NestedDeserialization? value, TinyhandSerializerOptions options) => value;
    }

    [Fact]
    public void UnusedMemoryOfTheWriterIsNotCompressed()
    {
        // The writer creates an empty segment if the requested memory is not used. An empty block was written, which cannot be read.
        for (var length = 32_400; length < 32_800; length++)
        {
            var value = new RegressionReservation() { Data = new byte[length] };
            var binary = TinyhandSerializer.Serialize(value, TinyhandSerializerOptions.Lz4);
            Assert.Equal(length, TinyhandSerializer.Deserialize<RegressionReservation>(binary, TinyhandSerializerOptions.Lz4)!.Data.Length);
        }
    }

    [Theory]
    [InlineData(10)]
    [InlineData(65_535)]
    [InlineData(65_536)]
    public void ExtensionOfAStringConvertibleMemberIsNotAnIdentifier(int length)
    {
        // An extension with a 32-bit length was read as an identifier.
        var value = new RegressionExtensionOwner() { Extension = new() { Data = new byte[length] } };
        Assert.Equal(length, TinyhandSerializer.Deserialize<RegressionExtensionOwner>(TinyhandSerializer.Serialize(value))!.Extension.Data.Length);
    }

    [Fact]
    public async Task ExceptionsOfTheStreamAreWrapped()
    {
        var writable = new MemoryStream();
        writable.Write([1, 2, 3]);
        writable.Dispose();
        var readOnly = new MemoryStream([1, 2, 3]);
        readOnly.Dispose();
        foreach (var stream in new Stream[] { writable, readOnly, new StreamWithoutLength([1, 2, 3]) })
        {
            Assert.NotNull(Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<int>(stream, null, TestContext.Current.CancellationToken)).InnerException);
            Assert.NotNull((await Assert.ThrowsAsync<TinyhandException>(() => TinyhandSerializer.DeserializeAsync<int>(stream, null, TestContext.Current.CancellationToken).AsTask())).InnerException);
        }
    }

    [Fact]
    public void LevelOfAWriterIsTheDefaultLevel()
    {
        // The level was 0 if no constructor was called, so members with a level were not written.
        Assert.Equal(TinyhandWriter.DefaultLevel, default(TinyhandWriter).Level);
        var writer = new TinyhandWriter();
        try
        {
            Assert.Equal(TinyhandWriter.DefaultLevel, writer.Level);
            foreach (var level in new[] { int.MinValue, -1, 0, 1, TinyhandWriter.DefaultLevel, int.MaxValue })
            {
                writer.Level = level;
                Assert.Equal(level, writer.Level);
                Assert.Equal(level, writer.CreateWithSameSettings().Level);
            }
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Fact]
    public void ExceptionsOfExternalBufferWritersNameTheMethod()
    {
        using var sequence = new ByteSequence();
        Assert.Contains("FlushAndGetRentMemory()", Assert.Throws<InvalidOperationException>(() => new TinyhandWriter(sequence).FlushAndGetRentMemory()).Message);
        Assert.Contains("FlushAndGetReadOnlySpan()", Assert.Throws<InvalidOperationException>(() => new TinyhandWriter(sequence).FlushAndGetReadOnlySpan(out _, out _)).Message);
    }

    [Fact]
    public void ContiguousCopyOfSeveralSegmentsIsReused()
    {
        using var sequence = new ByteSequence();
        var expected = new List<byte>();
        for (var i = 0; i < 5; i++)
        {
            var span = sequence.GetSpan(ByteSequence.DefaultVaultSize);
            span.Slice(0, ByteSequence.DefaultVaultSize).Fill((byte)i);
            sequence.Advance(ByteSequence.DefaultVaultSize);
            expected.AddRange(Enumerable.Repeat((byte)i, ByteSequence.DefaultVaultSize));
            Assert.Equal(expected, sequence.ToReadOnlySpan().ToArray());
        }

        var length = 0;
        Assert.Equal(0, Tinyhand.Tests.TestHelper.MeasureAllocation(() => length = sequence.ToReadOnlySpan().Length));
        Assert.Equal(expected.Count, length);

        sequence.Dispose();
        Assert.True(sequence.ToReadOnlySpan().IsEmpty);
        sequence.GetSpan(1)[0] = 9;
        sequence.Advance(1);
        Assert.Equal([9], sequence.ToReadOnlySpan().ToArray());
    }

    private sealed class StreamWithoutLength(byte[] data) : MemoryStream(data)
    {
        public override long Length => throw new IOException();
    }
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class RegressionText
{
    public string Name { get; set; } = string.Empty;

    public int Number { get; set; }
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class RegressionFailure
{
    public int Number { get => throw new InvalidOperationException(); set { } }
}

[TinyhandObject]
public partial class RegressionReservation
{
    [IgnoreMember]
    public byte[] Data { get; set; } = [];

    static void ITinyhandSerializable<RegressionReservation>.Serialize(ref TinyhandWriter writer, scoped ref RegressionReservation? value, TinyhandSerializerOptions options)
    {
        writer.Write(value!.Data);
        writer.Ensure(200); // Memory for optional data that is not written.
    }

    static void ITinyhandSerializable<RegressionReservation>.Deserialize(ref TinyhandReader reader, scoped ref RegressionReservation? value, TinyhandSerializerOptions options)
        => value = new() { Data = reader.ReadBytesToArray() };
}

[TinyhandObject]
public partial class RegressionExtension : IStringConvertible<RegressionExtension>
{
    [IgnoreMember]
    public byte[] Data { get; set; } = [];

    static int IStringConvertible<RegressionExtension>.MaxStringLength => 100;

    static void ITinyhandSerializable<RegressionExtension>.Serialize(ref TinyhandWriter writer, scoped ref RegressionExtension? value, TinyhandSerializerOptions options)
        => writer.WriteExtensionFormat(new ExtensionResult(42, value!.Data));

    static void ITinyhandSerializable<RegressionExtension>.Deserialize(ref TinyhandReader reader, scoped ref RegressionExtension? value, TinyhandSerializerOptions options)
        => value = new() { Data = reader.ReadRaw((int)reader.ReadExtensionFormatHeader().Length).ToArray() };

    static bool IStringConvertible<RegressionExtension>.TryParse(ReadOnlySpan<char> source, out RegressionExtension? @object, out int charsRead, IConversionOptions? conversionOptions)
    {
        @object = default;
        charsRead = 0;
        return false;
    }

    int IStringConvertible<RegressionExtension>.GetStringLength() => -1;

    bool IStringConvertible<RegressionExtension>.TryFormat(Span<char> destination, out int charsWritten, IConversionOptions? conversionOptions)
    {
        charsWritten = 0;
        return false;
    }
}

[TinyhandObject]
public partial class RegressionExtensionOwner
{
    [Key(0)]
    public RegressionExtension Extension { get; set; } = new();
}
