// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

public class Utf8ToBinaryTest
{
    private static readonly string[] Texts =
    [
        "{a = 1, b = \"x\"}",
        "a = 1\nb = 2\nc = {d = 3}",
        "{\n  a = 1 // comment\n  b = 2 /* multi\nline */\n  c = 3 # hash\n}",
        "{1, 2, 3}",
        "1, 2, 3",
        "{}",
        "",
        "   \n\n  ",
        "{{}}",
        "{{{1}}}",
        "{{1, 2}, {3}, {}}",
        "a = {b = {c = {d = 1}}}",
        "+ 1\n+ 2\n+ 3",
        "a = \n+ 1\n+ 2",
        "x = 1\n  y = 2\n    z = 3\nw = 4",
        "obj\n  a = 1\n  b = 2\nobj2\n  c = 3",
        "null, true, false, 1, -1, 1.5, 1e5, -2.5e-3, 18446744073709551615, -9223372036854775808, 9223372036854775807, 1234567890123456789, 12345678901234567890",
        "+999999999999999999, -999999999999999999, 0999999999999999999, +0, -0, 00, -00000000000000000001, +9223372036854775807, -9223372036854775808", // The limits of the fast path for integers.
        "\"esc\\\"aped\\n\\t\\\\\\u0041\", 'single', \"\"\"triple\nquoted\"\"\", \"\", \"\"\"\"\"\"",
        "b\"AQID\", b'BAUG', b\"\"",
        "@special = 1, &i32 x = 2, &required z = 4",
        "@special = 1, &i32 x = 2, &key(1) y = 3",
        "ident, ident2 = 3; a; b",
        "double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.X",
        "{a = {}, b = {{}}, c = {{}, {}}}",
        "{a = 1}\n{b = 2}",
        "\uFEFF{bom = 1}",
        "{a\u00A0=\u30001}",
        "{a = 1,\u2028b = 2}",
        "{a = 1,\u2029b = 2}",
        "{a = 1, b\u2000=\u200A2}",
        "\u00B5s = 5", // C2 B5: the first byte of U+00A0, but not a white space.
        "\u00A3 = 1, a\u00A9 = \u00B0",
        "\u00A5 = \u00A5100",
        "\u2026x = 1", // E2 80 A6: the first two bytes of U+2000, but not a white space.
        "\u2018q\u2019 = \u2014",
        "  \u2014 = 1",
        "a\u00A0\u00A5\u3000\u3001\u2026 b",
        "{ a = { b = 1 } c = 2 }",
        "123abc",
        "1.2.3",
        "+",
        "-",
        "+-1",
        "{a = 1",
        "a = 1}",
        "{\"unterminated",
        "{\"\"\"unterminated",
        "{'unterminated",
        "{a = b\"!!!\"}",
        "{a = b\"unterminated",
        "\"control\u0001char\"",
        "\"\"\"control\u0001char\"\"\"",
        "a\n  = 1",
        "{\r\n  a = 1\r\n  b = {\r\n    c = 2\r\n  }\r\n}\r\n",
        "a = 1\n\n\n  b = 2",
        "x\n  + 1\n  + 2\ny\n  + 3",
        "a = 1 /x",
        "a = 1 /",
        "a = 1 #",
        "a = 1 // comment",
        "a = 1 /* comment",
        "/* a\nb */ c = 1",
        "a = 1 /*/ b = 2 */ c = 3",
        "a = \"\"\"x\ny\"\"\" b\nc = )",
        "a = \"\"\"x\u2028y\"\"\"\n  )",
        "'it\\'s' \"a\\qb\"",
        "// a\n  b = 1",
        "&",
        "&unknown",
        "@",
        "@1abc",
        "@a1",
        "(",
        "a(",
        "a = ) b",
        "'",
        "\"",
        "b\"",
        "b'A",
        "\u0001abc",
        "1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18",
        "a=1 b=2 c=3 d=4 e=5 f=6 g=7 h=8 i=9 j=10 k=11 l=12 m=13 n=14 o=15 p=16 q=17",
        "{a=1, b=2, c=3, d=4, e=5, f=6, g=7, h=8, i=9, j=10, k=11, l=12, m=13, n=14, o=15, p=16, q=17}",
        "a\n  b\n    c\n      d\n  e",
        "a\n    b",
        "a\n  b\n c",
        "a\n   b",
        "a = 1, b",
        "a = 1, b 2",
        "a b = 1",
        "a = , b = 1",
        "a =\nb = 1",
        "a = b = 1",
        "a == 1",
        "= 1",
        "a =",
        "a = {b = 1, 2}\nc = )",
        "a = {b =\n    1",
        "{\n  a =\n    b = {\n      c =\n        1",
        "{1}, {2",
        "{a = 1}, b = 2",
    ];

