// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Tinyhand;
using Tinyhand.Tree;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Covers the elements of a syntax tree: their accessors, their parents, their copies, and the comments and line feeds chained to them.
/// </summary>
public class TreeElementTest
{
    [Fact]
    public void Utf8AndUtf16AreTheSameText()
    {
        Check(new Modifier(), x => x.Utf8, (x, y) => x.Utf8 = y, x => x.Utf16, (x, y) => x.Utf16 = y, "Modifier: ");
        Check(new Modifier("i32"), x => x.Utf8, (x, y) => x.Utf8 = y, x => x.Utf16, (x, y) => x.Utf16 = y, "Modifier: ");
        Check(new Comment([]), x => x.Utf8, (x, y) => x.Utf8 = y, x => x.Utf16, (x, y) => x.Utf16 = y, "Comment: ");
        Check(new IdentifierValue(false, []), x => x.Utf8, (x, y) => x.Utf8 = y, x => x.Utf16, (x, y) => x.Utf16 = y, "Identifier: ");
        Check(new StringValue(), x => x.Utf8, (x, y) => x.Utf8 = y, x => x.Utf16, (x, y) => x.Utf16 = y, "String: ");
        Check(new StringValue("text"), x => x.Utf8, (x, y) => x.Utf8 = y, x => x.Utf16, (x, y) => x.Utf16 = y, "String: ");

        Assert.Equal("i32"u8.ToArray(), new Modifier("i32").Utf8);
        Assert.Equal("i32", new Modifier("i32"u8.ToArray()).Utf16);
        Assert.Equal("text"u8.ToArray(), new StringValue("text").Utf8);

        static void Check<T>(T element, Func<T, byte[]> getUtf8, Action<T, byte[]> setUtf8, Func<T, string> getUtf16, Action<T, string> setUtf16, string name)
            where T : Element
        {
            Assert.Equal(getUtf16(element), Encoding.UTF8.GetString(getUtf8(element)));
            foreach (var text in new[] { "a", string.Empty, "\u3042\u00E9", "b" })
            {
                setUtf16(element, text);
                Assert.Equal((text, text), (getUtf16(element), Encoding.UTF8.GetString(getUtf8(element))));
                Assert.Same(getUtf8(element), getUtf8(element));

                setUtf8(element, Encoding.UTF8.GetBytes(text + "8"));
                Assert.Equal((text + "8", text + "8"), (getUtf16(element), Encoding.UTF8.GetString(getUtf8(element))));
                Assert.Same(getUtf16(element), getUtf16(element));
                Assert.Equal(name + text + "8", element.ToString());

                // The copy has its own bytes.
                var copy = (T)element.DeepCopy();
                Assert.NotSame(getUtf8(element), getUtf8(copy));
                getUtf8(copy).AsSpan().Fill((byte)'x');
                Assert.Equal(text + "8", Encoding.UTF8.GetString(getUtf8(element)));
            }
        }
    }

    [Fact]
    public void Descriptions()
    {
        Assert.Equal("Bool: True", new BoolValue(true).ToString());
        Assert.Equal("Bool: False", new BoolValue().ToString());
        Assert.Equal("Null", new NullValue().ToString());
        Assert.Equal("Long: -5", new LongValue(-5).ToString());
        Assert.Equal("ULong: 18446744073709551615", new ULongValue(ulong.MaxValue).ToString());
        Assert.Equal("Double: 1.5d", new DoubleValue(1.5).ToString());
        Assert.Equal("Binary", new BinaryValue().ToString());
        Assert.Equal("LF", new LineFeed().ToString());
        Assert.Equal("Null = Null", new Assignment().ToString());
        Assert.Equal("Long: 1 = Group(1)", new Assignment(new LongValue(1), new Group(4) { new LongValue(2) }).ToString());
        Assert.Equal("Line:3 BytePosition:14", new LongValue(1) { LineNumber = 3, BytePositionInLine = 14 }.GetLinePositionString());
        Assert.Empty(new BinaryValue().ValueBinary);
    }

    [Fact]
    public void AnElementHasOneParent()
    {
        var value = new LongValue(1);
        var other = new LongValue(2);
        var group = new Group { value, other };
        Assert.Same(group, value.Parent);

        // An element that is added to another parent leaves the previous one.
        var assignment = new Assignment(value, null);
        Assert.Same(assignment, value.Parent);
        Assert.Equal([other], group.ElementList);

        assignment.RightElement = value;
        Assert.Null(assignment.LeftElement);
        Assert.Equal((value, assignment), (assignment.RightElement, value.Parent));

        // A replaced element has no parent.
        assignment.RightElement = other;
        Assert.Null(value.Parent);
        Assert.Empty(group.ElementList);
        assignment.LeftElement = value;
        assignment.LeftElement = null;
        Assert.Null(value.Parent);

        // Adding an element again moves it to the end.
        group.Add(value);
        group.Add(assignment);
        group.Add(value);
        Assert.Equal([assignment, value], group.ElementList);
        Assert.Equal([assignment, value], group.ToArray());
        Assert.Equal([assignment, value], ((System.Collections.IEnumerable)group).Cast<Element>());

        // Only a child can be removed.
        group.RemoveChild(other);
        assignment.RemoveChild(value);
        new LongValue(1).RemoveChild(value);
        Assert.Equal((group, assignment, 2), (value.Parent, other.Parent, group.ElementList.Count));
        assignment.RemoveChild(other);
        Assert.Equal((null, null), (assignment.RightElement, other.Parent));
        group.RemoveChild(assignment);
        Assert.Equal([value], group.ElementList);
    }

