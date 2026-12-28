// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Arc.IO;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// The conversions between binary data and text process 16 or 32 bytes at once, and have their own code for numbers. These tests compare them with simple implementations.
/// </summary>
public class TextVectorTest
{
    private const int MaxLength = 70; // More than two vectors of 32 bytes.

    private static readonly TinyhandComposeOption[] ComposeOptions = [TinyhandComposeOption.Standard, TinyhandComposeOption.Simple, TinyhandComposeOption.Strict];

    [Fact]
    public void Integers()
    {
        var values = new List<long>();
        for (var i = -1100; i <= 1100; i++)
        {
            values.Add(i);
        }

        for (var power = 10L; power < long.MaxValue / 10; power *= 10)
        {
            values.AddRange([power - 1, power, power + 1, 1 - power, -power, -1 - power]);
        }

        for (var i = 0; i < 64; i++)
        {
            values.AddRange([1L << i, (1L << i) - 1, -(1L << i), ~(1L << i)]);
        }

        foreach (var x in values)
        {
            Check(x.ToString(CultureInfo.InvariantCulture), (ref w) => w.Write(x));
            Check(((ulong)x).ToString(CultureInfo.InvariantCulture), (ref w) => w.Write((ulong)x));

            // The formats that are longer than necessary.
            Check(x.ToString(CultureInfo.InvariantCulture), (ref w) =>
            {
                w.WriteRaw([MessagePackCode.Int64]);
                var bytes = new byte[8];
                BinaryPrimitives.WriteInt64BigEndian(bytes, x);
                w.WriteRaw(bytes);
            });
        }

        static void Check(string expected, WriteAction action)
        {
            var binary = Write(action);
            var text = ToText(binary, TinyhandComposeOption.Standard);
            Assert.Equal(expected, text);
            Assert.Equal(ToBinary(Encoding.UTF8.GetBytes(expected), true), ToBinary(Encoding.UTF8.GetBytes(text), false));
        }
    }