    private static readonly string[] Words = ["abc", "a b", "null", "true", "12", "", "x\"y", "日本", "a=b", "{c}", "&i32", "@id", "b\"aa\"", "-1.5", "e", "1e5", "tab\t", "lf\n", "//c", "#h", "a,b", "'q'"];

    [Fact]
    public void HandWritten()
    {
        foreach (var text in Texts)
        {
            Compare(Encoding.UTF8.GetBytes(text));
        }
    }

    [Fact]
    public void TruncatedMultiByteWhiteSpace()
    {// The first bytes of a multi-byte white space at the end of the text are a part of an identifier.
        Test([0x61, 0x20, 0xC2], [0xA0], "92A161A1C2");
        Test([0xC2], [0xA0], "91A1C2");
        Test([0xE2], [0x80, 0x80], "91A1E2");
        Test([0xE2, 0x80], [0x80], "91A2E280");
        Test([0xE2, 0x80], [0xA8], "91A2E280");
        Test([0xE3, 0x80], [0x80], "91A2E380");
        Test([0x78, 0x3D, 0xE3, 0x80], [0x80], "81A178A2E380");

        static void Test(byte[] utf8, byte[] rest, string binary)
        {
            Compare(utf8);
            Assert.Equal(binary, Run(utf8, true, false));

            // The bytes after the text would complete the white space. They are not a part of the text.
            byte[] longer = [.. utf8, .. rest];
            var buffer = TinyhandTreeConverter.BinaryBuffer.Acquire();
            try
            {
                TinyhandTreeConverter.FromUtf8ToBinary(longer.AsSpan(0, utf8.Length), true, ref buffer);
                Assert.Equal(binary, Convert.ToHexString(buffer.Span));
            }
            finally
            {
                buffer.Release();
            }
        }
    }

    [Fact]
    public void LargeStrings()
    {
        foreach (var length in new[] { 31, 32, 255, 256, 65535, 65536 })
        {
            var s = new string('a', length);
            Compare(Encoding.UTF8.GetBytes($"{{a = \"{s}\", b = \"\\t{s}\", c = \"\"\"{s}\"\"\", d = b\"{Arc.Crypto.FastBase64Url.EncodeToString(new byte[length])}\"}}"));
        }

        // A string with escapes that drops to a smaller header (32 escaped bytes -> 16 bytes).
        Compare(Encoding.UTF8.GetBytes("\"" + string.Concat(System.Linq.Enumerable.Repeat("\\n", 16)) + "\""));
    }

    [Fact]
    public void RandomTrees()
    {
        foreach (var option in new[] { TinyhandSerializerOptions.ConvertToString, TinyhandSerializerOptions.ConvertToSimpleString, TinyhandSerializerOptions.ConvertToStrictString })
        {
            for (var seed = 0; seed < 300; seed++)
            {
                var r = new Random(seed);
                var w = new TinyhandWriter(new byte[256]);
                var n = r.Next(1, 4);
                if (r.Next(2) == 0)
                {
                    w.WriteArrayHeader(n);
                    for (var i = 0; i < n; i++)
                    {
                        GenerateTree(ref w, r, 1, false);
                    }
                }
                else
                {
                    w.WriteMapHeader(n);
                    for (var i = 0; i < n; i++)
                    {
                        GenerateTree(ref w, r, 1, true);
                        GenerateTree(ref w, r, 1, false);
                    }
                }

                var binary = w.FlushAndGetArray();
                w.Dispose();

                foreach (var omit in new[] { false, true })
                {
                    var rawWriter = new Arc.IO.TinyhandRawWriter(new byte[256]);
                    TinyhandTreeConverter.FromBinaryToUtf8(binary, ref rawWriter, option, omit);
                    var utf8 = rawWriter.FlushAndGetArray();
                    rawWriter.Dispose();
                    Compare(utf8);
                }
            }
        }
    }

