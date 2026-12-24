// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Arc.IO;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Tree;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Boundaries of the conversion between binary data and text: headers, truncated data, nesting, and positions.
/// </summary>
public class TextBoundaryTest
{
    private delegate void GroupAction(ref TinyhandRawWriter writer, ref TinyhandGroupWriter group);

    [Theory]
    [InlineData(TinyhandComposeOption.Standard, true)]
    [InlineData(TinyhandComposeOption.UseContextualInformation, true)]
    [InlineData(TinyhandComposeOption.Simple, false)]
    [InlineData(TinyhandComposeOption.Strict, false)]
    public void GroupDelimitersAreWritten(TinyhandComposeOption option, bool indent)
    {
        Check(indent ? "\n  1\n" : "{1}", static (ref w, ref g) =>
        {
            g.ProcessStartGroup(ref w);
            g.Flush(ref w);
            w.WriteUInt8((byte)'1');
            g.ProcessEndGroup(ref w);
            g.Flush(ref w);
            Assert.Equal(0, g.IndentLevel);
        });

        // Several groups start at once, and end at once.
        Check(indent ? "\n  + 1\n+ 2\n" : "{{1}}{2}", static (ref w, ref g) =>
        {
            g.ProcessStartGroup(ref w);
            g.ProcessStartGroup(ref w);
            g.Flush(ref w);
            Assert.Equal(g.IsIndentEnabled ? 2 : 0, g.IndentLevel);
            w.WriteUInt8((byte)'1');
            g.ProcessEndGroup(ref w);
            g.ProcessEndGroup(ref w);
            g.ProcessStartGroup(ref w);
            g.Flush(ref w);
            w.WriteUInt8((byte)'2');
            g.ProcessEndGroup(ref w);
            g.Flush(ref w);
        });

        // An empty group has no lines of its own.
        Check(indent ? "\n  {}\n" : "{{}}", static (ref w, ref g) =>
        {
            g.ProcessStartGroup(ref w);
            g.ProcessStartGroup(ref w);
            g.ProcessEndGroup(ref w);
            g.ProcessEndGroup(ref w);
            g.Flush(ref w);
        });

        Check("\n", static (ref w, ref g) =>
        {
            g.AddLineFeed();
            g.Flush(ref w);
            g.Flush(ref w); // Nothing is pending.
        });

        if (indent)
        {// The depth of the indentation is limited.
            Assert.Throws<TinyhandException>(() => Check(string.Empty, static (ref w, ref g) => Start(ref w, ref g, TinyhandGroupStack.MaxDepth + 1)));
            Assert.Throws<TinyhandException>(() => Check(string.Empty, static (ref w, ref g) =>
            {
                Start(ref w, ref g, TinyhandGroupStack.MaxDepth);
                Start(ref w, ref g, 1);
            }));
            Assert.Throws<TinyhandException>(() => Check(string.Empty, static (ref w, ref g) =>
            {
                Start(ref w, ref g, TinyhandGroupStack.MaxDepth);
                Assert.Equal(TinyhandGroupStack.MaxDepth, g.IndentLevel);
                g.ProcessEndGroup(ref w);
                Start(ref w, ref g, 2);
            }));
        }

        static void Start(ref TinyhandRawWriter writer, ref TinyhandGroupWriter group, int count)
        {
            for (var i = 0; i < count; i++)
            {
                group.ProcessStartGroup(ref writer);
            }

            group.Flush(ref writer);
        }

        void Check(string expected, GroupAction action)
        {
            var writer = TinyhandRawWriter.CreateFromBytePool();
            try
            {
                var group = new TinyhandGroupWriter(option);
                Assert.Equal((option, indent), (group.ComposeOption, group.IsIndentEnabled));
                action(ref writer, ref group);
                Assert.Equal(expected, Encoding.UTF8.GetString(writer.FlushAndGetArray()));
            }
            finally
            {
                writer.Dispose();
            }
        }
    }

