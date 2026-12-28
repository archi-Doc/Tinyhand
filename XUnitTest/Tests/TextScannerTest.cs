// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Linq;
using System.Text;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Tree;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Checks the vectorized searches against simple loops, and the positions and values of the text that contains line breaks and white spaces.
/// </summary>
public class TextScannerTest
{
    [Fact]
    public void SearchesMatchSimpleLoops()
    {
        var random = new Random(20261224);
        byte[] alphabet = [(byte)'a', (byte)'a', (byte)'a', (byte)' ', (byte)'"', (byte)'\'', (byte)'\\', 0x0A, 0x09, 0x0D, 0x0E, 0x01, 0x1F, 0x7F, 0xE2, 0x80, 0xA8, 0xA9, 0xE3];
        var utf8 = new byte[80];
        for (var i = 0; i < 40_000; i++)
        {
            // Mostly plain text, so that the searches pass the first block.
            var special = random.Next(1, 12);
            for (var j = 0; j < utf8.Length; j++)
            {
                utf8[j] = random.Next(special) == 0 ? alphabet[random.Next(alphabet.Length)] : (byte)'x';
            }

            var text = utf8.AsSpan(0, random.Next(utf8.Length));
            var position = random.Next(text.Length + 1);
            var quote = random.Next(2) == 0 ? (byte)'"' : (byte)'\'';

            var end = FindEndOfString(text, position, quote, out var hasEscape);
            Assert.Equal(end, TinyhandTextScanner.FindEndOfString(text, position, quote, out var hasEscape2));
            Assert.Equal(hasEscape && end < text.Length, hasEscape2 && end < text.Length);

            var shortEnd = TinyhandTextScanner.FindEndOfShortString(text, position, quote);
            var isShort = !hasEscape && end < position + 16 && end < text.Length && text[end] == quote;
            Assert.Equal(isShort && position + 16 <= text.Length ? end : -1, shortEnd);

            Assert.Equal(FindEndOfLiteral(text, position, quote), TinyhandTextScanner.FindEndOfLiteral(text, position, quote));
            Assert.Equal(IndexOfLineBreak(text, out var length), TinyhandTextScanner.IndexOfLineBreak(text, out var length2));
            Assert.Equal(length, length2);
        }
    }

