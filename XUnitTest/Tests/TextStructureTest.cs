// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Arc.IO;
using Tinyhand;
using Tinyhand.Tree;
using Xunit;

namespace XUnitTest.Tests;

[Flags]
public enum TextFlags
{
    None = 0,
    First = 1,
    Second = 2,
}

public enum TextWords
{
    none,
    @null,
    @true,
    required,
}

[TinyhandObject(ImplicitMemberNameAsKey = true, EnumAsString = true)]
public partial class TextEnumClass
{
    public TextFlags Flags { get; set; }

    public TextWords Word { get; set; }

    public int After { get; set; }
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class TextInnerClass
{
    public int A { get; set; }

    public int B { get; set; }
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class TextOuterClass
{
    public TextInnerClass X { get; set; } = new();

    public int Y { get; set; }

    public string Z { get; set; } = string.Empty;

    public byte[] Binary { get; set; } = [];
}

/// <summary>
/// Checks that text, syntax trees and binary data keep their structure and values in every conversion, and that errors have a position.
/// </summary>
public class TextStructureTest
{
    public static TheoryData<TinyhandComposeOption> ComposeOptions => [.. Enum.GetValues<TinyhandComposeOption>()];

    [Theory]
    [InlineData("Y = 1 /{", "Line: 1, Byte Position: 8")]
    [InlineData("\nZ = x /{0}", "Line: 2, Byte Position: 8")]
    [InlineData("\n\nY = 1, Binary = b\"AQ=\"", "Line: 3, Byte Position: 19")]
    [InlineData("Binary = b\"A\"", "Line: 1, Byte Position: 12")]
    [InlineData("\n\nZ = \"a\\uZZZZ\"", "Line: 3")]
    [InlineData("X =\n  A = 1 }\nY = 3", "Line: 2, Byte Position: 9")]
    [InlineData("Y = 1 }", "Line: 1, Byte Position: 7")]
    public void MalformedTextIsRejectedWithItsPosition(string text, string position)
    {// A FormatException, or a silently ignored rest of the text before.
        Assert.Contains(position, Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<TextOuterClass>(text)).Message);
        Assert.Contains(position, Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(text)).Message);
    }

