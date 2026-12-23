// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Linq;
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
