// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Arc.IO;
using Tinyhand;
using Tinyhand.Tree;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Covers the edges of <see cref="TinyhandTreeConverter"/>: what counts as compressed data, invalid LZ4 block arrays,
/// and the tree conversions that no other test completes.
/// </summary>
public class TreeConverterBoundaryTest
{
    private static readonly TinyhandSerializerOptions Options = TinyhandSerializerOptions.Standard;

    private static readonly TinyhandSerializerOptions Untrusted = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData };

    [Fact]
    public void TextConversionAppliesNoOtherLimitsToTheFirstElement()
    {// An array that starts with any extension value was examined like compressed data, with the limits for collections, payloads, and UTF-8.
        var reference = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandDeserializationLimits.Unrestricted) };

        var dates = TinyhandSerializer.Serialize(new DateTime[TinyhandDeserializationLimits.UntrustedData.MaximumCollectionLength + 1]);
        Assert.Equal(ConvertToUtf8(dates, reference), ConvertToUtf8(dates, Untrusted));

        // The same array with another first element was always converted.
        var numbers = TinyhandSerializer.Serialize(new long[TinyhandDeserializationLimits.UntrustedData.MaximumCollectionLength + 1]);
        Assert.Equal(ConvertToUtf8(numbers, reference), ConvertToUtf8(numbers, Untrusted));

        byte[] identifier = [0x92, 0xC7, 2, MessagePackExtensionCodes.Identifier, 0xC3, 0x28, 1]; // [identifier(invalid UTF-8), 1]
        Assert.Equal(ConvertToUtf8(identifier, reference), ConvertToUtf8(identifier, Untrusted));

        byte[] extension = [0x92, 0xC7, 32, 5, .. new byte[32], 1]; // [ext(5: 32 bytes), 1]
        Assert.Equal(ConvertToUtf8(extension, reference), ConvertToUtf8(extension, WithLimits(TinyhandDeserializationLimits.UntrustedData with { MaximumBinaryBytes = 16 })));
    }

    [Fact]
    public void CompressedDataIsRecognizedWithEveryExtensionHeader()
    {
        var value = Enumerable.Repeat("text", 20).ToArray();
        var expected = ConvertToText(TinyhandSerializer.Serialize(value), Options);
        var compressed = TinyhandSerializer.Serialize(value, TinyhandSerializerOptions.Lz4);
        Assert.Equal("92D462", Convert.ToHexString(compressed, 0, 3)); // [fixext 1 (98: length 103), bin]
        var length = compressed[3];
        var rest = compressed[4..];
        foreach (var data in new byte[][]
        {
            compressed,
            [0x92, 0xD5, 98, 0xCC, length, .. rest], // fixext 2
            [0x92, 0xC7, 3, 98, 0xCD, 0, length, .. rest], // ext 8
            [0x92, 0xC8, 0, 1, 98, length, .. rest], // ext 16
            [0x92, 0xC9, 0, 0, 0, 1, 98, length, .. rest], // ext 32
            [0xDC, 0, 2, 0xC8, 0, 1, 98, length, .. rest], // array 16
            [0xDD, 0, 0, 0, 2, 0xC9, 0, 0, 0, 1, 98, length, .. rest], // array 32
        })
        {
            Assert.Equal(expected, ConvertToText(data, Untrusted));
        }
    }

    [Theory]
    [InlineData("91D4")] // fixext 1
    [InlineData("91C703")] // ext 8
    [InlineData("91C80001")] // ext 16
    [InlineData("91C900000001")] // ext 32
    [InlineData("DC0001C703")] // array 16
    [InlineData("DD00000001C80001")] // array 32
    public void ExtensionHeaderWithoutTypeCodeIsNotCompressedData(string hex)
    {// The data ends where the type code is looked up.
        var binary = Convert.FromHexString(hex);
        Assert.Throws<EndOfStreamException>(() => ConvertToText(binary, Options));
        Assert.Throws<EndOfStreamException>(() => ConvertToText(binary, Untrusted));
    }

    [Theory]
    [InlineData("92C70962CF0000000100000000C40100")] // 4,294,967,296 as uint 64
    [InlineData("92C70562CE80000000C40100")] // 2,147,483,648 as uint 32
    [InlineData("92C70962D38000000000000000C40100")] // long.MinValue
    public void Lz4BlockLengthOutsideInt32IsInvalidData(string hex)
    {// An OverflowException before, which is not among the exceptions that the converters document.
        var binary = Convert.FromHexString(hex);
        Assert.Equal("Invalid LZ4 block length.", Assert.Throws<TinyhandException>(() => TinyhandTreeConverter.FromBinaryToElement(binary, out _, Options)).Message);
        Assert.Equal("Invalid LZ4 block length.", Assert.Throws<TinyhandException>(() => ConvertToText(binary, Options)).Message);
    }

    [Fact]
    public void DataAfterACompressedValueIsNotConverted()
    {
        var text = new string('a', 100);
        var plain = TinyhandSerializer.Serialize(text);
        var compressed = TinyhandSerializer.Serialize(text, TinyhandSerializerOptions.Lz4);
        Assert.Equal(0x92, compressed[0]); // [ext(98), bin]
        var number = TinyhandSerializer.Serialize(12345);
        var expected = ConvertToText(plain, Options);
        Assert.Equal("\"" + text + "\"", expected);
        Assert.Equal(expected, ConvertToText([.. compressed, .. number], Options));
        Assert.Equal(expected, ConvertToText([.. compressed, .. compressed], Options));

        // Data that is not compressed is a sequence of values: one per line, or separated like the items of an array.
        Assert.Equal(expected + "\n12345", ConvertToText([.. plain, .. number], Options));
        Assert.Equal(expected + ", 12345", ConvertToText([.. plain, .. number], TinyhandSerializerOptions.ConvertToSimpleString));
        Assert.Equal(expected, ConvertToText([.. compressed, .. number], TinyhandSerializerOptions.ConvertToSimpleString));

        // Only the first value is decompressed. At another position it is an array like any other, and does not end the conversion.
        var sequence = ConvertToText([.. number, .. compressed, .. number], TinyhandSerializerOptions.ConvertToSimpleString);
        Assert.StartsWith("12345, {\"[98,", sequence);
        Assert.EndsWith("}, 12345", sequence);
    }

    [Fact]
    public void GetElementFromPositionOnANewThread()
    {// The buffer of the thread is created by whichever conversion comes first.
        var tree = TinyhandParser.Parse("a = 1, b = 2"); // 82 A1 61 | 01 | A1 62 | 02
        Element? found = null;
        var thread = new Thread(() => found = TinyhandTreeConverter.GetElementFromPosition(tree, 3, Options));
        thread.Start();
        thread.Join();
        Assert.Equal("a", Assert.IsType<IdentifierValue>(found).Utf16); // Three bytes are read: the element before the value 1 is its key.
    }

    [Fact]
    public void AssignmentAsTheRoot()
    {// The key and the value, without a map around them, as FromUtf8ToBinary writes "a" = 1 when the braces are not omitted.
        TinyhandTreeConverter.FromElementToBinary(new Assignment(new StringValue("a"), new LongValue(1)), out var binary, Options);
        Assert.Equal("A16101", Convert.ToHexString(binary));
    }

    private static TinyhandSerializerOptions WithLimits(TinyhandDeserializationLimits limits)
        => TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData.WithLimits(limits) };

    private static string ConvertToText(byte[] binary, TinyhandSerializerOptions options)
        => Encoding.UTF8.GetString(ConvertToUtf8(binary, options));

    private static byte[] ConvertToUtf8(byte[] binary, TinyhandSerializerOptions options)
    {
        var writer = TinyhandRawWriter.CreateFromBytePool();
        try
        {
            TinyhandTreeConverter.FromBinaryToUtf8(binary, ref writer, options);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }
}