    [Theory]
    [InlineData("a = b = 5", "Line: 1, Byte Position: 7")]
    [InlineData("Z =\nY = 3", "Line: 2, Byte Position: 3")]
    [InlineData("Z =\nY =\nX = 3", "Line: 2, Byte Position: 3")]
    public void AssignmentIsNotAKey(string text, string position)
    {// The syntax tree can express it, but binary data cannot: Z became "Y", and Y was lost.
        var element = TinyhandParser.Parse(text);
        Assert.Contains(position, Assert.Throws<TinyhandException>(() => ToBinary(element)).Message);
        Assert.Contains(position, Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<TextOuterClass>(text)).Message);
        Assert.Throws<TinyhandException>(() => ToBinary(new Assignment(new LongValue(1), new Assignment(new LongValue(2), new LongValue(3)))));
    }

    [Theory]
    [InlineData("X = {A = 1, 2}, Y = 3", "82A15882A14101C002A15903")]
    [InlineData("X = {A = , B = 2}, Y = 3", "82A15882A141C0A14202A15903")]
    [InlineData("X = {A = 1, B = }, Y = 3", "82A15882A14101A142C0A15903")]
    [InlineData("\"file\", path = \"a\", format =", "83C0A466696C65A470617468A161A6666F726D6174C0")]
    [InlineData("Y = 3, Z =", "82A15903A15AC0")]
    [InlineData("= 5", "81C005")]
    [InlineData("{1}, Y = 3", "82C09101A15903")]
    [InlineData("Y = &i32 3, &i32 Z = 4", "82A15903A15A04")]
    [InlineData("Y = &i32 3, \"note\"", "82A15903C0A46E6F7465")] // A modifier is not the missing value.
    [InlineData("&required Y = &i32 3, Z =", "82A15903A15AC0")]
    public void MissingKeysAndValuesAreNil(string text, string binary)
    {// The items after the missing one were shifted, so that they became values of other keys.
        var utf8 = Encoding.UTF8.GetBytes(text);
        Assert.Equal(binary, Convert.ToHexString(FromText(utf8, true)));
        Assert.Equal("91" + binary, Convert.ToHexString(FromText(Encoding.UTF8.GetBytes("{" + text + "}"), true)));
        Assert.Equal(binary, Convert.ToHexString(FromText(Encoding.UTF8.GetBytes("{" + text + "}"), false)));
        if (!text.Contains("&i32 3"))
        {
            Assert.Equal(binary, ToBinary(TinyhandParser.Parse(text)));
        }
    }

    [Theory]
    [InlineData("a 1, b = 2", "82A16101A16202")]
    [InlineData("a = 1, b, 2", "82A16101A16202")]
    [InlineData("a = , 1, b = 2", "82A16101A16202")]
    [InlineData("a = = 1, b = 2", "82A16101A16202")]
    public void ItemsThatCanBePairedAreKeysAndValues(string text, string binary)
    {// A missing or repeated equals sign has always been tolerated, as long as it does not shift the other items.
        Assert.Equal(binary, Convert.ToHexString(FromText(Encoding.UTF8.GetBytes(text), true)));
        Assert.Equal(binary, Convert.ToHexString(FromText(Encoding.UTF8.GetBytes("{" + text + "}"), false)));
    }

    [Fact]
    public void ObjectsIgnoreMissingKeys()
    {
        var c = TinyhandSerializer.DeserializeFromString<TextOuterClass>("X = {A = 1, 2}\n\"comment\"\nY = 3\nZ =")!;
        Assert.Equal((1, 0, 3, string.Empty), (c.X.A, c.X.B, c.Y, c.Z));

        var exception = Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<TextOuterClass>("\"comment\"\nX = {A = 1, 2}\nY = text\nZ = 1"));
        Assert.Contains("(Line:3 BytePosition:5)", exception.ToString());
        exception = Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<TextOuterClass>("\"comment\"\nX = {A = 1, 2}\nZ = 1"));
        Assert.Contains("(Line:3 BytePosition:5)", exception.ToString());

        // The missing key itself is the error.
        exception = Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<Dictionary<int, string>>("{1 = \"a\",\n  \"b\",\n  2 = \"c\"}"));
        Assert.Contains("(Line:2 BytePosition:3)", exception.ToString());
    }

    [Theory]
    [InlineData("a", 195)]
    [InlineData("{x = 1}", 489)] // A group in between does not reset the limit.
    public void NestedAssignmentsAreLimited(string item, int position)
    {// The methods that process the syntax tree are recursive, so that thousands of equals signs terminated the process.
        var element = TinyhandParser.Parse(string.Concat(Enumerable.Repeat(item + " = ", 48)) + item);
        foreach (var option in Enum.GetValues<TinyhandComposeOption>())
        {
            Assert.Equal(TinyhandComposer.Compose(element, option), TinyhandComposer.Compose((Element)element.DeepCopy(), option));
        }

        var text = "b = 1\n" + string.Concat(Enumerable.Repeat(item + " = ", 10_000)) + item;
        foreach (var options in new[] { TinyhandParserOptions.Standard, TinyhandParserOptions.ContextualInformation })
        {
            Assert.StartsWith($"Line: 2, Byte Position: {position}, ", Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(text, options)).Message);
        }

        Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<TextOuterClass>(text));
    }

    [Theory]
    [MemberData(nameof(ComposeOptions))]
    public void GroupsInArraysKeepTheirNesting(TinyhandComposeOption option)
    {
        foreach (var text in new[] { "{1}, {2}", "{1}, 2", "1, {2}, 3", "a = {{b = 1}, {b = 2}}, c = 3", "{}, 0", "{{}}, {{1}, 2}", "a = {{1, 2}, {3}}, b = {}", "{1, 2} = 3, {4, 5} = {6}" })
        {
            var element = TinyhandParser.Parse(text);
            var composed = TinyhandComposer.ComposeToString(element, option);
            Assert.Equal(ToBinary(element), ToBinary(TinyhandParser.Parse(composed)));
        }
    }

    [Theory]
    [MemberData(nameof(ComposeOptions))]
    public void GroupsAsMapKeysRoundTrip(TinyhandComposeOption option)
    {
        var options = TinyhandSerializerOptions.ConvertToString with { Compose = option };
        var map = new Dictionary<(int, int), int> { [(1, 2)] = 3, [(4, 5)] = 6 };
        Assert.Equal(map, TinyhandSerializer.DeserializeFromString<Dictionary<(int, int), int>>(TinyhandSerializer.SerializeToString(map, options), options));
        var map2 = new Dictionary<(int, string), List<int>> { [(1, "a")] = [1, 2], [(4, "b")] = [] };
        Assert.Equal(map2, TinyhandSerializer.DeserializeFromString<Dictionary<(int, string), List<int>>>(TinyhandSerializer.SerializeToString(map2, options), options));
    }

    [Theory]
    [MemberData(nameof(ComposeOptions))]
    public void EnumNamesThatAreNotIdentifiersAreQuoted(TinyhandComposeOption option)
    {// "First, Second" was written without quotes, so Second became a separate item and After was lost.
        var options = TinyhandSerializerOptions.ConvertToString with { Compose = option };
        foreach (var flags in new[] { TextFlags.None, TextFlags.First, TextFlags.First | TextFlags.Second, (TextFlags)8, (TextFlags)(-5) })
        {
            foreach (var word in Enum.GetValues<TextWords>())
            {
                var c = new TextEnumClass { Flags = flags, Word = word, After = 7 };
                Check(c, TinyhandSerializer.DeserializeFromString<TextEnumClass>(TinyhandSerializer.SerializeToString(c, options), options)!);

                TinyhandTreeConverter.FromBinaryToElement(TinyhandSerializer.Serialize(c), out var element, TinyhandSerializerOptions.Standard);
                Check(c, TinyhandSerializer.DeserializeFromElement<TextEnumClass>(TinyhandParser.Parse(TinyhandComposer.Compose(element, option)))!);
            }
        }

        static void Check(TextEnumClass expected, TextEnumClass actual)
        {
            Assert.Equal(expected.Flags, actual.Flags);
            Assert.Equal(expected.Word, actual.Word);
            Assert.Equal(expected.After, actual.After);
        }
    }

    [Fact]
    public void ModifiersHaveNoBinaryRepresentation()
    {
        const string Text = "X = {A = 1}, &i32 Y = 2, Z = \"z\"";
        var c = TinyhandSerializer.DeserializeFromElement<TextOuterClass>(TinyhandParser.Parse(Text))!;
        Assert.Equal((1, 2, "z"), (c.X.A, c.Y, c.Z));
        foreach (var option in Enum.GetValues<TinyhandComposeOption>())
        {
            var composed = TinyhandComposer.ComposeToString(TinyhandParser.Parse("X = {&i32 A = 1, B = 5} // c\n&i32 Y = 2", TinyhandParserOptions.ContextualInformation), option);
            c = TinyhandSerializer.DeserializeFromString<TextOuterClass>(composed)!;
            Assert.Equal((1, 5, 2), (c.X.A, c.X.B, c.Y));
        }
    }

    [Theory]
    [InlineData("Y = \"text\"", "Line:1 BytePosition:5")]
    [InlineData("Y = 1\nZ = \"a\"\nX = 5", "Line:3 BytePosition:5")]
    public void TheLastElementHasAPosition(string text, string position)
        => Assert.Contains(position, Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromElement<TextOuterClass>(TinyhandParser.Parse(text))).ToString());

    [Fact]
    public void AssignmentSidesCanBeMoved()
    {
        var assignment = new Assignment(new LongValue(1), new LongValue(2));
        var right = assignment.RightElement;
        assignment.LeftElement = right;
        Assert.Same(right, assignment.LeftElement);
        Assert.Null(assignment.RightElement);
        Assert.Same(assignment, right!.Parent);

        assignment.RightElement = right;
        Assert.Same(right, assignment.RightElement);
        Assert.Null(assignment.LeftElement);
    }

    [Fact]
    public void CommentsDoNotSwallowTheNextElement()
    {
        var group = (Group)TinyhandParser.Parse("a = 1 // trailing", TinyhandParserOptions.ContextualInformation);
        group.Add(new Assignment(new IdentifierValue(false, "b"u8.ToArray()), new LongValue(2)));
        var composed = TinyhandComposer.Compose(group, TinyhandComposeOption.UseContextualInformation);
        Assert.Equal(2, ((Group)TinyhandParser.Parse(composed)).ElementList.Count);
    }

    [Theory]
    [InlineData("// header\n{\n  a = 1\n}\n// footer\n")]
    [InlineData("a = 1 # c")]
    [InlineData("x = {\n  a\n  = 1\n}")]
    [InlineData("a = {/* b\n */}, c = 1")]
    [InlineData("// only a comment\n")]
    [InlineData("{a = 1, /* b\u2028*/b = 2}")] // Every line break ends the line, so that the comment would count as the indentation of the next element.
    [InlineData("x = {a = 1, /* b\u2029 */ c = 2}")]
    [InlineData("x = {/*\u2028w*/ a = 1}")]
    [InlineData("/*\u2028w*/ a = 1")]
    [InlineData("a =\n  1, 2 /* b")] // Closed by the end of the text.
    [InlineData("+ /* b")]
    [InlineData("+ /*/")]
    public void ContextualCompositionIsStable(string text)
    {
        var element = TinyhandParser.Parse(text, TinyhandParserOptions.ContextualInformation);
        var first = TinyhandComposer.ComposeToString(element, TinyhandComposeOption.UseContextualInformation);
        var element2 = TinyhandParser.Parse(first, TinyhandParserOptions.ContextualInformation);
        Assert.Equal(ToBinary(element), ToBinary(element2));
        Assert.Equal(first, TinyhandComposer.ComposeToString(element2, TinyhandComposeOption.UseContextualInformation));
        foreach (var comment in new[] { "header", "footer", "# c", "/* b", "only a comment" })
        {
            Assert.Equal(text.Contains(comment), first.Contains(comment));
        }
    }

    [Fact]
    public void DeepCopyOfManyCommentsDoesNotExhaustTheStack()
    {// One recursion per comment or line feed terminated the process.
        var element = TinyhandParser.Parse("a = 1" + new string('\n', 200_000) + "b = 2", TinyhandParserOptions.ContextualInformation);
        var copy = (Element)element.DeepCopy();
        Assert.Equal(
            TinyhandComposer.Compose(element, TinyhandComposeOption.UseContextualInformation),
            TinyhandComposer.Compose(copy, TinyhandComposeOption.UseContextualInformation));
    }

    [Fact]
    public void LargeUnsignedValuesAreTrue()
    {
        Assert.True(new ULongValue(ulong.MaxValue).IsTrue());
        Assert.False(new ULongValue(ulong.MaxValue).IsFalse());
        Assert.True(new ULongValue(0).IsFalse());
    }

    [Fact]
    public void TopLevelTextStartingWithAByteOrderMarkCharacterRoundTrips()
    {
        var map = new Dictionary<string, int> { ["\uFEFFab"] = 1 };
        Assert.Equal(map, TinyhandSerializer.DeserializeFromString<Dictionary<string, int>>(TinyhandSerializer.SerializeToString(map)));
        var c = "\uFEFFab"u8.ToArray();
        byte[] binary = [0x81, (byte)(0xA0 + c.Length), .. c, 1];
        Assert.Equal(binary, FromText(ToText(binary, TinyhandSerializerOptions.ConvertToString, true), true));
    }

    [Theory]
    [MemberData(nameof(ComposeOptions))]
    public void SeveralTopLevelValuesAreSeparated(TinyhandComposeOption option)
    {
        foreach (byte[] binary in new byte[][] { [1, 2, 0xA1, 0x61], [0xC3, 0xC2], [0x92, 1, 2, 0x91, 3, 0x80, 4], [0x81, 0xA1, 0x61, 1, 0xA1, 0x62] })
        {
            Assert.Equal(Convert.ToHexString(binary).Replace("80", "90"), Convert.ToHexString(FromText(ToText(binary, TinyhandSerializerOptions.ConvertToString with { Compose = option }, false), false)));
        }
    }

    [Theory]
    [MemberData(nameof(ComposeOptions))]
    public void RandomTreesKeepTheirMeaning(TinyhandComposeOption option)
    {
        var random = new Random(20261224);
        var options = TinyhandSerializerOptions.ConvertToString with { Compose = option };
        for (var i = 0; i < 400; i++)
        {
            var root = CreateGroup(random, 0);
            root.Add(root.ElementList.Count > 0 && root.ElementList[0] is Assignment ? new Assignment(new IdentifierValue(false, "last"u8.ToArray()), CreateGroup(random, 1)) : new LongValue(i));
            root.Add(root.ElementList[0] is Assignment ? new Assignment(CreateGroup(random, 1), new LongValue(i)) : CreateGroup(random, 1));

            // Tree -> text -> tree
            var binary = ToBinary(root);
            var composed = TinyhandComposer.Compose(root, option);
            Assert.True(binary == ToBinary(TinyhandParser.Parse(composed)), Encoding.UTF8.GetString(composed));

            // Binary -> text -> binary, and binary -> tree
            var bytes = Convert.FromHexString(binary);
            Assert.Equal(binary, Convert.ToHexString(FromText(ToText(bytes, options, true), true)));
            Assert.Equal(binary, Convert.ToHexString(FromText(ToText(bytes, options, false), false)));
            TinyhandTreeConverter.FromBinaryToElement(bytes, out var element, TinyhandSerializerOptions.Standard);
            Assert.Equal(binary, ToBinary(element));
        }
    }

    private static readonly string[] Strings = [string.Empty, "a b", "null", "1", "\"\\\t\n", "//", "=", "key", "日本"];

    private static Group CreateGroup(Random random, int depth)
    {
        var group = new Group();
        var isMap = random.Next(2) == 0;
        var count = random.Next(depth == 0 ? 1 : 0, random.Next(10) == 0 ? 20 : 4);
        for (var i = 0; i < count; i++)
        {
            group.Add(isMap ? new Assignment(CreateValue(random, depth + 1), CreateValue(random, depth + 1)) : CreateValue(random, depth + 1));
        }

        return group;
    }

    private static Element CreateValue(Random random, int depth) => random.Next(depth < 4 ? 11 : 8) switch
    {
        0 => new LongValue(random.Next(-1000, 1000)),
        1 => new DoubleValue(random.Next(-10, 10) + 0.5),
        2 => new BoolValue(random.Next(2) == 0),
        3 => new NullValue(),
        4 => new BinaryValue([.. Enumerable.Range(0, random.Next(5)).Select(x => (byte)x)]),
        5 => new IdentifierValue(false, "name"u8.ToArray()),
        6 => new StringValue(Strings[random.Next(Strings.Length)]),
        7 => new ULongValue(ulong.MaxValue - (ulong)random.Next(10)),
        _ => CreateGroup(random, depth),
    };

    private static string ToBinary(Element element)
    {
        TinyhandTreeConverter.FromElementToBinary(element, out var binary, TinyhandSerializerOptions.Standard);
        return Convert.ToHexString(binary);
    }

    private static byte[] ToText(byte[] binary, TinyhandSerializerOptions options, bool omitTopLevelBracket)
    {
        var writer = TinyhandRawWriter.CreateFromBytePool();
        try
        {
            TinyhandTreeConverter.FromBinaryToUtf8(binary, ref writer, options, omitTopLevelBracket);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static byte[] FromText(byte[] utf8, bool omitTopLevelBracket)
    {
        var writer = Tinyhand.IO.TinyhandWriter.CreateFromBytePool();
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
}
