// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;
using Tinyhand;
using Tinyhand.IO;
using Tinyhand.Tree;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Reads the first item of its group only.
/// </summary>
[TinyhandObject]
public partial class FirstItemClass : ITinyhandSerializable<FirstItemClass>
{
    [IgnoreMember]
    public int Value { get; set; }

    static void ITinyhandSerializable<FirstItemClass>.Serialize(ref TinyhandWriter writer, scoped ref FirstItemClass? value, TinyhandSerializerOptions options)
    {
        writer.WriteArrayHeader(1);
        writer.Write(value!.Value);
    }

    static void ITinyhandSerializable<FirstItemClass>.Deserialize(ref TinyhandReader reader, scoped ref FirstItemClass? value, TinyhandSerializerOptions options)
    {
        reader.ReadArrayHeader();
        value = new() { Value = reader.ReadInt32() };
    }
}

/// <summary>
/// A mistake in the text is reported with its position. The values behind it were lost without an error before.
/// </summary>
public class TextMistakeTest
{
    private const string Item = "Every item of this group must be \"key = value\". ";
    private const string Key = "The key in front of the equals sign is missing.";
    private const string Value = "The value after the equals sign is missing.";
    private const string Assignment = "An assignment cannot be a key or a value. ";
    private const string DoubleEquals = "Invalid Tinyhand syntax: double equals (==).";
    private const string Brace = "Open brace without a matching close brace.";
    private const string Values = "The text has more than one value. ";

    [Theory]
    [InlineData("Z = my server", 1, 8, Item)] // Missing quotation marks.
    [InlineData("Z = my big server\nY = 3", 1, 8, Item)]
    [InlineData("Y = 3\nZ = \"\"\"a\nb\"\"\" c", 3, 6, Item)]
    [InlineData("Y = 5,000", 1, 7, Item)]
    [InlineData("Y = 5 ; five", 1, 9, Item)]
    [InlineData("Z = \"a\"\nY : 5", 2, 1, Item)] // Missing equals signs.
    [InlineData("Z = \"a\"\nY: 5", 2, 1, Item)]
    [InlineData("Z \"a\"\nY = 5", 1, 1, Item)]
    [InlineData("Y = 5, Z \"a\"", 1, 8, Item)]
    [InlineData("X {A = 1}, Y = 5", 1, 1, Item)]
    [InlineData("[X]\nY = 5", 1, 1, Item)]
    [InlineData("Binary = 1, 2\nY = 3", 1, 13, Item)] // Missing braces.
    [InlineData("{Y = 3}\nZ = \"a\"", 1, 1, Item)]
    [InlineData("  Y = 3\nZ = \"a\"", 1, 3, Item)] // Wrong indentation.
    [InlineData("/* c */ Y = 3\nZ = \"a\"", 1, 9, Item)]
    [InlineData("Z = \"a\"\n  Y = 3", 2, 3, Item)]
    [InlineData("X = {\n    A = 1\n  B = 2\n}", 2, 5, Item)]
    [InlineData("X = {A = 1, 2}, Y = 3", 1, 13, Item)] // Nested groups.
    [InlineData("X = {1, B = 2}", 1, 6, Item)]
    [InlineData("X =\n  A = 1\n  2\nY = 3", 3, 3, Item)]
    [InlineData("\"file\", path = \"a\", format =", 1, 1, Item)]
    [InlineData("Y = &i32 3, \"note\"", 1, 13, Item)] // A modifier is not an item.
    [InlineData("&required Y = &i32 3, Z =", 1, 25, Value)]
    [InlineData("Y = 3, Z =", 1, 10, Value)]
    [InlineData("Y = , Z = \"a\"", 1, 3, Value)]
    [InlineData("X = {A = , B = 2}, Y = 3", 1, 8, Value)]
    [InlineData("X = {A = 1, B = }, Y = 3", 1, 15, Value)]
    [InlineData("Z =\nY = 3", 2, 3, Assignment)]
    [InlineData("Y = Z = 5", 1, 7, Assignment)]
    [InlineData("= 5", 1, 1, Key)]
    [InlineData("Y = 3, = 5", 1, 8, Key)]
    [InlineData("X = {= 1}", 1, 6, Key)]
    [InlineData("Y == 5", 1, 4, DoubleEquals)]
    [InlineData("Y = = 5", 1, 5, DoubleEquals)]
    public void ItemsWithoutAKeyOrAValueAreRejected(string text, int line, int position, string message)
    {
        CheckError(line, position, message, () => FromText(text, true));
        CheckError(line, position, message, () => FromText(text, false));
        CheckError(line, position, message, () => TinyhandSerializer.DeserializeFromString<TextOuterClass>(text));
        CheckError(line, position, message, () => TinyhandSerializer.DeserializeFromString<Dictionary<string, int>>(text));
        CheckError(line, position, message, () => TinyhandTreeConverter.GetTextPositionFromBinaryPosition(Encoding.UTF8.GetBytes(text), 0, true));
        Assert.Null(TinyhandTypeIdentifier.TryDeserializeFromString(TinyhandTypeIdentifier.GetTypeIdentifier<TextOuterClass>(), text));

        if (!text.Contains('&'))
        {// The parser keeps the modifiers.
            CheckError(line, position, message, () => TinyhandSerializer.DeserializeFromElement<TextOuterClass>(TinyhandParser.Parse(text)));
        }

        if (!text.Contains('\n'))
        {
            CheckError(line, position + 1, message, () => FromText("{" + text + "}", false));
            CheckError(line, position + 5, message, () => TinyhandSerializer.DeserializeFromString<TextOuterClass>("X = {" + text + "}"));
        }
    }