    [Fact]
    public void PendingGroupsMustBeRead()
    {
        var stack = default(TinyhandGroupStack);
        Assert.False(stack.HasGroup);
        stack.AddIndent();
        Assert.True(stack.HasGroup && stack.IsPreviousIndented);
        Assert.Equal("Depth: 1, Store: 1", stack.ToString());
        Assert.Throws<InvalidOperationException>(() => Copy(stack).AddIndent());
        Assert.Throws<InvalidOperationException>(() => Copy(stack).AddOpenBracket());
        Assert.Throws<InvalidOperationException>(() => Copy(stack).AddCloseBracket());
        Assert.Throws<InvalidOperationException>(() => Copy(stack).TerminateIndent());

        Assert.Equal(TinyhandAtomType.StartGroup, stack.GetGroup());
        Assert.Equal(TinyhandAtomType.None, stack.GetGroup());
        stack.AddOpenBracket();
        Assert.False(stack.IsPreviousIndented);
        Assert.Equal(TinyhandAtomType.StartGroup, stack.GetGroup());
        stack.AddIndent();
        Assert.Equal(TinyhandAtomType.StartGroup, stack.GetGroup());
        Assert.Equal(3, stack.Depth);

        // The brace closes the indented group in it.
        stack.AddCloseBracket();
        Assert.Equal((TinyhandAtomType.EndGroup, TinyhandAtomType.EndGroup, TinyhandAtomType.None), (stack.GetGroup(), stack.GetGroup(), stack.GetGroup()));
        Assert.Equal(1, stack.Depth);
        Assert.Throws<TinyhandException>(() => Copy(stack).AddCloseBracket());
        stack.TerminateIndent();
        Assert.Equal((TinyhandAtomType.EndGroup, TinyhandAtomType.None), (stack.GetGroup(), stack.GetGroup()));
        stack.TerminateIndent();
        Assert.False(stack.HasGroup);

        // The end of the text closes the indented group in the brace, but neither the brace nor the groups around it.
        stack.AddIndent();
        stack.GetGroup();
        stack.AddOpenBracket();
        stack.GetGroup();
        stack.AddIndent();
        stack.GetGroup();
        stack.TerminateIndent();
        Assert.Equal((TinyhandAtomType.EndGroup, TinyhandAtomType.None), (stack.GetGroup(), stack.GetGroup()));
        stack.TerminateIndent();
        Assert.False(stack.HasGroup);
        Assert.Equal(2, stack.Depth);

        static StackHolder Copy(TinyhandGroupStack stack) => new(stack);
    }

    [Fact]
    public void ReaderExposesItsPosition()
    {
        byte[] utf8 = [0xEF, 0xBB, 0xBF, .. "a = 1\n  b\"AQI\""u8];
        var reader = new TinyhandUtf8Reader(utf8);
        Assert.Equal((14, 14, 0, false), (reader.Length, reader.Remaining, reader.Position, reader.End)); // The byte order mark is skipped.
        Assert.Equal((1, 1, (byte)'a'), (reader.LineNumber, reader.BytePositionInLine, reader.Current));
        Assert.True(reader.Read() && reader.AtomType == TinyhandAtomType.Identifier);
        Assert.Equal((13, 1, 2, (byte)' '), (reader.Remaining, reader.LineNumber, reader.BytePositionInLine, reader.Current));
        Assert.Null(reader.ValueBinary);
        while (reader.Read() && reader.AtomType != TinyhandAtomType.Binary)
        {
        }

        Assert.Equal([1, 2], reader.ValueBinary!);
        Assert.Same(reader.ValueBinary, reader.ValueBinary);
        Assert.Equal("AQI", reader.ValueString);
        Assert.Equal((true, 0, 2, 9, 2, 3), (reader.End, reader.Remaining, reader.LineNumber, reader.BytePositionInLine, reader.AtomLineNumber, reader.AtomBytePositionInLine));
    }

    [Theory]
    [InlineData("\n  b\"A\"", "Line: 2, Byte Position: 5")] // The length is invalid.
    [InlineData("\n  b\"AB!D\"", "Line: 2, Byte Position: 5")]
    [InlineData("1, b\"\u3042\"", "Line: 1, Byte Position: 6")]
    public void InvalidBase64IsReportedWithItsPosition(string text, string position)
    {
        foreach (var exception in new[]
        {
            Record.Exception(() => TinyhandParser.Parse(text)),
            Record.Exception(() => ToBinary(text)),
            Record.Exception(() => ReadBinary(text)),
        })
        {
            Assert.Contains(position, Assert.IsType<TinyhandException>(exception).Message, StringComparison.Ordinal);
        }

        static byte[]? ReadBinary(string text)
        {
            var reader = new TinyhandUtf8Reader(Encoding.UTF8.GetBytes(text));
            while (reader.Read() && reader.AtomType != TinyhandAtomType.Binary)
            {
            }

            return reader.ValueBinary;
        }
    }