    [Fact]
    public void CopiesAreIndependent()
    {
        const string Text = """
            // Head
            a = 1 // One
            /* Two */
            b = { x = b"AAEC", y = "text" } # Three

            @c = { true, null, 1.5, 18446744073709551615, { /* Four */ } }
            d = &i32 5, "it's" = -7 // Five
            """;

        var original = (Group)TinyhandParser.Parse(Text, TinyhandParserOptions.ContextualInformation);
        var expected = Compose(original);
        var copy = (Group)original.DeepCopy();
        Assert.Equal(expected, Compose(copy));
        Assert.Null(copy.Parent);

        // No element is shared, and the children belong to the copy.
        var elements = Enumerate(original).ToArray();
        var copies = Enumerate(copy).ToArray();
        Assert.Equal(elements.Select(x => x.GetType()), copies.Select(x => x.GetType()));
        Assert.Equal(elements.Select(x => x.GetLinePositionString()), copies.Select(x => x.GetLinePositionString()));
        Assert.Empty(elements.Intersect(copies, ReferenceEqualityComparer.Instance));
        Assert.Contains(elements, x => x is Comment);
        Assert.Contains(elements, x => x is LineFeed);
        foreach (var x in copies)
        {
            foreach (var child in Children(x))
            {
                Assert.Same(x, child.Parent);
            }
        }

        // Whatever is done to the copy, the original stays.
        foreach (var x in copies)
        {
            switch (x)
            {
                case StringValue s:
                    s.Utf8.AsSpan().Fill((byte)'x');
                    break;
                case IdentifierValue i:
                    i.Utf8.AsSpan().Fill((byte)'x');
                    break;
                case Modifier m:
                    m.Utf8.AsSpan().Fill((byte)'x');
                    break;
                case Comment c:
                    c.Utf8.AsSpan().Fill((byte)'x');
                    break;
                case BinaryValue b:
                    b.ValueBinary.AsSpan().Fill(0xFF);
                    break;
                case LongValue l:
                    l.ValueLong++;
                    break;
                case Group g:
                    g.Add(new BoolValue(true));
                    break;
            }
        }

        Assert.NotEqual(expected, Compose(copy));
        Assert.Equal(expected, Compose(original));
    }

    [Fact]
    public void CommentsAreMoved()
    {
        foreach (var prepend in new[] { false, true })
        {
            var source = (Group)TinyhandParser.Parse("1 /*a*/ /*b*/", TinyhandParserOptions.ContextualInformation);
            var destination = (Group)TinyhandParser.Parse("2 /*c*/ /*d*/", TinyhandParserOptions.ContextualInformation);
            var empty = new LongValue(3);

            // To itself, and from an element without comments: nothing changes.
            source.ElementList[0].MoveContextualChainTo(source.ElementList[0], prepend);
            empty.MoveContextualChainTo(source.ElementList[0], prepend);
            Assert.Equal(["/*a*/", "/*b*/"], Comments(source.ElementList[0]));

            source.ElementList[0].MoveContextualChainTo(destination.ElementList[0], prepend);
            Assert.Empty(Comments(source.ElementList[0]));
            Assert.Equal(prepend ? ["/*a*/", "/*b*/", "/*c*/", "/*d*/"] : ["/*c*/", "/*d*/", "/*a*/", "/*b*/"], Comments(destination.ElementList[0]));

            destination.ElementList[0].MoveContextualChainTo(empty, prepend);
            Assert.Equal(4, Comments(empty).Length);
            Assert.Empty(Comments(destination.ElementList[0]));

            // The comments are copied to a value that replaces the element.
            Assert.Equal(Comments(empty), Comments(new NullValue(empty)));
            Assert.Equal(Comments(empty), Comments(new StringValue(empty, "text"u8.ToArray())));
            Assert.Empty(Comments(new NullValue(null)));
            Assert.Empty(Comments(new StringValue(destination.ElementList[0], [])));
        }
    }