    [Theory]
    [InlineData("/* a\nb */ )", 2, 6)]
    [InlineData("/* a\u2028b\u2029c */ )", 3, 6)]
    [InlineData("// a\r\n// b\u2028)", 3, 1)]
    [InlineData("# a\u2029)", 2, 1)]
    [InlineData("#\n//\n)", 3, 1)]
    [InlineData("a = \"\"\"x\ny\u2028z\u2029\"\"\" )", 4, 5)]
    [InlineData("a = \"\"\"x\"\"\" )", 1, 13)]
    [InlineData("a = 1\u2028\u3000\u00A0)", 2, 6)]
    [InlineData("a = 1\u2029\n\n)", 4, 1)]
    [InlineData("a = \"\u2028\u00E9\" )", 1, 13)] // Not a line break in a string.
    [InlineData("a = 'x\u0002'", 1, 6)] // The position after the opening quote.
    [InlineData("\n  a = \"x\n\"", 2, 8)]
    [InlineData("\na = \"\"\"x\u0002\"\"\"", 2, 8)]
    [InlineData("\na = \"\"\"x\"\"", 2, 8)]
    [InlineData("\na = b\"AAEC", 2, 7)]
    [InlineData("\na = b\"AA\\EC\"", 2, 7)]
    [InlineData("{\"a\\\nb\",\n  1-2}", 3, 3)] // A line feed after a backslash.
    [InlineData("a = \"\\\n\\\n\" )", 3, 3)]
    [InlineData("a = & 5", 1, 5)]
    [InlineData("a = &unknown 5", 1, 5)]
    [InlineData("a = @ 5", 1, 5)]
    [InlineData("a = @5", 1, 6)]
    public void ErrorsHaveAPosition(string text, int line, int position)
    {
        var expected = $"Line: {line}, Byte Position: {position}, ";
        var utf8 = Encoding.UTF8.GetBytes(text);
        Assert.StartsWith(expected, Assert.Throws<TinyhandException>(() => FromText(utf8)).Message);
        Assert.StartsWith(expected, Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(utf8)).Message);
        Assert.StartsWith(expected, Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(utf8, TinyhandParserOptions.ContextualInformation)).Message);
    }

    [Theory]
    [InlineData("}", 1, 1)]
    [InlineData("a = 1}", 1, 6)]
    [InlineData("{}}", 1, 3)]
    [InlineData("a\n  b\n}", 3, 1)] // The brace closes the indented group, then nothing is open.
    [InlineData("+ 1\n}", 2, 1)]
    [InlineData("{ a\n  b }\n}", 3, 1)]
    public void CloseBraceWithoutOpenBrace(string text, int line, int position)
    {// The reader reports it, for the converter and for the parser.
        var expected = $"Line: {line}, Byte Position: {position}, Close brace without a matching open brace.";
        var utf8 = Encoding.UTF8.GetBytes(text);
        Assert.Equal(expected, Assert.Throws<TinyhandException>(() => FromText(utf8)).Message);
        Assert.Equal(expected, Assert.Throws<TinyhandException>(() => FromText(utf8, false)).Message);
        Assert.Equal(expected, Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(utf8)).Message);
        Assert.Equal(expected, Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(utf8, TinyhandParserOptions.ContextualInformation)).Message);
    }

    [Theory]
    [InlineData("a = 1 /x", "Line: 1, Byte Position: 8, Unexpected character \"x\".")]
    [InlineData("a /", "Line: 1, Byte Position: 3, Unexpected character \"/\".")]
    [InlineData("a = )", "Line: 1, Byte Position: 5, Unexpected character \")\".")]
    [InlineData("a /\u65E5", "Line: 1, Byte Position: 4, Unexpected character 0xE6.")] // Not a garbled character.
    [InlineData("a /\t", "Line: 1, Byte Position: 4, Unexpected character 0x09.")]
    [InlineData("a /\n", "Line: 1, Byte Position: 4, Unexpected character 0x0A.")] // The message stays on one line.
    [InlineData("a /\u001F", "Line: 1, Byte Position: 4, Unexpected character 0x1F.")]
    [InlineData("a / b", "Line: 1, Byte Position: 4, Unexpected character \" \".")]
    [InlineData("a /~", "Line: 1, Byte Position: 4, Unexpected character \"~\".")]
    [InlineData("a /\u007F", "Line: 1, Byte Position: 4, Unexpected character 0x7F.")]
    public void UnexpectedCharacterIsReadable(string text, string message)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        Assert.Equal(message, Assert.Throws<TinyhandException>(() => FromText(utf8)).Message);
        Assert.Equal(message, Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(utf8)).Message);
        Assert.Equal(message, Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(utf8, TinyhandParserOptions.ContextualInformation)).Message);
    }

    [Theory]
    [InlineData("a\u00A0=\u20001\u3000b\u200A=\u20022", "82A16101A16202")]
    [InlineData("\u00E9\u3042\u201C\u2100 = \u30001", "81ABC3A9E38182E2809CE2848001")] // Bytes that also begin a white space.
    [InlineData("\u3042\u00A0= 1", "81A3E3818201")]
    [InlineData("\u00B5s = 5", "81A3C2B57305")] // C2 B5 is not a white space; C2 A0 is.
    [InlineData("\u2026x = \u2014, \u00A5 = \u00B0", "82A4E280A678A3E28094A2C2A5A2C2B0")] // Tokens that start with E2 80 or C2, but not with a white space.
    [InlineData("a = 1\u2028b = 2\u2029c = 3", "83A16101A16202A16303")]
    [InlineData("a =\u2028  b = 1", "81A16181A16201")]
    [InlineData("a = /* 1 * / /* */ 2 /**/", "81A16102")]
    [InlineData("a = 1 //\nb = 2 #\nc = 3 //", "83A16101A16202A16303")]
    [InlineData("a = \"\"\"x\"y\"\"z\n\t\\'''\"\"\"", "81A161AC78227922227A0A095C272727")]
    [InlineData("a = '''\"\"\"'''", "81A161A3222222")]
    [InlineData("a = \"it's\", b = 'say \"hi\"'", "82A161A469742773A162A87361792022686922")]
    [InlineData("a = \"0123456789abcdef'\\\"\", b = 'x\\ty'", "82A161B2303132333435363738396162636465662722A162A3780979")]
    [InlineData("a = +5, b = -0, c = 1e2, d = 123456789012345678901", "")] // Too large.
    [InlineData("a = +5, b = -7, c = 1e2, d = 12345678901234567890", "84A16105A162F9A163CB4059000000000000A164CFAB54A98CEB1F0AD2")]
    [InlineData("+999999999999999999, -999999999999999999, 0999999999999999999, +0, -0, 00, -00000000000000000001, +9223372036854775807, -9223372036854775808", "99CF0DE0B6B3A763FFFFD3F21F494C589C0001CF0DE0B6B3A763FFFF000000FFCF7FFFFFFFFFFFFFFFD38000000000000000")] // 18 digits with a sign, 19 digits, zeros.
    [InlineData("nul = true, nulls = false, truE = null, falsy = -1x", "84A36E756CC3A56E756C6C73C2A474727545C0A566616C7379A32D3178")]
    [InlineData("double.Na = double.NaN, double.NaNs = double.NegativeInfinity", "82A9646F75626C652E4E61CBFFF8000000000000AB646F75626C652E4E614E73CBFFF0000000000000")]
    [InlineData("b = b, bb = b\"\", @id = 'b'", "83A162A162A26262C400A3406964A162")]
    public void ValuesAreExact(string text, string binary)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        if (binary.Length == 0)
        {
            Assert.Throws<TinyhandException>(() => FromText(utf8));
            Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(utf8));
            return;
        }

        Assert.Equal(binary, Convert.ToHexString(FromText(utf8)));
        TinyhandTreeConverter.FromElementToBinary(TinyhandParser.Parse(utf8), out var fromTree, TinyhandSerializerOptions.Standard);
        Assert.Equal(binary, Convert.ToHexString(fromTree));

        // Text of any length may follow.
        Assert.Equal(binary, Convert.ToHexString(FromText(Encoding.UTF8.GetBytes(text + "\n// " + new string('-', 40)))));
    }

    [Fact]
    public void StringsOfAnyLengthAreCopied()
    {
        for (var length = 0; length < 70; length++)
        {
            for (var trailing = 0; trailing < 20; trailing++)
            {
                var value = string.Create(length, 0, static (span, _) =>
                {
                    for (var i = 0; i < span.Length; i++)
                    {
                        span[i] = (char)('A' + (i % 50));
                    }
                }).Replace('\\', '-');
                var text = $"k{value} = \"{value}\"{new string(' ', trailing)}";
                var binary = FromText(Encoding.UTF8.GetBytes(text));
                var reader = new TinyhandReader(binary);
                Assert.Equal(1, reader.ReadMapHeader());
                Assert.Equal("k" + value, reader.ReadString());
                Assert.Equal(value, reader.ReadString());
                Assert.True(reader.End);
            }
        }
    }

    [Fact]
    public void DeepGroupsAreLimited()
    {
        const int MaxDepth = 48;
        var braces = new string('{', MaxDepth) + "1" + new string('}', MaxDepth);
        Assert.Equal(string.Concat(Enumerable.Repeat("91", MaxDepth + 1)) + "01", Convert.ToHexString(FromText(Encoding.UTF8.GetBytes(braces))));
        Assert.Throws<TinyhandException>(() => FromText(Encoding.UTF8.GetBytes("{" + braces + "}")));
        Assert.Throws<TinyhandException>(() => TinyhandParser.Parse("{" + braces + "}"));

        // The last close brace is missing, so that the first open brace has no match.
        foreach (var omitTopLevelBracket in new[] { true, false })
        {
            var exception = Assert.Throws<TinyhandException>(() => FromText(Encoding.UTF8.GetBytes(braces[..^1]), omitTopLevelBracket));
            Assert.Equal("Line: 1, Byte Position: 1, Open brace without a matching close brace.", exception.Message);
        }
    }

    private static byte[] FromText(byte[] utf8, bool omitTopLevelBracket = true)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            TinyhandTreeConverter.FromUtf8ToBinary(utf8, ref writer, omitTopLevelBracket);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static int FindEndOfString(ReadOnlySpan<byte> utf8, int position, byte quote, out bool hasEscape)
    {
        hasEscape = false;
        for (; position < utf8.Length; position++)
        {
            if (utf8[position] == quote || utf8[position] < 0x20)
            {
                return position;
            }
            else if (utf8[position] == (byte)'\\')
            {
                hasEscape = true;
                position++;
            }
        }

        return utf8.Length;
    }

    private static int FindEndOfLiteral(ReadOnlySpan<byte> utf8, int position, byte quote)
    {
        for (; position < utf8.Length; position++)
        {
            if (utf8[position] < 0x20 && utf8[position] is < 0x09 or > 0x0D)
            {
                return position;
            }
            else if (utf8.Slice(position).StartsWith([quote, quote, quote]))
            {
                return position;
            }
        }

        return utf8.Length;
    }

    private static int IndexOfLineBreak(ReadOnlySpan<byte> utf8, out int length)
    {
        for (var i = 0; i < utf8.Length; i++)
        {
            length = utf8[i] == 0x0A ? 1 : utf8.Slice(i).StartsWith("\u2028"u8) || utf8.Slice(i).StartsWith("\u2029"u8) ? 3 : 0;
            if (length > 0)
            {
                return i;
            }
        }

        length = 0;
        return -1;
    }
}