    [Fact]
    public void RandomItems()
    {// The text is valid if all braces match, and if a group with equals signs consists of "key = value" only.
        var random = new Random(20261224);
        string[] tokens = ["a", "1", "\"b\"", "null", "=", "=", "{", "}", "&i32", "{}"];
        var count = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var items = new List<string>();
            AddItems(items, 0);
            for (var n = random.Next(3); n > 0; n--)
            {// Mistakes
                var index = random.Next(items.Count + 1);
                if (random.Next(2) == 0 && index < items.Count)
                {
                    items.RemoveAt(index);
                }
                else
                {
                    items.Insert(index, tokens[random.Next(tokens.Length)]);
                }
            }

            var utf8 = Encoding.UTF8.GetBytes(string.Join(' ', items));
            Compare(utf8);
            var result = Run(utf8, true, false);
            if (IsValid(items))
            {
                count++;
                TinyhandTreeConverter.FromElementToBinary(TinyhandParser.ParseRoot(utf8), out var binary, TinyhandSerializerOptions.Standard);
                Assert.Equal(Convert.ToHexString(binary), result);
            }
            else
            {
                Assert.StartsWith("TinyhandException: Line: 1, Byte Position: ", result);
            }
        }

        Assert.InRange(count, 5_000, 15_000);

        void AddItems(List<string> items, int depth)
        {
            var isMap = random.Next(2) == 0;
            for (var n = random.Next(4); n > 0; n--)
            {
                AddItem(items, depth);
                if (isMap)
                {
                    items.Add("=");
                    AddItem(items, depth);
                }
            }
        }

        void AddItem(List<string> items, int depth)
        {
            if (depth == 3 || random.Next(3) > 0)
            {
                items.Add(tokens[random.Next(4)]);
                return;
            }

            items.Add("{");
            AddItems(items, depth + 1);
            items.Add("}");
        }

        static bool IsValid(List<string> items)
        {
            var groups = new Stack<string>();
            var group = string.Empty; // The items (i) and the equals signs of the innermost group.
            foreach (var x in items)
            {
                if (x == "{")
                {
                    groups.Push(group);
                    group = string.Empty;
                }
                else if (x == "}")
                {
                    if (groups.Count == 0 || !IsRegular(group))
                    {
                        return false;
                    }

                    group = groups.Pop() + "i";
                }
                else if (x != "&i32")
                {
                    group += x == "=" ? "=" : "i";
                }
            }

            return groups.Count == 0 && IsRegular(group);
        }

        static bool IsRegular(string group)
            => !group.Contains('=') || group.Replace("i=i", string.Empty).Length == 0;
    }

    private static void GenerateTree(ref TinyhandWriter w, Random r, int depth, bool key)
    {
        int k = key ? 5 : r.Next(depth >= 5 ? 6 : 10);
        switch (k)
        {
            case 0: w.Write(r.Next(-1000, 1000)); break;
            case 1: w.Write(r.NextDouble() * 100); break;
            case 2: w.Write(r.Next(2) == 0); break;
            case 3: w.WriteNil(); break;
            case 4: w.Write((ulong)r.NextInt64()); break;
            case 5: w.WriteString(Encoding.UTF8.GetBytes(Words[r.Next(Words.Length)])); break;
            case 6:
            case 8:
                {
                    var n = r.Next(0, 20);
                    w.WriteArrayHeader(n);
                    for (var i = 0; i < n; i++)
                    {
                        GenerateTree(ref w, r, depth + 1, false);
                    }

                    break;
                }

            case 7:
            case 9:
                {
                    var n = r.Next(0, 4);
                    w.WriteMapHeader(n);
                    for (var i = 0; i < n; i++)
                    {
                        GenerateTree(ref w, r, depth + 1, true);
                        GenerateTree(ref w, r, depth + 1, false);
                    }

                    break;
                }
        }
    }

    private static void Compare(byte[] utf8)
    {
        foreach (var omit in new[] { false, true })
        {
            var fast = Run(utf8, omit, false);
            var reader = Run(utf8, omit, true);
            Assert.Equal(reader, fast);
        }
    }

    private static string Run(byte[] utf8, bool omit, bool withReader)
    {
        var buffer = TinyhandTreeConverter.BinaryBuffer.Acquire();
        try
        {
            if (withReader)
            {
                TinyhandTreeConverter.FromUtf8ToBinaryWithReader(utf8, omit, ref buffer, null);
            }
            else
            {
                TinyhandTreeConverter.FromUtf8ToBinary(utf8, omit, ref buffer);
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
}