    [Fact]
    public void TripleQuotesAreFound()
    {
        for (var length = 0; length <= 9; length++)
        {
            for (var bits = 0; bits < 1 << length; bits++)
            {
                var text = new string(Enumerable.Range(0, length).Select(x => (bits & (1 << x)) != 0 ? '"' : 'a').ToArray());
                Assert.Equal(text.Contains("\"\"\"", StringComparison.Ordinal), new StringValue(text).HasTripleQuote());

                // The text is read back whether or not it can be written as a literal.
                var composed = TinyhandComposer.ComposeToString(new Group { new StringValue(text) { IsTripleQuoted = true } }, TinyhandComposeOption.Simple);
                Assert.Equal(text, ((StringValue)((Group)TinyhandParser.Parse(composed)).ElementList[0]).Utf16);
            }
        }
    }

    [Theory]
    [InlineData(TinyhandComposeOption.Standard)]
    [InlineData(TinyhandComposeOption.Simple)]
    [InlineData(TinyhandComposeOption.Strict)]
    [InlineData(TinyhandComposeOption.UseContextualInformation)]
    public void IncompleteAssignmentsAreComposedAsNull(TinyhandComposeOption option)
    {
        var tree = new Group
        {
            new Assignment(null, new LongValue(1)),
            new Assignment(new IdentifierValue(false, "a"u8.ToArray()), null),
            new Assignment(new IdentifierValue(true, "b"u8.ToArray()), new Assignment()),
            new Assignment(new ULongValue(1), new DoubleValue(double.NegativeInfinity)),
        };

        var text = TinyhandComposer.ComposeToString(tree, option);
        Assert.Equal("null=1a=null@b=null=null1=double.NegativeInfinity", string.Concat(text.Where(static x => !char.IsWhiteSpace(x) && x != ',')));
    }

    [Fact]
    public void ValuesAreTrueOrFalse()
    {
        foreach (var (value, isTrue, isFalse) in new (Value, bool, bool)[]
        {
            (new ULongValue(ulong.MaxValue), true, false), (new ULongValue(0), false, true), (new NullValue(), false, false), (new BinaryValue([1]), false, false),
            (new StringValue("tRUe"), true, false), (new StringValue("FaLSe"), false, true), (new StringValue("tru"), false, false), (new StringValue("fals3"), false, false),
        })
        {
            Assert.Equal((isTrue, isFalse), (value.IsTrue(), value.IsFalse()));
        }
    }

    [Fact]
    public void ValuesAreFoundInTheRightGroup()
    {
        Assert.False(new LongValue(1).TryGetValueInRightGroup("a", out _));
        Assert.False(new Assignment(new LongValue(1), null).TryGetValueInRightGroup("a", out _));
        Assert.False(new Assignment(new LongValue(1), null).TryGetValueInRightGroup(null, out _));
        Assert.False(new Assignment(new LongValue(1), new LongValue(2)).TryGetValueInRightGroup("a", out _));
        Assert.True(new Assignment(new LongValue(1), new LongValue(2)).TryGetValueInRightGroup(null, out var value));
        Assert.Equal(2, ((LongValue)value).ValueLong);

        var tree = (Group)TinyhandParser.Parse("x = { a = { 1 }, 5, b = 6, b = 7, c = \"text\" }, y = { a = 1 }");
        Assert.True(tree.ElementList[0].TryGetValueInRightGroup(null, out value));
        Assert.Equal(5, ((LongValue)value).ValueLong);
        Assert.True(tree.ElementList[0].TryGetValueInRightGroup("b", out value));
        Assert.Equal(6, ((LongValue)value).ValueLong);
        Assert.False(tree.ElementList[0].TryGetValueInRightGroup("a", out _)); // A group is not a value.
        Assert.False(tree.ElementList[0].TryGetStringValueInRightGroup("b", out _));
        Assert.True(tree.ElementList[0].TryGetStringValueInRightGroup("c", out var text));
        Assert.Equal("text", text.Utf16);
        Assert.False(tree.ElementList[1].TryGetValueInRightGroup(null, out _));
    }

    private static string Compose(Element element)
        => TinyhandComposer.ComposeToString(element, TinyhandComposeOption.UseContextualInformation);

    private static string[] Comments(Element element)
    {
        var list = new List<string>();
        for (var x = element.contextualChain; x is not null; x = x.contextualChain)
        {
            list.Add(((Comment)x).Utf16);
        }

        return list.ToArray();
    }

    private static IEnumerable<Element> Children(Element element)
        => element switch
        {
            Group g => g.ElementList,
            Assignment a => new[] { a.LeftElement, a.RightElement }.OfType<Element>(),
            _ => [],
        };

    private static IEnumerable<Element> Enumerate(Element element)
    {
        yield return element;
        for (var x = element.contextualChain; x is not null; x = x.contextualChain)
        {
            yield return x;
        }

        for (var x = (element as Group)?.forwardContextual; x is not null; x = x.contextualChain)
        {
            yield return x;
        }

        foreach (var child in Children(element).SelectMany(Enumerate))
        {
            yield return child;
        }
    }
}
