// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Arc;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Tree;
using Xunit;

namespace XUnitTest.Tests;

public class TextRegressionTest
{
    [Fact]
    public void ManyExtensionsDoNotExhaustTheStack()
    {
        // The stack grew with every date, and the process was terminated.
        var time = new DateTime(2026, 12, 24, 1, 2, 3, DateTimeKind.Utc);
        var dates = Enumerable.Range(0, 20_000).Select(x => time.AddSeconds(x)).ToArray();
        var numbers = Enumerable.Range(0, 20_000).Select(x => UInt128.MaxValue - (UInt128)x).ToArray();
        Exception? exception = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    Assert.Equal(dates, TinyhandSerializer.DeserializeFromUtf8<DateTime[]>(TinyhandSerializer.SerializeToUtf8(dates)));
                    Assert.Equal(numbers, TinyhandSerializer.DeserializeFromUtf8<UInt128[]>(TinyhandSerializer.SerializeToUtf8(numbers)));
                }
                catch (Exception ex)
                {
                    exception = ex;
                }
            },
            256 * 1024);
        thread.Start();
        thread.Join();
        Assert.Null(exception);
    }

    [Fact]
    public void Int128SurvivesTextConversion()
    {
        Int128[] signed = [0, -1, long.MinValue, long.MaxValue, (Int128)long.MaxValue + 1, (Int128)long.MinValue - 1, ulong.MaxValue, Int128.MinValue, Int128.MaxValue];
        UInt128[] unsigned = [0, 1, long.MaxValue, ulong.MaxValue, (UInt128)ulong.MaxValue + 1, UInt128.MaxValue];
        foreach (var compose in new[] { TinyhandComposeOption.Standard, TinyhandComposeOption.Simple, TinyhandComposeOption.Strict })
        {
            var options = TinyhandSerializerOptions.ConvertToString with { Compose = compose };
            var text = TinyhandSerializer.SerializeToString(signed, options);
            Assert.Contains("\"-170141183460469231731687303715884105728\"", text);
            Assert.Equal(signed, TinyhandSerializer.DeserializeFromString<Int128[]>(text));

            text = TinyhandSerializer.SerializeToString(unsigned, options);
            Assert.Contains("\"340282366920938463463374607431768211455\"", text);
            Assert.Equal(unsigned, TinyhandSerializer.DeserializeFromString<UInt128[]>(text));

            var map = signed.ToDictionary(x => x, x => unchecked((UInt128)x));
            Assert.Equal(map, TinyhandSerializer.DeserializeFromString<Dictionary<Int128, UInt128>>(TinyhandSerializer.SerializeToString(map, options)));
        }

        // The syntax tree has the same representation.
        TinyhandTreeConverter.FromBinaryToElement(TinyhandSerializer.Serialize(signed), out var element, TinyhandSerializerOptions.Standard);
        Assert.Equal(signed, TinyhandSerializer.DeserializeFromElement<Int128[]>(element));
        Assert.Contains(((Group)element).ElementList, x => x is StringValue { Utf16: "-170141183460469231731687303715884105728" });
        TinyhandTreeConverter.FromBinaryToElement(TinyhandSerializer.Serialize(unsigned), out element, TinyhandSerializerOptions.Standard);
        Assert.Equal(unsigned, TinyhandSerializer.DeserializeFromElement<UInt128[]>(element));
    }

    [Fact]
    public void Int128StringsMustBeIntegersInRange()
    {
        foreach (var text in new[] { "\"\"", "\"a\"", "\"1.5\"", "\"1 2\"", "\"340282366920938463463374607431768211456\"", "\"-170141183460469231731687303715884105729\"" })
        {
            foreach (var action in new Action[] { () => TinyhandSerializer.DeserializeFromString<Int128>(text), () => TinyhandSerializer.DeserializeFromString<UInt128>(text) })
            {
                var exception = Assert.Throws<TinyhandException>(action);
                Assert.Contains("expected: Integer actual: String (Line:1", exception.InnerException!.Message);
            }
        }

        // Only the 128-bit readers accept a string.
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<long>("\"1\""));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<UInt128>("\"-1\""));

        // A failure leaves the reader behind the code, as for the other types.
        var data = TinyhandSerializer.Serialize("abc");
        Assert.Throws<TinyhandUnexpectedCodeException>(() => new TinyhandReader(data).ReadInt128());
        var reader = new TinyhandReader([.. TinyhandSerializer.Serialize("-12"), .. TinyhandSerializer.Serialize("34"), 5]);
        Assert.Equal(-12, reader.ReadInt128());
        Assert.Equal((UInt128)34, reader.ReadUInt128());
        Assert.Equal(5, reader.ReadInt32());
    }

    [Fact]
    public void OtherExtensionsAreShownAsText()
    {
        // The text is only informational: the type code and the data of the extension.
        byte[] data = [0x92, MessagePackCode.FixExt1, 10, 0xff, MessagePackCode.Ext8, 3, MessagePackExtensionCodes.Int128, 1, 2, 3];
        var text = Convert(data);
        Assert.Equal("{\"[10,\\\"/w==\\\"]\", \"[96,\\\"AQID\\\"]\"}", text);
        TinyhandTreeConverter.FromBinaryToElement(data, out var element, TinyhandSerializerOptions.Standard);
        Assert.Equal(["[10,\"/w==\"]", "[96,\"AQID\"]"], ((Group)element).ElementList.Select(x => ((StringValue)x).Utf16));

        // An identifier is written as is.
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            writer.WriteMapHeader(1);
            writer.WriteIdentifier("name"u8);
            writer.Write(1);
            data = writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }

        Assert.Equal("{name=1}", Convert(data));
        TinyhandTreeConverter.FromBinaryToElement(data, out element, TinyhandSerializerOptions.Standard);
        Assert.Equal("name", Assert.IsType<IdentifierValue>(Assert.IsType<Assignment>(((Group)element).ElementList[0]).LeftElement).Utf16);

        static string Convert(byte[] data)
        {
            var writer = Arc.IO.TinyhandRawWriter.CreateFromThreadStaticBuffer();
            try
            {
                TinyhandTreeConverter.FromBinaryToUtf8(data, ref writer, TinyhandSerializerOptions.ConvertToSimpleString);
                return Encoding.UTF8.GetString(writer.FlushAndGetArray());
            }
            finally
            {
                writer.Dispose();
            }
        }
    }

    [Theory]
    [InlineData("a = = 1", "Line: 1, Byte Position: 5")]
    [InlineData("a = 1\nb = = 1", "Line: 2, Byte Position: 5")]
    public void DoubleEqualsIsASyntaxError(string text, string position)
    {
        // The exception was a plain System.Exception without the position.
        Assert.Contains(position, Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(text)).Message);
    }

    [Fact]
    public void ClosingBraceCanHaveAnyIndentation()
    {
        // A closing brace that was indented by an even number of spaces added empty groups.
        string[] texts = ["a = {1, 2\n@}", "a = {\n  1\n  2\n@}", "a = {\n@  1, 2}", "a =\n  b = {1, 2\n@}\n  c = 3", "a = {\n  b = {1\n@}\n@}"];
        foreach (var text in texts)
        {
            var expected = Convert.ToHexString(ToBinary(text.Replace("@}", "}")));
            for (var i = 0; i < 12; i++)
            {
                Assert.Equal(expected, Convert.ToHexString(ToBinary(text.Replace("@}", new string(' ', i) + "}"))));
                Assert.Equal(expected, Convert.ToHexString(TreeToBinary(text.Replace("@}", new string(' ', i) + "}"))));
            }
        }

        Assert.Equal<int[]>([[1], [2]], TinyhandSerializer.DeserializeFromString<List<int[]>>("{\n  {1}, {2}\n    }"));

        static byte[] ToBinary(string text)
        {
            var writer = TinyhandWriter.CreateFromBytePool();
            try
            {
                TinyhandTreeConverter.FromUtf8ToBinary(Encoding.UTF8.GetBytes(text.Replace("@", string.Empty)), ref writer, true);
                return writer.FlushAndGetArray();
            }
            finally
            {
                writer.Dispose();
            }
        }

        static byte[] TreeToBinary(string text)
        {
            TinyhandTreeConverter.FromElementToBinary(TinyhandParser.Parse(text.Replace("@", string.Empty)), out var binary, TinyhandSerializerOptions.Standard);
            return binary;
        }
    }

    [Theory]
    [InlineData("{Number=5}")]
    [InlineData("{ Number=5 }")]
    [InlineData("{  Number = 5  }")]
    [InlineData("{\n  Number = 5\n  Name = \"a\"\n}")]
    [InlineData("{\nNumber = 5\nName = \"a\"\n}")]
    [InlineData("{\tNumber=5, Name=a}")]
    public void TextInBracesCanHaveWhiteSpace(string text)
    {
        // White space after the brace was an indentation of the first level.
        foreach (var options in new[] { null, TinyhandSerializerOptions.ConvertToSimpleString, TinyhandSerializerOptions.ConvertToStrictString })
        {
            if (options?.Compose == TinyhandComposeOption.Strict && text.StartsWith("{\nN", StringComparison.Ordinal))
            {// The strict format does not accept items without an indentation.
                continue;
            }

            Assert.Equal(5, TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<TextRegressionConvertible>(text, options)?.Number);
        }
    }

    [Theory]
    [InlineData("a = home/", 9)]
    [InlineData("a = 1 /", 7)]
    [InlineData("/", 1)]
    public void SingleSlashAtTheEndIsNotAComment(string text, int position)
    {
        // The slash was dropped.
        var ex = Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(text));
        Assert.Contains($"Byte Position: {position}", ex.Message);
        ex = Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<RegressionText>(text));
        Assert.Contains($"Byte Position: {position}", ex.Message);

        // The other comments can end with the text.
        Assert.Equal(1, TinyhandSerializer.DeserializeFromString<RegressionText>("Number = 1 //")!.Number);
        Assert.Equal(1, TinyhandSerializer.DeserializeFromString<RegressionText>("Number = 1 #")!.Number);
    }

    [Fact]
    public void ContextualElementsHaveNoBinaryRepresentation()
    {
        // The header included the comments and line feeds.
        var array = new Group();
        array.Add(new LongValue(1));
        array.Add(new Comment("// c"u8.ToArray()));
        array.Add(new LineFeed());
        array.Add(new LongValue(2));
        TinyhandTreeConverter.FromElementToBinary(array, out var binary, TinyhandSerializerOptions.Standard);
        Assert.Equal([0x92, 1, 2], binary);

        var map = (Group)TinyhandParser.Parse("a = 1, b = 2");
        map.Add(new Comment("// c"u8.ToArray()));
        TinyhandTreeConverter.FromElementToBinary(map, out binary, TinyhandSerializerOptions.Standard);
        Assert.Equal([0x82, 0xA1, (byte)'a', 1, 0xA1, (byte)'b', 2], binary);
    }

    [Fact]
    public void IndentedTextInBracesKeepsItsValue()
    {// Both "null in Items" and "Items = null" are valid, and the text without the braces decides.
        Assert.Equal([null], TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<TextRegressionConvertible>("{Items=\n  null\n}")!.Items);
    }

    [Fact]
    public void ErrorInTextOverTheLimitIsATinyhandException()
    {// The length of the Base64 string is not valid.
        var options = TinyhandSerializerOptions.ConvertToString;
        options = options with { Security = options.Security.WithLimits(TinyhandDeserializationLimits.UntrustedData with { MaximumInputBytes = 5 }) };
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromUtf8<byte[]>("b\"A\" // comment"u8, options));
    }

    [Theory]
    [InlineData("{", "")]
    [InlineData("", "=")]
    [InlineData("", "}")]
    public void PositionOfAnErrorIsNotSearchedInTextOverTheLimit(string start, string end)
    {
        // The syntax tree for the message used far more memory than the text.
        var utf8 = Encoding.UTF8.GetBytes(start + string.Concat(Enumerable.Repeat("1 ", 100_000)) + end);
        var options = TinyhandSerializerOptions.ConvertToString;
        Assert.Contains("Byte Position", Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromUtf8<int[]>(utf8, options)).Message);

        options = options with { Security = options.Security.WithLimits(TinyhandDeserializationLimits.UntrustedData with { MaximumInputBytes = 1_000 }) };
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromUtf8<int[]>(utf8, options));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 500_000);
    }
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class TextRegressionConvertible : IStringConvertible<TextRegressionConvertible>
{
    public int Number { get; set; }

    public string Name { get; set; } = string.Empty;

    public List<string?>? Items { get; set; }

    static int IStringConvertible<TextRegressionConvertible>.MaxStringLength => 100;

    static bool IStringConvertible<TextRegressionConvertible>.TryParse(ReadOnlySpan<char> source, out TextRegressionConvertible? @object, out int charsRead, IConversionOptions? conversionOptions)
    {
        @object = default;
        charsRead = 0;
        return false;
    }

    int IStringConvertible<TextRegressionConvertible>.GetStringLength() => -1;

    bool IStringConvertible<TextRegressionConvertible>.TryFormat(Span<char> destination, out int charsWritten, IConversionOptions? conversionOptions)
    {
        charsWritten = 0;
        return false;
    }
}
