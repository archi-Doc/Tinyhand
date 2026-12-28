// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.IO;
using Arc;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Tests;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Its string is a run of characters, and parsing it allocates nothing but the instance.
/// </summary>
[TinyhandObject]
public partial class StringLengthValue : IStringConvertible<StringLengthValue>
{
    [Key(0)]
    public int Length { get; set; }

    public static int MaxStringLength => 64;

    public static bool TryParse(ReadOnlySpan<char> source, out StringLengthValue? instance, out int charsRead, IConversionOptions? conversionOptions = default)
    {
        instance = new() { Length = source.Length, };
        charsRead = source.Length;
        return true;
    }

    public int GetStringLength() => this.Length;

    public bool TryFormat(Span<char> destination, out int charsWritten, IConversionOptions? conversionOptions = default)
    {
        destination.Slice(0, this.Length).Fill('x');
        charsWritten = this.Length;
        return true;
    }
}

/// <summary>
/// The methods that generated code calls for a member whose type implements <see cref="IStringConvertible{T}"/>.
/// </summary>
public class SerializerStringConvertibleTest
{
    [Theory]
    [InlineData("A3787878", 3)] // fixstr
    [InlineData("D903787878", 3)] // str 8
    [InlineData("DA0003787878", 3)] // str 16
    [InlineData("DB00000003787878", 3)] // str 32
    [InlineData("C90000000361787878", 3)] // ext 32 with the code of an identifier
    [InlineData("9107", 7)] // The usual format of the type.
    public void StringsAndIdentifiersAreParsedAndOtherDataIsDeserialized(string hex, int expected)
    {
        var data = Convert.FromHexString(hex);
        foreach (var reconstruct in new[] { false, true })
        {
            Assert.Equal((expected, 0), Read(data, reconstruct, TinyhandSerializerOptions.Standard));
        }
    }

    [Fact]
    public void OtherExtensionsAreLeftToTheType()
    {
        foreach (var reconstruct in new[] { false, true })
        {
            Assert.Throws<TinyhandUnexpectedCodeException>(() => Read(Convert.FromHexString("C9000000016200"), reconstruct, TinyhandSerializerOptions.Standard));

            // The code of the extension is missing: the reader reports it.
            Assert.Throws<EndOfStreamException>(() => Read(Convert.FromHexString("C900000001"), reconstruct, TinyhandSerializerOptions.Standard));
        }
    }

    [Theory]
    [Trait("Category", "Allocation")]
    [InlineData(false)]
    [InlineData(true)]
    public void StringConvertibleValuesAreParsedWithoutATemporaryString(bool reconstruct)
    {
        var data = TinyhandSerializer.Serialize(new string('x', 44));
        var options = TinyhandSerializerOptions.ConvertToString with { Security = TinyhandSecurity.TrustedData.WithLimits(TinyhandDeserializationLimits.Unrestricted), }; // No budget object per reader.
        var instance = TestHelper.MeasureAllocation(() => GC.KeepAlive(new StringLengthValue()));
        var sum = 0L;
        Assert.Equal(instance, TestHelper.MeasureAllocation(() => sum += Read(data, reconstruct, options).Length)); // A string of this length adds 112 bytes per value.
        Assert.Equal(0, sum % 44);
        Assert.NotEqual(0, sum);
    }

    private static (int Length, int Remaining) Read(byte[] data, bool reconstruct, TinyhandSerializerOptions options)
    {
        var reader = new TinyhandReader(data);
        StringLengthValue? value = null;
        if (reconstruct)
        {
            TinyhandSerializer.ReadStringConvertibleOrDeserializeAndReconstructObject(ref reader, ref value!, options);
        }
        else
        {
            TinyhandSerializer.ReadStringConvertibleOrDeserializeObject(ref reader, ref value, options);
        }

        return (value!.Length, reader.Remaining);
    }
}
