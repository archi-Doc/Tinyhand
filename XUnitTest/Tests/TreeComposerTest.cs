// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Arc.IO;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Tests;
using Tinyhand.Tree;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Covers the layouts and the buffers of the composer, and the rarely used paths of the group writer and of the syntax tree.
/// </summary>
public class TreeComposerTest
{
    [Theory]
    [InlineData(TinyhandComposeOption.Simple)]
    [InlineData(TinyhandComposeOption.Strict)]
    public void MultiLineLiteralIsEscapedInOneLineLayouts(TinyhandComposeOption option)
    {
        foreach (var lineBreak in new[] { "\n", "\r\n", "\r", "\v", "\f" })
        {
            var value = "x" + lineBreak + "y";
            var group = (Group)TinyhandParser.Parse("a = \"\"\"" + value + "\"\"\", b = \"\"\"z\tw\"\"\"");
            var text = TinyhandComposer.ComposeToString(group, option);
            Assert.Equal(-1, text.IndexOfAny(['\n', '\r', '\v', '\f']));
            Assert.Contains("\"\"\"z\tw\"\"\"", text); // A literal without a line break keeps its style.

            var parsed = (Group)TinyhandParser.Parse(text);
            Assert.Equal(value, Assert.IsType<StringValue>(Assert.IsType<Assignment>(parsed.ElementList[0]).RightElement).Utf16);
            Assert.Equal("z\tw", Assert.IsType<StringValue>(Assert.IsType<Assignment>(parsed.ElementList[1]).RightElement).Utf16);

            // The layouts with line breaks keep the literal.
            Assert.Contains("\"\"\"" + value + "\"\"\"", TinyhandComposer.ComposeToString(group, TinyhandComposeOption.Standard));
            Assert.Contains("\"\"\"" + value + "\"\"\"", TinyhandComposer.ComposeToString(group, TinyhandComposeOption.UseContextualInformation));

            // The same for a string that is created in code, and for the other entry points.
            var created = new Group { new StringValue(value) { IsTripleQuoted = true } };
            Assert.Equal(-1, Array.FindIndex(TinyhandComposer.Compose(created, option), static x => x is 0x0A or 0x0B or 0x0C or 0x0D));
            var bufferWriter = new ArrayBufferWriter<byte>();
            TinyhandComposer.Compose(bufferWriter, created, option);
            Assert.Equal(TinyhandComposer.Compose(created, option), bufferWriter.WrittenSpan.ToArray());
            Assert.Equal(value, Assert.IsType<StringValue>(Assert.Single(((Group)TinyhandParser.Parse(bufferWriter.WrittenSpan)).ElementList)).Utf16);
        }

        // The escaped form is the normal string.
        var record = (Group)TinyhandParser.Parse("a = \"\"\"x\ny\"\"\", b = 1");
        Assert.Equal("a=\"x\\ny\", b=1", TinyhandComposer.ComposeToString(record, option));
    }

