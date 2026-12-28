// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Tinyhand;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Strings of 64 bytes or more are unescaped by a method of their own. Its results are compared with a simple decoder.
/// </summary>
public class UnescapeLongStringTest
{
    [Fact]
    public void LongStringsAreUnescapedLikeShortOnes()
    {
        // Strings of 64 bytes or more copy a run of ordinary bytes at once after its first 32 bytes.
        const int ValidSequences = 18;
        string[] sequences =
        [
            "\\n", "\\t", "\\r", "\\b", "\\f", "\\\"", "\\\\", "\\q", "\\\u3042", "\\u0041", "\\u00e9", "\\u3042", "\\uFFFF", "\\uD83D\\uDE00", // Escape sequences.
            "\t", "\u0001", "\u001F", "\\", // Control characters, and a backslash that is the last byte or precedes an ordinary character.
            "\\u", "\\u12", "\\u00G1", "\\u+123", "\\uD83D", "\\uDE00", "\\uD83D\\u0041", "\\uD83D\\uDE0", // Invalid, unless the text that follows completes them.
        ];

        foreach (var filler in new[] { "a", "\u3042" })
        {
            foreach (var prefix in new[] { 0, 1, 30, 31, 32, 33, 34, 63, 64, 65, 95, 96, 97, 128, 200 })
            {
                foreach (var suffix in new[] { 0, 1, 5, 6, 11, 12, 31, 32, 33, 70 })
                {
                    foreach (var sequence in sequences)
                    {
                        var text = Repeat(filler, prefix) + sequence + Repeat(filler, suffix);
                        Check(text);
                        Check(text + sequence);
                        Check(sequence + text + sequence + text);
                    }
                }
            }
        }

        // Every byte after a long run, as it is and escaped: only control characters and the backslash end a run.
        byte[] run = [.. Enumerable.Repeat((byte)'a', 40)];
        for (var b = 0; b < 256; b++)
        {
            CheckBytes([.. run, (byte)b, .. run]);
            CheckBytes([.. run, (byte)'\\', (byte)b, .. run]);
        }

        // Pseudo-random text.
        var random = new Random(1);
        var builder = new StringBuilder();
        for (var n = 0; n < 5_000; n++)
        {
            builder.Clear();
            var length = random.Next(0, 300);
            var maximumRun = random.Next(3) switch { 0 => 8, 1 => 40, _ => 120 };
            var count = n % 4 == 0 ? sequences.Length : ValidSequences; // Mostly valid text.
            while (builder.Length < length)
            {
                builder.Append(random.Next(2) == 0 ? 'x' : '\u3042', random.Next(maximumRun));
                builder.Append(sequences[random.Next(count)]);
            }

            Check(builder.ToString());
        }

        // The text converter and the parser use the same code.
        var escaped = new string('a', 100) + "\\n" + new string('\u3042', 40) + "\\\"\\uD83D\\uDE00" + new string('b', 300) + "\\\\";
        var expected = new string('a', 100) + "\n" + new string('\u3042', 40) + "\"\U0001F600" + new string('b', 300) + "\\";
        Assert.Equal(expected, Unescape(escaped));
        Assert.Equal(expected, TinyhandSerializer.DeserializeFromString<string>($"\"{escaped}\""));
        Assert.Equal(expected, ParseString($"\"{escaped}\""));
        Assert.Equal(expected, TinyhandSerializer.DeserializeFromString<string>(TinyhandSerializer.SerializeToString(expected)));
        var invalid = "\"" + new string('a', 100) + "\\uD83D" + new string('b', 20) + "\"";
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<string>(invalid));
        Assert.Throws<TinyhandException>(() => ParseString(invalid));

        static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

        static void Check(string text) => CheckBytes(Encoding.UTF8.GetBytes(text));

        static void CheckBytes(byte[] source)
        {
            var reference = UnescapeSimply(source);
            if (reference is null)
            {
                Assert.Throws<TinyhandException>(() => { TinyhandHelper.GetUnescapedSpan(source); });
            }
            else if (!TinyhandHelper.GetUnescapedSpan(source).SequenceEqual(reference))
            {
                Assert.Fail(Convert.ToHexString(source));
            }
        }
    }

    /// <summary>
    /// A simple decoder of escape sequences. Returns null if a \u sequence is not valid.
    /// </summary>
    private static byte[]? UnescapeSimply(ReadOnlySpan<byte> source)
    {
        var result = new List<byte>();
        Span<byte> utf8 = stackalloc byte[4];
        for (var i = 0; i < source.Length; i++)
        {
            var b = source[i];
            if (b < 0x20)
            {// White space is kept, and other control characters are removed.
                if (b is >= 0x09 and <= 0x0D)
                {
                    result.Add(b);
                }
            }
            else if (b != (byte)'\\')
            {
                result.Add(b);
            }
            else if (++i < source.Length)
            {// A backslash at the end is ignored.
                switch (source[i])
                {
                    case (byte)'b': result.Add(0x08); break;
                    case (byte)'f': result.Add(0x0C); break;
                    case (byte)'n': result.Add(0x0A); break;
                    case (byte)'r': result.Add(0x0D); break;
                    case (byte)'t': result.Add(0x09); break;
                    case (byte)'u':
                        if (!TryReadHex(source, i + 1, out var scalar) || scalar is >= 0xDC00 and <= 0xDFFF)
                        {
                            return null;
                        }

                        i += 4;
                        if (scalar is >= 0xD800 and <= 0xDBFF)
                        {
                            if (i + 2 >= source.Length || source[i + 1] != (byte)'\\' || source[i + 2] != (byte)'u' ||
                                !TryReadHex(source, i + 3, out var low) || low is < 0xDC00 or > 0xDFFF)
                            {
                                return null;
                            }

                            scalar = 0x10000 + ((scalar - 0xD800) << 10) + (low - 0xDC00);
                            i += 6;
                        }

                        new Rune(scalar).TryEncodeToUtf8(utf8, out var length);
                        result.AddRange(utf8.Slice(0, length));
                        break;
                    default: result.Add(source[i]); break;
                }
            }
        }

        return result.ToArray();

        static bool TryReadHex(ReadOnlySpan<byte> source, int start, out int value)
        {
            value = 0;
            if (start + 4 > source.Length)
            {
                return false;
            }

            for (var i = start; i < start + 4; i++)
            {
                if (!char.IsAsciiHexDigit((char)source[i]))
                {
                    return false;
                }

                value = (value << 4) | Convert.ToInt32(((char)source[i]).ToString(), 16);
            }

            return true;
        }
    }

    private static string Unescape(string text) => Encoding.UTF8.GetString(TinyhandHelper.GetUnescapedSpan(Encoding.UTF8.GetBytes(text)));

    private static string ParseString(string text) => ((Tinyhand.Tree.StringValue)Assert.Single(((Tinyhand.Tree.Group)TinyhandParser.Parse($"{{ {text} }}")).ElementList)).Utf16;
}