    [Theory]
    [InlineData("Y = &i32 3, &i32 Z = 4", "82A15903A15A04")] // Modifiers are ignored.
    [InlineData("a = , 1; b\n= 2", "82A16101A16202")] // Separators end neither the key nor the value.
    [InlineData("{1, 2} = {3 = 4}, {} = {}", "829201028103049090")]
    [InlineData("a = 1 // 2 }\nb = \"= {\" /* = 3 { */", "82A16101A162A33D207B")]
    [InlineData("a b, 1 {2}\n{c = 3}", "95A161A162019102" + "81A16303")] // Without an equals sign, the items are values.
    public void CompleteItemsAreAccepted(string text, string binary)
        => Assert.Equal(binary, Convert.ToHexString(FromText(text, true)));

    [Theory]
    [InlineData("{", 1, 1)]
    [InlineData("X = {A = 1", 1, 5)]
    [InlineData("Y = 3, X = {A = 1, B = {}", 1, 12)]
    [InlineData("X = {\n  A = 1\n\n  B = 2\n", 1, 5)]
    [InlineData("X = {A = {1}\n  Y = 3 }\nZ = {", 3, 5)]
    [InlineData("X =\n  A = {\n    B =\n      C = 1", 2, 7)] // The end of the text closes the indented groups only.
    [InlineData("X = {\n  A =\n    B = {\n      C =\n        D = 1", 3, 9)]
    [InlineData("Z = {\"}\"", 1, 5)] // A brace in a string or in a comment is not a brace.
    [InlineData("Z = { // }", 1, 5)]
    [InlineData("Z = {1 /* } */", 1, 5)]
    public void OpenBracesAreRejected(string text, int line, int position)
    {
        CheckError(line, position, Brace, () => FromText(text, true));
        CheckError(line, position, Brace, () => FromText(text, false));
        CheckError(line, position, Brace, () => TinyhandParser.Parse(text));
        CheckError(line, position, Brace, () => TinyhandParser.Parse(text, TinyhandParserOptions.ContextualInformation));
        CheckError(line, position, Brace, () => TinyhandSerializer.DeserializeFromString<TextOuterClass>(text));
        CheckError(line, position, Brace, () => TinyhandSerializer.DeserializeFromString<int[]>(text, TinyhandSerializerOptions.ConvertToString with { Security = TinyhandSecurity.UntrustedData }));
    }

    [Fact]
    public void TextAfterTheValueIsRejected()
    {
        Check<string>("my server", 1, 4);
        Check<string>("a = \"b\"", 1, 5);
        Check<int>("5\n\n6", 3, 1);
        Check<int[]>("{1, 2}, 3", 1, 9);
        Check<int[]>("{1, 2} {3}", 1, 8);
        Check<Dictionary<string, int>>("{a = 1}\n/* {b = 2} */ {c = 3}", 2, 15);
        Check<TextInnerClass>("{A = 1}, {A = 2}", 1, 10);

        var options = TinyhandSerializerOptions.ConvertToStrictString;
        CheckError(1, 9, Values, () => TinyhandSerializer.DeserializeObjectFromUtf8<TextInnerClass>("{A = 1} 5"u8, options));

        // Comments and separators are not values.
        Assert.Equal([1, 2], TinyhandSerializer.DeserializeFromString<int[]>("// {0}\n{1, 2}; // 3\n/* 4 */ ,\n")!);
        Assert.Equal("my server", TinyhandSerializer.DeserializeFromString<string>("\"my server\"\n"));
        Assert.Equal(1, TinyhandSerializer.DeserializeObjectFromUtf8<TextInnerClass>("{A = 1} # 5"u8, options)!.A);

        // Items of the value that the type does not read are not text after the value.
        Assert.Equal(1, TinyhandSerializer.DeserializeFromString<FailingClass>("1, 2")!.Value);
        Assert.Equal(1, TinyhandSerializer.DeserializeFromString<FailingClass>("{1, 2}", options)!.Value);
        Assert.Equal(1, TinyhandSerializer.DeserializeFromString<FirstItemClass>("{1, 2}")!.Value);
        Check<FailingClass>("{1, 2} 3", 1, 8);
        Check<FirstItemClass>("{1, 2} 3", 1, 8);
        Assert.Equal(1, TinyhandSerializer.DeserializeObjectFromUtf8<FirstItemClass>("{1, 2}"u8)!.Value);
        CheckError(1, 8, Values, () => TinyhandSerializer.DeserializeObjectFromUtf8<FirstItemClass>("{1, 2} 3"u8));

        static void Check<T>(string text, int line, int position)
        {
            var options = TinyhandSerializerOptions.ConvertToStrictString;
            CheckError(line, position, Values, () => TinyhandSerializer.DeserializeFromString<T>(text, options));
            CheckError(line, position, Values, () => TinyhandSerializer.DeserializeFromUtf8<T>(Encoding.UTF8.GetBytes(text), options with { Security = TinyhandSecurity.UntrustedData }));
        }
    }

    private static void CheckError(int line, int position, string message, Func<object?> function)
        => Assert.StartsWith($"Line: {line}, Byte Position: {position}, {message}", Assert.Throws<TinyhandException>(function).Message);

    private static byte[] FromText(string text, bool omitTopLevelBracket)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            TinyhandTreeConverter.FromUtf8ToBinary(Encoding.UTF8.GetBytes(text), ref writer, omitTopLevelBracket);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }
}