    [Fact]
    public void ValuesAreConvertedOneByOne()
    {
        byte[] bytes = [1, 0x92, 2, 3, 0xA1, (byte)'a', 0xC0];
        var reader = new TinyhandReader(bytes);
        var writer = TinyhandRawWriter.CreateFromBytePool();
        try
        {
            var group = new TinyhandGroupWriter(TinyhandComposeOption.Simple);
            Assert.True(TinyhandTreeConverter.FromReaderToUtf8(ref reader, ref writer, ref group));
            Assert.Equal(1, reader.Consumed);
            writer.WriteUInt8((byte)'|');
            Assert.False(TinyhandTreeConverter.FromReaderToUtf8(ref reader, ref writer, ref group, omitTopLevelBracket: true));
            Assert.Equal(4, reader.Consumed);
            writer.WriteUInt8((byte)'|');
            Assert.True(TinyhandTreeConverter.FromReaderToUtf8(ref reader, ref writer, ref group, convertToIdentifier: true));
            writer.WriteUInt8((byte)'|');
            Assert.True(TinyhandTreeConverter.FromReaderToUtf8(ref reader, ref writer, ref group));
            Assert.True(reader.End);
            Assert.Equal("1|2, 3|a|null", Encoding.UTF8.GetString(writer.FlushAndGetArray()));
            Assert.Throws<EndOfStreamException>(static () =>
            {
                var empty = default(TinyhandReader);
                var writer = new TinyhandRawWriter(new byte[8]);
                var group = new TinyhandGroupWriter(TinyhandComposeOption.Simple);
                TinyhandTreeConverter.FromReaderToUtf8(ref empty, ref writer, ref group);
            });
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Theory]
    [InlineData(20)]
    [InlineData(1_000)]
    [InlineData(20_000)]
    public void DeepNestingDoesNotExhaustTheStack(int depth)
    {
        byte[] arrays = [.. Enumerable.Repeat((byte)0x91, depth), 5];
        Assert.Equal(new string('{', depth) + "5" + new string('}', depth), ToText(arrays, TinyhandComposeOption.Simple));
        byte[] maps = [.. Enumerable.Repeat(new byte[] { 0x81, 1 }, depth).SelectMany(static x => x), 5];
        Assert.Equal(string.Concat(Enumerable.Repeat("{1=", depth)) + "5" + new string('}', depth), ToText(maps, TinyhandComposeOption.Simple));

        if (depth <= TinyhandGroupStack.MaxDepth)
        {
            Assert.Equal(arrays, ToBinary(ToText(arrays, TinyhandComposeOption.Standard)));
            Assert.Equal(maps, ToBinary(ToText(maps, TinyhandComposeOption.Standard)));
        }
        else
        {// The syntax tree and the indentation have a limit.
            Assert.Throws<TinyhandException>(() => ToText(arrays, TinyhandComposeOption.Standard));
            Assert.Throws<TinyhandException>(() => ToText(maps, TinyhandComposeOption.Standard));
            Assert.Throws<InsufficientExecutionStackException>(() => TinyhandTreeConverter.FromBinaryToElement(arrays, out _, TinyhandSerializerOptions.Standard));
        }
    }

    [Theory]
    [InlineData(TinyhandComposeOption.Standard)]
    [InlineData(TinyhandComposeOption.UseContextualInformation)]
    public void IndentedTextCanBeReadBack(TinyhandComposeOption option)
    {// The deepest groups that can be read are written, and deeper groups are rejected.
        for (var depth = TinyhandGroupStack.MaxDepth - 1; depth <= TinyhandGroupStack.MaxDepth + 3; depth++)
        {
            byte[] arrays = [.. Enumerable.Repeat((byte)0x91, depth), 5];
            byte[] maps = [.. Enumerable.Repeat(new byte[] { 0x81, 1 }, depth).SelectMany(static x => x), 5];
            byte[] mixed = [.. Enumerable.Range(0, depth).SelectMany(static x => x % 2 == 0 ? new byte[] { 0x92, 1 } : [0x81, 1]), 5];
            byte[] emptyInArrays = [.. Enumerable.Repeat((byte)0x91, depth - 1), 0x90];
            byte[] emptyInMaps = [.. Enumerable.Repeat(new byte[] { 0x81, 1 }, depth - 1).SelectMany(static x => x), 0x90];
            byte[] emptyMap = [.. arrays[..^2], 0x80];
            Assert.Equal(depth <= TinyhandGroupStack.MaxDepth ? ToText(emptyInArrays, option) : null, Record.Exception(() => ToText(emptyMap, option)) is null ? ToText(emptyMap, option) : null);
            foreach (var bytes in new[] { arrays, maps, mixed, emptyInArrays, emptyInMaps })
            {
                if (depth <= TinyhandGroupStack.MaxDepth)
                {
                    Assert.Equal(bytes, ToBinary(ToText(bytes, option)));
                }
                else
                {
                    Assert.Throws<TinyhandException>(() => ToText(bytes, option));
                }
            }
        }
    }

    [Fact]
    public void EveryHeaderIsSupported()
    {
        // The same value with a longer header.
        Check("1", "01", "CC01", "CD0001", "CE00000001", "CF0000000000000001", "D001", "D10001", "D200000001", "D30000000000000001");
        Check("-5", "FB", "D0FB", "D1FFFB", "D2FFFFFFFB", "D3FFFFFFFFFFFFFFFB");
        Check("\"ab\"", "A26162", "D9026162", "DA00026162", "DB000000026162");
        Check("b\"AQI\"", "C4020102", "C500020102", "C6000000020102");
        Check("{1, 2}", "920102", "DC00020102", "DD000000020102");
        Check("{1=2}", "810102", "DE00010102", "DF000000010102");
        Check("{}", "90", "DC0000", "DD00000000", "80", "DE0000", "DF00000000");
        Check("\"[5,\\\"AQ==\\\"]\"", "D40501", "C7010501", "C800010501", "C9000000010501");
        Check("0.5", "CA3F000000", "CB3FE0000000000000");
        Check("null", "C0");
        Check("true", "C3");
        Check("false", "C2");

        static void Check(string expected, params string[] hex)
        {
            foreach (var bytes in hex.Select(Convert.FromHexString))
            {
                Assert.Equal(expected, ToText(bytes, TinyhandComposeOption.Simple));
                TinyhandTreeConverter.FromBinaryToElement(bytes, out var element, TinyhandSerializerOptions.Standard);
                TinyhandTreeConverter.FromElementToBinary(element, out var binary, TinyhandSerializerOptions.Standard);
                Assert.Equal(ToBinary(expected), binary);

                // Truncated data is rejected, also as an element of a group.
                for (var i = 0; i < bytes.Length; i++)
                {
                    var truncated = bytes[..i];
                    Assert.ThrowsAny<Exception>(() => TinyhandTreeConverter.FromBinaryToElement(truncated, out _, TinyhandSerializerOptions.Standard));
                    Assert.Throws<EndOfStreamException>(() => ToText([0x91, .. truncated], TinyhandComposeOption.Standard));
                    Assert.Throws<EndOfStreamException>(() => ToText([0x81, .. truncated], TinyhandComposeOption.Simple));
                    if (i > 0)
                    {
                        Assert.Throws<EndOfStreamException>(() => ToText(truncated, TinyhandComposeOption.Simple));
                    }
                }
            }
        }
    }

    [Fact]
    public void InvalidDataIsRejected()
    {
        // The count or the length exceeds the data.
        foreach (var hex in new[] { "DDFFFFFFFF01", "DFFFFFFFFF0101", "DBFFFFFFFF61", "C6FFFFFFFF01", "C9FFFFFFFF0501", "DD7FFFFFFF01", "DF800000000101", "DB7FFFFFFF61" })
        {
            var bytes = Convert.FromHexString(hex);
            Assert.ThrowsAny<Exception>(() => TinyhandTreeConverter.FromBinaryToElement(bytes, out _, TinyhandSerializerOptions.Standard));
            foreach (var option in Enum.GetValues<TinyhandComposeOption>())
            {
                Assert.Throws<EndOfStreamException>(() => ToText(bytes, option));
            }
        }

        Assert.Contains("code is invalid", Assert.Throws<TinyhandException>(static () => ToText([0x91, MessagePackCode.NeverUsed], TinyhandComposeOption.Simple)).Message, StringComparison.Ordinal);
        Assert.Throws<TinyhandException>(static () => TinyhandTreeConverter.FromBinaryToElement([0x91, MessagePackCode.NeverUsed], out _, TinyhandSerializerOptions.Standard));
        Assert.Equal(string.Empty, ToText([], TinyhandComposeOption.Standard));
    }

    [Fact]
    public void CompressedDataIsRecognizedWithEveryHeader()
    {
        var value = Enumerable.Repeat("text", 100).ToArray();
        var expected = TinyhandSerializer.SerializeToString(value, TinyhandSerializerOptions.ConvertToString);
        var compressed = TinyhandSerializer.Serialize(value, TinyhandSerializerOptions.Lz4);
        Assert.Equal(0x92, compressed[0]);
        foreach (var bytes in new byte[][] { compressed, [MessagePackCode.Array16, 0, 2, .. compressed[1..]], [MessagePackCode.Array32, 0, 0, 0, 2, .. compressed[1..]], })
        {
            Assert.Equal(expected, ToText(bytes, TinyhandComposeOption.Standard));
            Assert.Equal(value, TinyhandSerializer.Deserialize<string[]>(bytes, TinyhandSerializerOptions.Lz4)!);
            TinyhandTreeConverter.FromBinaryToElement(bytes, out var element, TinyhandSerializerOptions.Standard);
            Assert.Equal(value, TinyhandSerializer.DeserializeFromElement<string[]>(element)!);
        }

        // These only look like compressed data.
        Assert.Throws<EndOfStreamException>(static () => ToText([MessagePackCode.Array16, 0], TinyhandComposeOption.Standard));
        Assert.Throws<EndOfStreamException>(static () => ToText([MessagePackCode.Array32, 0, 0, 0, 2], TinyhandComposeOption.Standard));
        Assert.Equal("{\"[5,\\\"AQ==\\\"]\"}", ToText([0x91, MessagePackCode.FixExt1, 5, 1], TinyhandComposeOption.Simple));
    }

    [Fact]
    public void NumbersThatAreNotFiniteHaveAName()
    {
        foreach (var (value, expected) in new[] { (float.NaN, "double.NaN"), (float.PositiveInfinity, "double.PositiveInfinity"), (float.NegativeInfinity, "double.NegativeInfinity"), (-0f, "-0.0"), })
        {
            var text = TinyhandSerializer.SerializeToString(value, TinyhandSerializerOptions.ConvertToSimpleString);
            Assert.Equal(expected, text);
            Assert.Equal(expected, TinyhandSerializer.SerializeToString((double)value, TinyhandSerializerOptions.ConvertToSimpleString));
            Assert.Equal(BitConverter.SingleToInt32Bits(value), BitConverter.SingleToInt32Bits(TinyhandSerializer.DeserializeFromString<float>(text)));
            TinyhandTreeConverter.FromBinaryToElement(TinyhandSerializer.Serialize(value), out var element, TinyhandSerializerOptions.Standard);
            Assert.Equal(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(Assert.IsType<DoubleValue>(element).ValueDouble));
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(15)]
    [InlineData(16)] // The header of the group has two more bytes.
    [InlineData(65_535)]
    [InlineData(65_536)] // Four more bytes.
    public void PositionsAreKeptWhenTheHeaderGrows(int count)
    {
        var numbers = string.Join(", ", Enumerable.Repeat("1", count - 1));
        CheckPosition<int[]>("// Comment\n\n{" + numbers + ", true}");
        CheckPosition<List<int[]>>("\n\n{{1}, {" + numbers + ", true}, {1}}");
        CheckPosition<List<int[]>>("\n\n{{" + numbers + "}, {2, true}}");
        CheckPosition<Dictionary<int, int>>("{\n" + string.Concat(Enumerable.Range(1, count - 1).Select(static x => $"  {x}=1\n")) + $"  {count}=true\n}}");

        static void CheckPosition<T>(string text)
        {
            var index = text.IndexOf("true", StringComparison.Ordinal);
            var expected = $"(Line:{text.AsSpan(0, index).Count('\n') + 1} BytePosition:{index - text.LastIndexOf('\n', index)})";
            var exception = Record.Exception(() => TinyhandSerializer.DeserializeFromString<T>(text));
            Assert.IsType<TinyhandException>(exception);
            Assert.Contains(expected, exception.InnerException!.Message, StringComparison.Ordinal);
        }
    }

    private static string ToText(byte[] bytes, TinyhandComposeOption option)
    {
        var writer = TinyhandRawWriter.CreateFromBytePool();
        try
        {
            TinyhandTreeConverter.FromBinaryToUtf8(bytes, ref writer, TinyhandSerializerOptions.Standard with { Compose = option, });
            return Encoding.UTF8.GetString(writer.FlushAndGetArray());
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static byte[] ToBinary(string text)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            TinyhandTreeConverter.FromUtf8ToBinary(Encoding.UTF8.GetBytes(text), ref writer);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    private sealed class StackHolder(TinyhandGroupStack stack)
    {
        private TinyhandGroupStack stack = stack;

        public void AddIndent() => this.stack.AddIndent();

        public void AddOpenBracket() => this.stack.AddOpenBracket();

        public void AddCloseBracket() => this.stack.AddCloseBracket();

        public void TerminateIndent() => this.stack.TerminateIndent();
    }
}