    [Theory]
    [InlineData(TinyhandComposeOption.Standard)]
    [InlineData(TinyhandComposeOption.Simple)]
    [InlineData(TinyhandComposeOption.Strict)]
    public void CommentsAreLeftOutWithoutContextualInformation(TinyhandComposeOption option)
    {
        const string Text = "// c0\na = { // c1\n  b = 1 /* c2 */\n  c = { # c3\n    2, 3 }\n}\nd = // c4\n  e = 4 // c5\n{ /* c6 */ } = { // c7\n}";
        var contextual = TinyhandParser.Parse(Text, TinyhandParserOptions.ContextualInformation);
        var text = TinyhandComposer.ComposeToString(contextual, option);
        Assert.Equal(TinyhandComposer.ComposeToString(TinyhandParser.Parse(Text), option), text);
        Assert.DoesNotContain("//", text);
        Assert.DoesNotContain("/*", text);
        Assert.DoesNotContain("#", text);

        // The contextual layout keeps every comment, also the one behind the equals sign (c4).
        var contextualText = TinyhandComposer.ComposeToString(contextual, TinyhandComposeOption.UseContextualInformation);
        foreach (var comment in new[] { "// c0", "// c1", "/* c2 */", "# c3", "// c4", "// c5", "/* c6 */", "// c7" })
        {
            Assert.Contains(comment, contextualText);
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void ComposingAllocatesOnlyTheResult()
    {
        var element = TinyhandParser.Parse("a = 1, b = \"text\", c = { d = true, e = null, f = { 1, 2, \"\"\"x\ny\"\"\" } } // comment", TinyhandParserOptions.ContextualInformation);
        foreach (var option in Enum.GetValues<TinyhandComposeOption>())
        {
            var bufferWriter = new ArrayBufferWriter<byte>(256);
            Assert.Equal(0, TestHelper.MeasureAllocation(() =>
            {
                bufferWriter.ResetWrittenCount();
                TinyhandComposer.Compose(bufferWriter, element, option);
            }));

            // The text is ASCII, so the string and the array have text.Length elements.
            var text = TinyhandComposer.ComposeToString(element, option);
            Assert.Equal(TestHelper.MeasureAllocation(() => GC.KeepAlive(new string('a', text.Length))), TestHelper.MeasureAllocation(() => GC.KeepAlive(TinyhandComposer.ComposeToString(element, option))));
            Assert.Equal(TestHelper.MeasureAllocation(() => GC.KeepAlive(new byte[text.Length])), TestHelper.MeasureAllocation(() => GC.KeepAlive(TinyhandComposer.Compose(element, option))));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100_000)] // Longer than the buffer.
    public void ComposingDoesNotDisturbAnotherThreadStaticWriter(int length)
    {
        // The composer shares the thread-static buffer with the serializer. A formatter can call it while the serializer holds that buffer.
        var element = TinyhandParser.Parse("a = \"" + new string('x', length) + "\", b = { 1, 2 }");
        var expected = "a=\"" + new string('x', length) + "\", b={1, 2}";
        var broken = new Group { new LongValue(1) };
        broken.ElementList.Add(null!);

        // A new thread has an unused buffer, whatever the tests before left on this thread.
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try
            {
                Check();
            }
            catch (Exception ex)
            {
                exception = ex;
            }
        });
        thread.Start();
        thread.Join();
        Assert.Null(exception);

        void Check()
        {
            var outer = TinyhandWriter.CreateFromThreadStaticBuffer();
            try
            {
                outer.Write("outer");
                outer.FlushAndGetArray(out var threadStaticBuffer, out _, out _);

                Assert.Equal(expected, TinyhandComposer.ComposeToString(element, TinyhandComposeOption.Simple));
                Assert.Equal(expected, Encoding.UTF8.GetString(TinyhandComposer.Compose(element, TinyhandComposeOption.Simple)));
                var bufferWriter = new ArrayBufferWriter<byte>();
                TinyhandComposer.Compose(bufferWriter, element, TinyhandComposeOption.Simple);
                Assert.Equal(expected, Encoding.UTF8.GetString(bufferWriter.WrittenSpan));

                // The buffer still belongs to the outer writer: the next writer gets another one.
                var inner = TinyhandWriter.CreateFromThreadStaticBuffer();
                inner.Write("inner");
                inner.FlushAndGetArray(out var innerBuffer, out _, out _);
                inner.Dispose();
                Assert.NotSame(threadStaticBuffer, innerBuffer);

                outer.Write(2);
                Assert.Equal("A56F7574657202", Convert.ToHexString(outer.FlushAndGetArray()));
                outer.Dispose();

                // Without another writer, the composer uses the thread-static buffer and releases it, also when it fails after it wrote text.
                Assert.Equal(expected, TinyhandComposer.ComposeToString(element, TinyhandComposeOption.Simple));
                Assert.Equal(expected, Encoding.UTF8.GetString(TinyhandComposer.Compose(element, TinyhandComposeOption.Simple)));
                Assert.ThrowsAny<Exception>(() => TinyhandComposer.ComposeToString(broken));
                Assert.ThrowsAny<Exception>(() => TinyhandComposer.Compose(broken));

                var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
                writer.FlushAndGetArray(out var buffer, out _, out _);
                writer.Dispose();
                Assert.Same(threadStaticBuffer, buffer);
            }
            finally
            {
                outer.Dispose();
            }
        }
    }

    [Theory]
    [InlineData(TinyhandComposeOption.Standard)]
    [InlineData(TinyhandComposeOption.UseContextualInformation)]
    public void EndGroupWithoutStartGroupIsRejected(TinyhandComposeOption option)
        => Assert.Throws<TinyhandException>(() =>
        {
            var writer = TinyhandRawWriter.CreateFromBytePool();
            try
            {
                var group = new TinyhandGroupWriter(option);
                group.ProcessEndGroup(ref writer);
                group.Flush(ref writer);
            }
            finally
            {
                writer.Dispose();
            }
        });

    [Fact]
    public void GroupIsEnumerableWithoutGenerics()
    {
        var group = (Group)TinyhandParser.Parse("1, a = 2");
        var list = new List<Element>();
        foreach (Element x in (IEnumerable)group)
        {
            list.Add(x);
        }

        Assert.Equal(2, list.Count);
        Assert.Equal(group.ElementList, list);
    }
}