    [Fact]
    public void SignedIntegerFormats()
    {
        foreach (var value in new[] { int.MinValue, short.MinValue, sbyte.MinValue, -1, 0, 1, sbyte.MaxValue, short.MaxValue, int.MaxValue })
        {
            var expected = value.ToString(CultureInfo.InvariantCulture);
            var bytes = new byte[5];
            bytes[0] = MessagePackCode.Int32;
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(1), value);
            Assert.Equal(expected, ToText(bytes, TinyhandComposeOption.Standard));

            if (value is >= short.MinValue and <= short.MaxValue)
            {
                bytes[2] = MessagePackCode.Int16;
                Assert.Equal(expected, ToText(bytes[2..], TinyhandComposeOption.Standard));
            }

            if (value is >= sbyte.MinValue and <= sbyte.MaxValue)
            {
                bytes[3] = MessagePackCode.Int8;
                Assert.Equal(expected, ToText(bytes[3..], TinyhandComposeOption.Standard));
            }
        }
    }

    [Fact]
    public void IntegerWidthsAndDigitBlocks()
    {
        for (var bit = 0; bit < 64; bit++)
        {
            var power = 1UL << bit;
            foreach (var x in new[] { power - 1, power, power + 1, ulong.MaxValue - (ulong)bit })
            {
                Check(x.ToString(CultureInfo.InvariantCulture), (ref w) => w.Write(x));
                var signed = unchecked(-(long)x);
                Check(signed.ToString(CultureInfo.InvariantCulture), (ref w) => w.Write(signed));
            }
        }

        Check("-0", (ref w) => w.Write(0));
        for (var length = 1; length <= 20; length++)
        {
            var digits = "12345678901234567890"[..length];
            Check(digits, (ref w) => w.Write(ulong.Parse(digits, CultureInfo.InvariantCulture)));
        }

        static void Check(string text, WriteAction action)
        {
            var expected = Convert.ToHexString(Write(action));
            foreach (var suffix in new[] { string.Empty, "       ", "                ", "\u3000" })
            {// Vary the number of bytes available for the last load.
                Assert.Equal(expected, ToBinary(Encoding.UTF8.GetBytes(text + suffix), false));
            }
        }
    }

    [Fact]
    public void IntegerFallback()
    {
        foreach (var token in new[]
        {
            "-", "--", "-abc", "-12345x", "12345678abc", "1234567890123456x", "-12345678.5",
            "-9223372036854775809", "18446744073709551616", "20000000000000000000",
            "000000000000000000001", "-000000000000000000001", "999999999999999999999",
        })
        {
            foreach (var suffix in new[] { string.Empty, "                " })
            {
                var utf8 = Encoding.UTF8.GetBytes(token + suffix);
                Assert.Equal(ToBinary(utf8, true), ToBinary(utf8, false));
            }
        }
    }

    [Fact]
    public void FloatingPointNumbers()
    {
        var doubles = new List<double>();
        for (var exponent = 1L; exponent < 2047; exponent++)
        {// The powers of two, and the numbers next to them.
            for (var i = -2; i <= 2; i++)
            {
                doubles.Add(BitConverter.Int64BitsToDouble((exponent << 52) + i));
            }
        }

        for (var exponent = -30; exponent <= 30; exponent++)
        {
            foreach (var digits in new[] { "1", "9", "15", "123", "9999999999999999", "12345678901234567" })
            {
                var x = double.Parse($"{digits}e{exponent}", CultureInfo.InvariantCulture);
                doubles.AddRange([x, Math.BitIncrement(x), Math.BitDecrement(x)]);
            }
        }

        var random = new Random(20261229);
        for (var i = 0; i < 100_000; i++)
        {
            doubles.Add(BitConverter.Int64BitsToDouble(random.NextInt64(long.MinValue, long.MaxValue)));
            doubles.Add(random.NextInt64(1L << random.Next(1, 63)) / Math.Pow(10, random.Next(20)));
        }

        Span<byte> expected = stackalloc byte[64];
        foreach (var x in doubles.Where(double.IsFinite))
        {
            foreach (var value in new[] { x, -x })
            {
                Utf8Formatter.TryFormat(value, expected, out var written);
                if (value == 0 && double.IsNegative(value))
                {// "-0" would be read back as the integer 0.
                    written = Encoding.UTF8.GetBytes("-0.0", expected);
                }

                Assert.Equal(Encoding.UTF8.GetString(expected.Slice(0, written)), ToText(Write((ref w) => w.Write(value)), TinyhandComposeOption.Standard));
                CheckNumber(expected.Slice(0, written));
            }

            var single = (float)x;
            if (float.IsFinite(single) && single != 0)
            {
                Utf8Formatter.TryFormat(single, expected, out var written);
                Assert.Equal(Encoding.UTF8.GetString(expected.Slice(0, written)), ToText(Write((ref w) => w.Write(single)), TinyhandComposeOption.Standard));
            }
        }
    }

    [Fact]
    public void FloatingPointText()
    {
        string[] texts =
        [
            "0.0", "-0.0", "0.5", "+0.5", "00.5", "1.0", "1e0", "1E5", "1e+05", "1e-5", "1.50", "123456789012345678.5", "1234567890123456789.5", "0.12345678901234567890123",
            "9007199254740993.0", "9007199254740992.9", "9007199254740993.1", "9007199254740995.0", "4503599627370497.5", "4503599627370496.5", "18014398509481986.0", "18014398509481990.0", // Exactly between two numbers, or next to it.
            "1e22", "1e23", "9007199254740993e0", "9007199254740993e5", "9007199254740993e-5", "1e27", "1e28", "1e-27", "1e-28", "1e308", "1e309", "1e-400", "2.2250738585072014E-308", "4.9E-324",
            "0.000001", "0e5", "0.0e-20", "1.7976931348623157E+308", "9999999999999999999e-19", "0.9999999999999999999", "9.999999999999999999",
        ];

        foreach (var x in texts)
        {
            CheckNumber(Encoding.UTF8.GetBytes(x));
            CheckNumber(Encoding.UTF8.GetBytes("-" + x.TrimStart('+', '-')));
        }

        var random = new Random(1);
        for (var i = 0; i < 100_000; i++)
        {
            var digits = random.NextInt64(1L << random.Next(1, 63)).ToString(CultureInfo.InvariantCulture);
            var text = digits.Insert(random.Next(1, digits.Length + 1), ".") + "0";
            CheckNumber(Encoding.UTF8.GetBytes(random.Next(2) == 0 ? text : $"{text}e{random.Next(-35, 35)}"));
        }
    }

    [Fact]
    public void FloatingPointTextThatIsNotANumber()
    {// The specialized lexer and the reader treat such text in the same way.
        foreach (var x in new[] { "1.", ".5", "1.e5", "1e", "1e+", "1e-", "1.5.5", "1.5x", "1e5x", "1e5.5", "-", "+", "-.5", "--1.5", "1_0.5", "1.5e1000", "1.5e-1000", "0x1.5" })
        {
            foreach (var text in new[] { x, x + " ", "a=" + x + ", b=1", "{" + x + "}" })
            {
                var utf8 = Encoding.UTF8.GetBytes(text);
                Assert.Equal(ToBinary(utf8, true), ToBinary(utf8, false));
            }
        }
    }

    [Fact]
    public void EscapesAtEveryPosition()
    {
        foreach (var special in new[] { "\"", "\\", "\n", "\r", "\t", "\b", "\f", "\0", "\u001F", " ", "'", "\u007F", "é", "日", "😀" })
        {
            for (var length = 0; length <= MaxLength; length++)
            {
                var text = new string('a', length);
                foreach (var position in new[] { 0, 1, length / 2, length - 1, length }.Where(x => x >= 0 && x <= length))
                {
                    CheckString(text.Insert(position, special));
                    CheckString(text.Insert(position, special + special));
                }

                CheckString(special + text + special);
            }
        }

        static void CheckString(string value)
        {
            var expected = Quote(value);
            foreach (var compose in ComposeOptions)
            {
                // The string is followed by nothing, or by another value.
                Assert.Equal(expected, ToText(Write((ref w) => w.Write(value)), compose));
                var binary = Write((ref w) =>
                {
                    w.WriteArrayHeader(3);
                    w.Write(1);
                    w.Write(value);
                    w.Write("end of the text");
                });

                var text = ToText(binary, compose, true);
                Assert.Equal($"1, {expected}, \"end of the text\"", text);
                Assert.Equal(Convert.ToHexString(binary), ToBinary(Encoding.UTF8.GetBytes(text), false));
            }
        }
    }

    [Fact]
    public void EscapeSequencesInText()
    {
        foreach (var (sequence, value) in new[] { ("\\n", "\n"), ("\\\\", "\\"), ("\\\"", "\""), ("\\/", "/"), ("\\u0041", "A"), ("\\u3042", "あ"), ("\\uD83D\\uDE00", "😀") })
        {
            for (var before = 0; before <= MaxLength; before++)
            {
                foreach (var after in new[] { 0, 1, 15, 16, 17, 31, 32, 33 })
                {
                    var utf8 = Encoding.UTF8.GetBytes($"\"{new string('b', before)}{sequence}{new string('c', after)}\"");
                    var expected = new string('b', before) + value + new string('c', after);
                    Assert.Equal(Convert.ToHexString(Write((ref w) => w.Write(expected))), ToBinary(utf8, false));
                    Assert.Equal(ToBinary(utf8, true), ToBinary(utf8, false));
                }
            }
        }

        foreach (var x in new[] { "\\", "\\u", "\\u12", "\\u123x", "\\uD83D", "\\uD83Dabcdef", "\\uD83D\\u0041", "\\uDE00", "\u0001", "\n" })
        {// Not valid.
            foreach (var before in new[] { 0, 1, 14, 15, 16, 30, 31, 32, 33 })
            {
                foreach (var text in new[] { $"\"{new string('b', before)}{x}\"", $"\"{new string('b', before)}{x}" })
                {
                    var utf8 = Encoding.UTF8.GetBytes(text);
                    var result = ToBinary(utf8, false);
                    Assert.Equal(ToBinary(utf8, true), result);
                    Assert.StartsWith(nameof(TinyhandException), result);
                }
            }
        }
    }

    [Fact]
    public void Identifiers()
    {
        // Every byte at every position of a key.
        for (var length = 1; length <= 40; length++)
        {
            for (var position = 0; position < length; position++)
            {
                for (var c = '\0'; c < 0x80; c++)
                {
                    if (position != 0 && position != length - 1 && (c + position) % 5 != 0)
                    {// Fewer combinations.
                        continue;
                    }

                    CheckKey(new string('x', position) + c + new string('x', length - position - 1));
                }
            }

            foreach (var c in new[] { "\u0085", "\u00A0", "\u00A1", "\u00B5", "\u2000", "\u200A", "\u200B", "\u2028", "\u2029", "\u2026", "\u3000", "\u3001", "あ", "\uFEFF", "😀" })
            {// White space, and characters with the same first bytes.
                CheckKey(new string('x', length) + c);
                CheckKey(c + new string('x', length));
                CheckKey(new string('x', length) + c + "x");
            }
        }

        foreach (var word in new[] { "null", "true", "false", "bool", "i32", "i64", "u32", "u64", "single", "double", "string", "key", "array", "map", "required", "optional", "double.NaN", "double.PositiveInfinity", "double.NegativeInfinity", "double.", "double.x", string.Empty })
        {
            CheckKey(word);
            CheckKey(word + "x");
            CheckKey("x" + word);
            CheckKey(word.ToUpperInvariant());
        }

        static void CheckKey(string key)
        {
            var binary = Write((ref w) =>
            {
                w.WriteMapHeader(2);
                w.Write(key);
                w.Write(1);
                w.Write("another key");
                w.Write(key);
            });

            // A key can be written without quotation marks if the reader reads it as a string.
            var utf8 = Encoding.UTF8.GetBytes(key);
            var text = ToText(binary, TinyhandComposeOption.Strict, true);
            Assert.Equal(Convert.ToHexString(binary), ToBinary(Encoding.UTF8.GetBytes(text), false));
            Assert.Equal(Convert.ToHexString(binary), ToBinary(Encoding.UTF8.GetBytes(text), true));
            Assert.Equal($"{(IsIdentifier(utf8) ? key : Quote(key))}=1, \"another key\"={Quote(key)}", text);
            Assert.Equal($"{(IsIdentifier(utf8) ? key : Quote(key))}=1\n\"another key\"={Quote(key)}", ToText(binary, TinyhandComposeOption.Standard, true));
            Assert.Equal($"{Quote(key)}=1, \"another key\"={Quote(key)}", ToText(binary, TinyhandComposeOption.Simple, true));
        }

        static bool IsIdentifier(byte[] utf8)
        {
            string[] reserved = ["null", "true", "false", "bool", "i32", "i64", "u32", "u64", "single", "double", "string", "key", "array", "map", "required", "optional"];
            var text = Encoding.UTF8.GetString(utf8);
            return text.Length > 0 && text[0] >= ' ' && !"0123456789+-&@\uFEFF".Contains(text[0]) && !text.StartsWith("double.", StringComparison.Ordinal) && !reserved.Contains(text) &&
                text.IndexOfAny([.. "\t\n\v\f\r \"#'(),/;={}\u00A0\u2028\u2029\u3000", .. Enumerable.Range(0x2000, 11).Select(x => (char)x)]) < 0;
        }
    }

    [Fact]
    public void TokensAtTheEndOfTheText()
    {// The bytes behind the text must not be used, even if they would complete or continue the last token.
        foreach (var token in new[] { "\"{0}\"", "'{0}'", "\"{0}\\n\"", "\"\"\"{0}\"\"\"", "{0}", "{0}=1", "a={0}", "true", "null", "false", "nul", "12", "1.25", "-1", "\"{0}", "b\"AQID\"", "@x{0}", "&i32 {0}x", "x // {0}", "\"\"" })
        {
            for (var length = 0; length <= MaxLength; length++)
            {
                foreach (var before in new[] { string.Empty, "1, ", "abc=1\n", "{0}=" })
                {
                    var utf8 = Encoding.UTF8.GetBytes((before + token).Replace("{0}", new string('z', length)));
                    var expected = ToBinary(utf8, true);
                    foreach (var behind in new[] { "\"\"\"\"\"\"", "zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz", "}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}", "\\\\\\\\" })
                    {
                        byte[] longer = [.. utf8, .. Encoding.UTF8.GetBytes(behind)];
                        Assert.Equal(expected, ToBinary(longer.AsSpan(0, utf8.Length), false));
                    }
                }
            }
        }
    }

    [Fact]
    public void Indentation()
    {
        for (var depth = 1; depth <= 40; depth++)
        {
            var binary = Write((ref w) =>
            {
                for (var i = 0; i < depth; i++)
                {
                    w.WriteMapHeader(3);
                    w.Write("a");
                    w.Write(i);
                    w.Write("bcd");
                    w.Write("e");
                    w.Write("next");
                }

                w.Write(true);
            });

            var sb = new StringBuilder();
            for (var i = 0; i < depth; i++)
            {
                var indent = new string(' ', i * 2);
                sb.Append($"{indent}a={i}\n{indent}bcd=\"e\"\n{indent}next=");
                sb.Append(i == depth - 1 ? "true" : "\n");
            }

            var text = ToText(binary, TinyhandComposeOption.Standard, true);
            Assert.Equal(sb.ToString(), text.TrimEnd('\n'));
            Assert.Equal(Convert.ToHexString(binary), ToBinary(Encoding.UTF8.GetBytes(text), false));
        }
    }

    [Fact]
    public void SmallSegments()
    {// Copies of 16 or 32 bytes must not write behind the memory of the buffer writer.
        var random = new Random(3);
        for (var i = 0; i < 300; i++)
        {
            var binary = Write((ref w) =>
            {
                var count = random.Next(1, 40);
                w.WriteMapHeader(count);
                for (var n = 0; n < count; n++)
                {
                    w.Write(new string((char)('a' + (n % 26)), random.Next(0, 40)));
                    switch (random.Next(8))
                    {
                        case 0: w.Write(random.Next()); break;
                        case 1: w.Write(random.NextDouble()); break;
                        case 2: w.Write(random.NextSingle()); break;
                        case 3: w.Write(random.Next(2) == 0); break;
                        case 4: w.WriteNil(); break;
                        case 5: w.Write(new string('"', random.Next(80))); break;
                        case 6: w.Write(new byte[random.Next(100)]); break;
                        default: w.Write(new string('s', random.Next(400))); break;
                    }
                }
            });

            foreach (var compose in ComposeOptions)
            {
                var guarded = new GuardedBufferWriter();
                var writer = new TinyhandRawWriter(guarded);
                TinyhandTreeConverter.ConvertAllToUtf8(binary, ref writer, compose, (i & 1) == 0);
                writer.Flush();
                writer.Dispose();
                Assert.Equal(ToText(binary, compose, (i & 1) == 0), guarded.GetText());
            }
        }
    }

    [Fact]
    public void ShortAndLongStringsAreDeserialized()
    {
        foreach (var length in new[] { 0, 1, 7, 8, 15, 16, 31, 32, 33, 253, 254, 255, 256, 257, 1000, 350_000 })
        {// The quotation marks are a part of the text. Short text is converted on the stack.
            foreach (var suffix in new[] { string.Empty, "é", "日本", "😀" })
            {
                var value = new string('a', length) + suffix;
                Assert.Equal(value, TinyhandSerializer.DeserializeFromString<string>($"\"{value}\""));
                Assert.Equal(value, TinyhandSerializer.DeserializeFromString<string>(TinyhandSerializer.SerializeToString(value)));
            }

            Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<string>($"\"{new string('a', length)}\uD800\""));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<string>($"\"{new string('a', length)}"));
        }
    }

    private delegate void WriteAction(ref TinyhandWriter writer);

    private static byte[] Write(WriteAction action)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            action(ref writer);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static string ToText(byte[] binary, TinyhandComposeOption compose, bool omitTopLevelBracket = false)
    {
        var writer = TinyhandRawWriter.CreateFromBytePool();
        try
        {
            TinyhandTreeConverter.ConvertAllToUtf8(binary, ref writer, compose, omitTopLevelBracket);
            return Encoding.UTF8.GetString(writer.FlushAndGetArray());
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static string ToBinary(ReadOnlySpan<byte> utf8, bool withReader)
    {
        var omitTopLevelBracket = utf8.IndexOfAny("=,"u8) >= 0;
        var buffer = TinyhandTreeConverter.BinaryBuffer.Acquire();
        try
        {
            if (withReader)
            {
                TinyhandTreeConverter.FromUtf8ToBinaryWithReader(utf8, omitTopLevelBracket, ref buffer, null);
            }
            else
            {
                TinyhandTreeConverter.FromUtf8ToBinary(utf8, omitTopLevelBracket, ref buffer);
            }

            return Convert.ToHexString(buffer.Span);
        }
        catch (Exception ex)
        {
            return ex.GetType().Name + ": " + ex.Message;
        }
        finally
        {
            buffer.Release();
        }
    }

    private static void CheckNumber(ReadOnlySpan<byte> utf8)
    {// Text with a period or an exponent is a floating-point number.
        if (utf8.IndexOfAny(".eE"u8) < 0)
        {
            return;
        }

        var binary = ToBinary(utf8, false);
        Assert.True(Utf8Parser.TryParse(utf8, out double expected, out var consumed) && consumed == utf8.Length);
        Assert.Equal($"CB{BitConverter.DoubleToInt64Bits(expected):X16}", binary);
    }

    private static string Quote(string value)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in value)
        {
            sb.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\b' => "\\b",
                '\f' => "\\f",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                < ' ' => $"\\u{(int)c:x4}",
                _ => c.ToString(),
            });
        }

        return sb.Append('"').ToString();
    }

    /// <summary>
    /// Returns memory of exactly the requested size, and checks the bytes behind it.
    /// </summary>
    private sealed class GuardedBufferWriter : IBufferWriter<byte>
    {
        private const int GuardLength = 64;
        private const byte GuardByte = 0xA5;
        private readonly List<byte> written = new();
        private byte[] segment = [];

        public void Advance(int count)
        {
            Assert.InRange(count, 0, this.segment.Length - GuardLength);
            Assert.Equal(-1, this.segment.AsSpan(this.segment.Length - GuardLength).IndexOfAnyExcept(GuardByte));
            this.written.AddRange(this.segment.AsSpan(0, count));
            this.segment = new byte[GuardLength];
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            var length = Math.Max(sizeHint, 1);
            this.segment = new byte[length + GuardLength];
            this.segment.AsSpan(length).Fill(GuardByte);
            return this.segment.AsMemory(0, length);
        }

        public Span<byte> GetSpan(int sizeHint = 0) => this.GetMemory(sizeHint).Span;

        public string GetText() => Encoding.UTF8.GetString(this.written.ToArray());
    }
}
