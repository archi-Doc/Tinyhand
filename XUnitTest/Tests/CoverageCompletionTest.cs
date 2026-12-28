// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Arc.Collections;
using Arc.IO;
using MessagePack.LZ4;
using Tinyhand;
using Tinyhand.Formatters;
using Tinyhand.IO;
using Tinyhand.Tests;
using Tinyhand.Tree;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// The tokens of Tinyhand text, the positions of errors, and the syntax tree: the cases that no other test reaches.
/// </summary>
public class TextCoverageTest
{
    // Written out, so that neither a name nor its value can change unnoticed.
    private static readonly (string Name, TinyhandModifierType Type)[] Modifiers =
    [
        ("bool", TinyhandModifierType.Bool),
        ("i32", TinyhandModifierType.I32),
        ("i64", TinyhandModifierType.I64),
        ("u32", TinyhandModifierType.U32),
        ("u64", TinyhandModifierType.U64),
        ("single", TinyhandModifierType.Single),
        ("double", TinyhandModifierType.Double),
        ("string", TinyhandModifierType.String),
        ("key", TinyhandModifierType.Key),
        ("array", TinyhandModifierType.Array),
        ("map", TinyhandModifierType.Map),
        ("required", TinyhandModifierType.Required),
        ("optional", TinyhandModifierType.Optional),
    ];

    [Fact]
    public void EveryModifierIsRecognized()
    {
        Assert.Equal(Enum.GetValues<TinyhandModifierType>().Where(static x => x != TinyhandModifierType.None), Modifiers.Select(static x => x.Type));
        foreach (var (name, type) in Modifiers)
        {
            var text = Encoding.UTF8.GetBytes($"&{name} x");
            var reader = new TinyhandUtf8Reader(text);
            Assert.True(reader.Read());
            Assert.Equal((TinyhandAtomType.Modifier, type, name), (reader.AtomType, reader.ValueModifierType, reader.ValueString));
            Assert.True(reader.Read());
            Assert.Equal((TinyhandAtomType.Identifier, "x"), (reader.AtomType, reader.ValueString));
            Assert.False(reader.Read());

            // The parser keeps the modifier, and the conversion to binary data ignores it.
            Assert.Equal(name, Assert.IsType<Modifier>(Assert.IsType<Group>(TinyhandParser.Parse(text)).ElementList[0]).Utf16);
            Assert.Equal("A178", Convert.ToHexString(ToBinary(text)));
        }
    }

    [Theory]
    [InlineData("&unknown x")]
    [InlineData("&I32 x")] // The names are written in lowercase letters.
    [InlineData("&none x")] // TinyhandModifierType.None is not a modifier.
    [InlineData("& i32")]
    public void UnknownModifierIsRejected(string text)
    {
        const string Message = "Line: 1, Byte Position: 1, Unexpected character \"&\".";
        var utf8 = Encoding.UTF8.GetBytes(text);
        Assert.Equal(Message, Assert.Throws<TinyhandException>(() => new TinyhandUtf8Reader(utf8).Read()).Message);
        Assert.Equal(Message, Assert.Throws<TinyhandException>(() => ToBinary(utf8)).Message);
    }

    [Fact]
    public void PublicConstantsHaveTheDocumentedText()
    {
        // The library itself does not use these two.
        Assert.Equal(":", Encoding.UTF8.GetString(TinyhandConstants.ColonSpan));
        Assert.Equal(" = ", Encoding.UTF8.GetString(TinyhandConstants.AssignmentSpan));
        Assert.Equal("81A161C3", Convert.ToHexString(ToBinary([.. "a"u8, .. TinyhandConstants.AssignmentSpan, .. TinyhandConstants.TrueSpan])));
    }

    [Theory]
    [InlineData("-.")] // A token that consists only of digits, signs, ".", and "e" is a number, not an identifier.
    [InlineData("+.")]
    [InlineData("-e")]
    [InlineData("1.2.3")]
    [InlineData("1-2")]
    public void InvalidNumberIsRejected(string token)
    {
        var utf8 = Encoding.UTF8.GetBytes("a = " + token);
        var message = $"Line: 1, Byte Position: 5, \"{token}\" is not a valid number.";
        Assert.Equal(message, Assert.Throws<TinyhandException>(() => ToBinary(utf8)).Message);
        Assert.Equal(message, Assert.Throws<TinyhandException>(() => TinyhandParser.Parse(utf8)).Message);
    }

    [Fact]
    public void ErrorAfterEveryKindOfValueIsReportedWithItsPosition()
    {
        // After an error, the text is read again to find the position, and this pass skips all the values before it.
        const string Text = "a = 1\nb = 18446744073709551615\nc = 1.5\nd = null\ne = true\nf = false\ng = b\"AQID\"\nh = \"s\"\ni = @x\nj = {1, 2}\nk = ";
        var valid = ToBinary(Encoding.UTF8.GetBytes(Text + "2"));
        Assert.Equal(
            "8B" + "A16101" + "A162CFFFFFFFFFFFFFFFFF" + "A163CB3FF8000000000000" + "A164C0" + "A165C3" + "A166C2" + "A167C403010203" + "A168A173" + "A169A24078" + "A16A920102" + "A16B02",
            Convert.ToHexString(valid));

        var exception = Assert.Throws<TinyhandException>(() => ToBinary(Encoding.UTF8.GetBytes(Text + "1.2.3")));
        Assert.Equal("Line: 11, Byte Position: 5, \"1.2.3\" is not a valid number.", exception.Message);
    }

    [Fact]
    public void EveryKindOfValueHasATextPosition()
    {
        string[] values = ["1", "18446744073709551615", "1.5", "null", "true", "false", "b\"AQID\"", "\"s\"", "@x", "{1, 2}", "name"];
        var utf8 = Encoding.UTF8.GetBytes(string.Concat(values.Select(static (x, i) => $"{(char)('a' + i)} = {x}\n")));
        var binary = ToBinary(utf8);
        var reader = new TinyhandReader(binary);
        Assert.Equal(values.Length, reader.ReadMapHeader());
        for (var i = 0; i < values.Length; i++)
        {
            Check(utf8, reader.Consumed, i + 1, 1);
            reader.Skip();
            Check(utf8, reader.Consumed, i + 1, 5);
            reader.Skip();
        }

        // There is no brace that belongs to the header of the array, and the header of 16 items is longer than that of 15.
        foreach (var count in new[] { 15, 16, 70_000 })
        {
            utf8 = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, count).Select(static x => $"{x % 100}\n")));
            var header = count switch { 15 => 1, 16 => 3, _ => 5 };
            Check(utf8, header, 1, 1);
            Check(utf8, header + count - 1, count, 1);
            Check(utf8, header - 1, 0, 0); // No value starts at or before the header.
        }

        static void Check(byte[] utf8, long position, int line, int bytePosition)
        {
            var result = TinyhandTreeConverter.GetTextPositionFromBinaryPosition(utf8, position, true);
            Assert.Equal((line, bytePosition), (result.LineNumber, result.BytePositionInLine));
        }
    }

    [Theory]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)] // The header of the array gets longer, and moves the positions of the elements.
    [InlineData(300)]
    [InlineData(70_000)]
    public void PositionOfAnInvalidElementDoesNotDependOnTheLengthOfTheArray(int count)
    {
        // One element per line, from line 2; one of them is not a number. The last one is not enough: a wrong position would lead to an element after the invalid one.
        foreach (var invalid in new[] { 0, count / 2, count - 1 })
        {
            var elements = string.Concat(Enumerable.Range(0, count).Select(x => x == invalid ? "  x\n" : $"  {x}\n"));
            var position = $"(Line:{invalid + 2} BytePosition:3)";
            Check<int[]>("{\n" + elements + "}", position);
            Check<TextCoverageItem>("Array = {\n" + elements + "}, Before = 1", position);
            Check<TextCoverageItem>("Array =\n" + elements + "Before = 1", position);
        }

        static void Check<T>(string text, string position)
        {
            var exception = Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<T>(text));
            Assert.EndsWith(position, exception.InnerException!.Message);
            Assert.NotNull(TinyhandSerializer.DeserializeFromString<T>(text.Replace('x', '1')));
        }
    }

    [Fact]
    public void IncompleteWhiteSpaceIsAPartOfTheToken()
    {
        // E2 80 starts U+2000 to U+200A only with a third byte from 80 to 8A. Here it is followed by an ordinary byte, which is not valid UTF-8.
        Check([0xE2, 0x80, (byte)'a'], 3);
        Check([0xE2, 0x80, (byte)' ', (byte)'b'], 2);
        Check([(byte)'a', 0xE2, 0x80, (byte)'{'], 3);
        Check([0xE2, 0x80, 0x8B], 3); // U+200B is valid, but it is not white space.
        Check([0xE3, 0x80, 0x81], 3); // U+3001 follows the ideographic space.

        static void Check(byte[] utf8, int length)
        {
            var reader = new TinyhandUtf8Reader(utf8);
            Assert.True(reader.Read());
            Assert.Equal(TinyhandAtomType.Identifier, reader.AtomType);
            Assert.Equal(utf8.AsSpan(0, length).ToArray(), reader.ValueSpan.ToArray());

            if (utf8[^1] != '{')
            {
                byte[] expected = [(byte)(0xA0 | length), .. utf8.AsSpan(0, length)];
                Assert.Equal(expected, ToBinary(utf8).AsSpan(0, length + 1).ToArray());
            }
        }
    }

    [Fact]
    public void TextTooLongForThePooledBufferIsParsed()
    {
        // A text of more than 1 MiB / 3 characters is converted to UTF-8 with an array of the exact size.
        foreach (var length in new[] { 349_500, 349_600 })
        {
            var value = string.Concat(Enumerable.Repeat("a\u00E9\u3042", length / 3));
            var group = Assert.IsType<Group>(TinyhandParser.Parse($"b = \"{value}\", c = 2"));
            Assert.True(group.ElementList[0].TryGetRightStringValue("b", out var text));
            Assert.Equal(value, text.Utf16);
            Assert.True(group.ElementList[1].TryGetRightLongValue("c", out var number));
            Assert.Equal(2, number.ValueLong);
        }
    }

    [Fact]
    public void CopyOfAnElementCreatedFromAStringIsIndependent()
    {
        // The UTF-8 text does not exist yet when the element is copied.
        Check(new Modifier("i32"), static x => x.Utf16, static x => x.Utf16 = "key", static x => x.Utf8);
        Check(new Comment([]) { Utf16 = "// c" }, static x => x.Utf16, static x => x.Utf16 = "// d", static x => x.Utf8);
        Check(new IdentifierValue(false, []) { Utf16 = "name" }, static x => x.Utf16, static x => x.Utf16 = "other", static x => x.Utf8);
        Check(new StringValue("text"), static x => x.Utf16, static x => x.Utf16 = "changed", static x => x.Utf8);

        // A comment is also copied with the element that it belongs to.
        var number = new LongValue(1) { contextualChain = new Comment([]) { Utf16 = "// c" } };
        Assert.Equal("// c", Assert.IsType<Comment>(((LongValue)number.DeepCopy()).contextualChain).Utf16);

        const string Text = "a = 1 // c\n";
        var tree = TinyhandParser.Parse(Text, TinyhandParserOptions.ContextualInformation);
        var expected = TinyhandComposer.ComposeToString(tree, TinyhandComposeOption.UseContextualInformation);
        Assert.Contains("// c", expected);
        Assert.Equal(expected, TinyhandComposer.ComposeToString((Element)tree.DeepCopy(), TinyhandComposeOption.UseContextualInformation));

        static void Check<T>(T element, Func<T, string> get, Action<T> change, Func<T, byte[]> getUtf8)
            where T : Element
        {
            var text = get(element);
            var copy = (T)element.DeepCopy();
            Assert.Equal(text, get(copy));
            change(element);
            Assert.NotEqual(text, get(element));
            Assert.Equal(text, get(copy));
            Assert.Equal(text, Encoding.UTF8.GetString(getUtf8(copy)));
        }
    }

    [Fact]
    public void OtherElementsHaveNoRightSide()
    {
        foreach (var element in new Element[] { new LongValue(1), new StringValue("a"), new Group() })
        {
            Assert.False(element.IsAssigned()); // It has no parent.
            Assert.False(element.TryGetRightGroup(out var group));
            Assert.False(element.TryGetRightStringValue(out var text));
            Assert.False(element.TryGetRightLongValue(out var number));
            Assert.False(element.TryGetRightValue(out var value));
            Assert.Equal((null, null, null, null), (group, text, number, value));
        }

        // Removing the right side clears its parent.
        var right = new LongValue(1);
        var assignment = new Assignment(new IdentifierValue(false, "a"u8.ToArray()), right);
        Assert.True(right.IsAssigned());
        assignment.RightElement = null;
        Assert.False(right.IsAssigned());
        Assert.False(assignment.TryGetRightLongValue(out _));
    }

    private static byte[] ToBinary(ReadOnlySpan<byte> utf8)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            TinyhandTreeConverter.FromUtf8ToBinary(utf8, ref writer, utf8.Contains((byte)'='));
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class TextCoverageItem
{
    public int Before { get; set; }

    public int[] Array { get; set; } = [];
}

/// <summary>
/// Binary data that no other test contains: the reader, the LZ4 decoders, and the conversion to text.
/// </summary>
public class BinaryCoverageTest
{
    private unsafe delegate int Decoder(byte* input, int inputLength, byte* output, int outputLength);

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public unsafe void MatchMustEndFiveBytesBeforeTheEndOfTheOutput(int bits)
    {
        var decode = typeof(LZ4Codec).GetMethod($"LZ4_uncompress_{bits}", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Decoder>();
        var output = new byte[128];
        foreach (var offset in new[] { 1, 3, 8, 13 }) // The decoders copy overlapping bytes in another way.
        {
            for (var match = 4; match <= 40; match++)
            {
                for (var last = 0; last <= 14; last++)
                {
                    // Literals, a match that repeats all of them, and the last literals.
                    var literals = Enumerable.Range(1, offset).Select(static x => (byte)x).ToArray();
                    var lastLiterals = Enumerable.Range(101, last).Select(static x => (byte)x).ToArray();
                    byte[] input = [(byte)((offset << 4) | Math.Min(match - 4, 15)), .. literals, (byte)offset, 0];
                    if (match >= 19)
                    {
                        input = [.. input, (byte)(match - 19)];
                    }

                    input = [.. input, (byte)(last << 4), .. lastLiterals];
                    var length = offset + match + last;

                    output.AsSpan().Fill(0xCC);
                    int result;
                    fixed (byte* source = input, target = output)
                    {
                        result = decode(source, input.Length, target + 32, length);
                    }

                    Assert.True(output.AsSpan(0, 32).IndexOfAnyExcept((byte)0xCC) < 0);
                    Assert.True(output.AsSpan(32 + length).IndexOfAnyExcept((byte)0xCC) < 0);
                    if (last < 5)
                    {// The encoder never writes such a block.
                        Assert.True(result < 0);
                    }
                    else
                    {
                        Assert.Equal(input.Length, result);
                        byte[] expected = [.. literals, .. Enumerable.Range(0, match).Select(i => literals[i % offset]), .. lastLiterals];
                        Assert.Equal(expected, output.AsSpan(32, length).ToArray());
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData("90")] // fixarray
    [InlineData("DC0000")] // array 16
    [InlineData("DD00000000")] // array 32
    public void ExtensionAfterAnEmptyArrayIsNotCompressedData(string emptyArray)
    {
        // The second value starts like the header of an LZ4 block array, but it is not an element of the array.
        const string Extension = "C7016205"; // ext 8 (98: one byte)
        foreach (var options in new[] { TinyhandSerializerOptions.ConvertToSimpleString, TinyhandSerializerOptions.ConvertToStrictString })
        {
            foreach (var security in new[] { TinyhandSecurity.TrustedData, TinyhandSecurity.UntrustedData })
            {
                var text = ToText(Convert.FromHexString(emptyArray + Extension), options with { Security = security });
                Assert.Equal("{}, " + ToText(Convert.FromHexString(Extension), options), text);
                Assert.Contains("[98,", text);
            }
        }

        // As the first element of an array, the extension is the header of compressed data. This one has a length, but no block.
        Assert.Throws<TinyhandException>(() => ToText(Convert.FromHexString("91" + Extension), TinyhandSerializerOptions.ConvertToSimpleString));
    }

    [Fact]
    public void NullOptionsOfTheTextConversionAreTheStandardLayout()
    {
        var binary = TinyhandSerializer.Serialize(new Dictionary<string, int[]> { ["a"] = [1, 2], ["b c"] = [] });
        Assert.Equal(ToText(binary, TinyhandSerializerOptions.ConvertToString), ToText(binary, null));
        Assert.NotEqual(ToText(binary, TinyhandSerializerOptions.ConvertToSimpleString), ToText(binary, null));
    }

    [Fact]
    public void EveryIntegerCodeIsReadAsAnObjectOfItsType()
    {
        var count = 0;
        for (var i = 0; i <= byte.MaxValue; i++)
        {
            var code = (byte)i;
            if (MessagePackCode.ToMessagePackType(code) != MessagePackType.Integer)
            {
                continue;
            }

            count++;
            byte[] data = [code, 0x81, 2, 3, 4, 5, 6, 7, 8];
            var (expected, length) = code switch
            {
                MessagePackCode.UInt8 => ((object)(byte)0x81, 2),
                MessagePackCode.UInt16 => ((ushort)0x8102, 3),
                MessagePackCode.UInt32 => (0x81020304U, 5),
                MessagePackCode.UInt64 => (0x8102030405060708UL, 9),
                MessagePackCode.Int8 => (unchecked((sbyte)0x81), 2),
                MessagePackCode.Int16 => (unchecked((short)0x8102), 3),
                MessagePackCode.Int32 => (unchecked((int)0x81020304), 5),
                MessagePackCode.Int64 => (unchecked((long)0x8102030405060708), 9),
                >= MessagePackCode.MinNegativeFixInt => (unchecked((sbyte)code), 1),
                _ => (code, 1),
            };

            var reader = new TinyhandReader(data);
            var value = TinyhandSerializer.Deserialize<object>(ref reader)!;
            Assert.Equal((expected.GetType(), expected, length), (value.GetType(), value, reader.Consumed));
        }

        Assert.Equal(128 + 32 + 8, count);
    }

    [Theory]
    [InlineData("C9")]
    [InlineData("C900000001")]
    public void IncompleteIdentifierIsNotReportedAsAnotherType(string hex)
    {
        // The type code of the extension is missing, so nobody can tell whether it is an identifier. Null would mean "not a string".
        var data = Convert.FromHexString(hex);
        Assert.Throws<EndOfStreamException>(() => new TinyhandReader(data).ReadStringIfPresent());
    }

    [Fact]
    public void LimitsEqualToUnrestrictedDoNotConflictWithTheLimitsOfAReader()
    {
        // The policy of a nested operation without limits is accepted, also if the limits are not the shared instance.
        var unrestricted = TinyhandSecurity.TrustedData.WithLimits(new TinyhandDeserializationLimits());
        Assert.NotSame(TinyhandDeserializationLimits.Unrestricted, unrestricted.Limits);

        var reader = new TinyhandReader([0x93, 1, 2, 3]);
        reader.ApplySecurity(TinyhandSecurity.UntrustedData.WithLimits(TinyhandDeserializationLimits.UntrustedData with { MaximumCollectionLength = 2 }));
        reader.ApplySecurity(unrestricted);
        try
        {
            reader.ReadArrayHeader();
            Assert.Fail("The first limits must stay in effect.");
        }
        catch (TinyhandException)
        {
        }

        try
        {
            reader.ApplySecurity(TinyhandSecurity.UntrustedData);
            Assert.Fail("Other limits must be rejected.");
        }
        catch (TinyhandException)
        {
        }
    }

    [Fact]
    public void NegativeLimitsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(static () => new TinyhandDeserializationLimits { MaximumInputBytes = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(static () => new TinyhandDeserializationLimits { MaximumDecompressedBytes = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(static () => new TinyhandDeserializationLimits { MaximumCollectionLength = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(static () => new TinyhandDeserializationLimits { MaximumTotalElements = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(static () => new TinyhandDeserializationLimits { MaximumTotalCollectionBytes = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(static () => new TinyhandDeserializationLimits { MaximumStringBytes = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(static () => new TinyhandDeserializationLimits { MaximumBinaryBytes = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(static () => new TinyhandDeserializationLimits { MaximumTotalPayloadBytes = -1 });
        Assert.Equal(0, new TinyhandDeserializationLimits { MaximumInputBytes = 0 }.MaximumInputBytes);
    }

    private static string ToText(byte[] binary, TinyhandSerializerOptions? options)
    {
        var writer = TinyhandRawWriter.CreateFromBytePool();
        try
        {
            TinyhandTreeConverter.FromBinaryToUtf8(binary, ref writer, options);
            return Encoding.UTF8.GetString(writer.FlushAndGetArray());
        }
        finally
        {
            writer.Dispose();
        }
    }
}

/// <summary>
/// Formatters with types, sources, and existing values that no other test uses.
/// </summary>
public class FormatterCoverageTest
{
    private static readonly TinyhandSerializerOptions Standard = TinyhandSerializerOptions.Standard;

    private static readonly TinyhandSerializerOptions Untrusted = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData };

    [Fact]
    public void EnumOfCharactersHasNoData()
    {
        // C# cannot declare an enum with the underlying type char, but the runtime supports it.
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("CoverageCompletion"), AssemblyBuilderAccess.Run);
        var builder = assembly.DefineDynamicModule("CoverageCompletion").DefineEnum("Letter", TypeAttributes.Public, typeof(char));
        builder.DefineLiteral("A", 'a');
        var method = typeof(FormatterCoverageTest).GetMethod(nameof(CheckNoData), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(builder.CreateType());
        method.CreateDelegate<Action>()();
    }

    [Fact]
    public void EmptyArrayOfObjectsIsShared()
    {
        var bytes = TinyhandSerializer.Serialize(Array.Empty<DefaultOptionsClass>());
        Assert.Equal([0x90], bytes);
        Assert.Same(Array.Empty<DefaultOptionsClass>(), TinyhandSerializer.Deserialize<DefaultOptionsClass[]>(bytes));
    }

    [Fact]
    public void ArraySegmentWithoutAnArrayCanBeCloned()
    {
        Assert.Null(TinyhandSerializer.Clone(default(ArraySegment<string>)).Array);

        string[] array = ["a", "b", "c"];
        var clone = TinyhandSerializer.Clone(new ArraySegment<string>(array, 1, 2));
        Assert.Equal(["b", "c"], clone);
        Assert.NotSame(array, clone.Array);
    }

    [Fact]
    public void DictionaryWithoutAnEqualityComparerIsReplacedByAnOrdinaryDictionary()
    {
        // A sorted dictionary has no equality comparer that the new dictionary could keep.
        var source = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["b"] = 2, ["A"] = 1 };
        var bytes = TinyhandSerializer.Serialize<IDictionary<string, int>>(source);
        foreach (var options in new[] { Standard, Untrusted })
        {
            var comparer = options.Security.GetEqualityComparer<string>();
            IDictionary<string, int>? value = source;
            var reader = new TinyhandReader(bytes);
            options.Resolver.GetFormatter<IDictionary<string, int>>().Deserialize(ref reader, ref value, options);
            Check(value);

            IReadOnlyDictionary<string, int>? readOnly = source;
            reader = new TinyhandReader(bytes);
            options.Resolver.GetFormatter<IReadOnlyDictionary<string, int>>().Deserialize(ref reader, ref readOnly, options);
            Check(readOnly);

            Check(TinyhandSerializer.Clone<IDictionary<string, int>>(source, options));
            Check(TinyhandSerializer.Clone<IReadOnlyDictionary<string, int>>(source, options));

            void Check(IEnumerable<KeyValuePair<string, int>>? result)
            {
                var dictionary = Assert.IsType<Dictionary<string, int>>(result);
                Assert.Same(comparer, dictionary.Comparer);
                Assert.Equal([new("A", 1), new("b", 2)], dictionary.ToArray());
            }
        }

        Assert.Equal(2, source.Count); // It was not cleared.
    }

    [Fact]
    public void OtherDictionaryIsReusedForTrustedDataOnly()
    {
        var data = new CoverageSortedDictionary { [2] = 20, [1] = 10 };
        var bytes = TinyhandSerializer.Serialize(data);
        var original = new CoverageSortedDictionary { [3] = 30 };
        CoverageSortedDictionary? value = original;
        var reader = new TinyhandReader(bytes);
        Standard.Resolver.GetFormatter<CoverageSortedDictionary>().Deserialize(ref reader, ref value, Standard);
        Assert.Same(original, value);
        Assert.Equal([new(1, 10), new(2, 20)], value!.ToArray());

        // An ordered dictionary with another comparer is recreated for untrusted data.
        var ordered = new OrderedDictionary<long, int> { [2] = 20, [1] = 10 };
        bytes = TinyhandSerializer.Serialize(ordered);
        var orderedOriginal = new OrderedDictionary<long, int> { [3] = 30 };
        OrderedDictionary<long, int>? orderedValue = orderedOriginal;
        reader = new TinyhandReader(bytes);
        Untrusted.Resolver.GetFormatter<OrderedDictionary<long, int>>().Deserialize(ref reader, ref orderedValue, Untrusted);
        Assert.NotSame(orderedOriginal, orderedValue);
        Assert.Equal([new(3, 30)], orderedOriginal.ToArray());
        Assert.Equal(ordered.ToArray(), orderedValue!.ToArray());
        Assert.Same(Untrusted.Security.GetEqualityComparer<long>(), orderedValue.Comparer);
    }

    [Fact]
    public void SetOfAnUnknownTypeIsRejectedForUntrustedData()
    {
        // The set does not tell how it compares its elements, so it could be attacked with colliding hashes.
        var bytes = TinyhandSerializer.Serialize(new CoverageSet { 1, 2 });
        Assert.Equal([0x92, 1, 2], bytes);
        Assert.Equal([1L, 2L], TinyhandSerializer.Deserialize<CoverageSet>(bytes)!.Order());
        var exception = Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<CoverageSet>(bytes, Untrusted));
        Assert.Contains("collision resistant", exception.InnerException!.Message);
    }

    [Fact]
    public void NilKeyOfAUtf16HashtableIsAnEmptyString()
    {
        var table = TinyhandSerializer.Deserialize<Utf16Hashtable<int>>([0x82, 0xC0, 1, 0xA1, (byte)'a', 2])!;
        Assert.Equal([1, 2], table.ToArray().Order());
        Assert.True(table.TryGetValue(string.Empty, out var value) && value == 1);
        Assert.True(table.TryGetValue("a", out value) && value == 2);
    }

    [Fact]
    public void ImmutableDictionaryOfAnotherTypeIsCloned()
    {
        // Only an ImmutableDictionary is its own copy.
        IImmutableDictionary<string, int> source = ImmutableSortedDictionary<string, int>.Empty.Add("b", 2).Add("a", 1);
        var clone = Assert.IsType<ImmutableDictionary<string, int>>(TinyhandSerializer.Clone(source));
        Assert.Equal(source.ToArray(), clone.OrderBy(static x => x.Key, StringComparer.Ordinal).ToArray());

        source = clone;
        Assert.Same(clone, TinyhandSerializer.Clone(source));

        // Untrusted data requires another comparer.
        clone = Assert.IsType<ImmutableDictionary<string, int>>(TinyhandSerializer.Clone(source, Untrusted));
        Assert.NotSame(source, clone);
        Assert.Same(Untrusted.Security.GetEqualityComparer<string>(), clone.KeyComparer);
        Assert.Equal((2, 1, 2), (clone.Count, clone["a"], clone["b"]));
    }

    [Fact]
    public void DeserializeAndReconstructKeepsOrCreatesTheValue()
    {
        // The extension methods for custom formatters.
        var existing = new DefaultOptionsClass { X = 5 };
        var value = existing;
        var reader = new TinyhandReader([0xC0]);
        Standard.DeserializeAndReconstruct(ref reader, ref value);
        Assert.Same(existing, value);
        Assert.True(reader.End);

        value = null!;
        reader = new TinyhandReader([0xC0, 0x91, 7]);
        Standard.DeserializeAndReconstruct(ref reader, ref value);
        Assert.Equal(0, value.X);
        Standard.DeserializeAndReconstruct(ref reader, ref value);
        Assert.Equal(7, value.X);
        Assert.True(reader.End);
    }

    [Fact]
    public void ParentAndKeyAreSetWithoutTheChildren()
    {
        var root = new JournalTester();
        IStructuralObject parent = new StructuralNode();
        IStructuralObject child = new StructuralNode();
        parent.SetParentAndKey(root, 2);
        Assert.Equal((root, root, 2), (parent.StructuralRoot, parent.StructuralParent, parent.StructuralKey));
        child.SetParentAndKey(parent, 1); // The root is the root of the parent.
        Assert.Equal((root, parent, 1), (child.StructuralRoot, child.StructuralParent, child.StructuralKey));

        parent.SetParentAndKey(null);
        Assert.Null(parent.StructuralRoot);
        Assert.Same(root, child.StructuralRoot); // The child is not a part of the call.
        child.SetParentAndKey(parent); // A parent without a root.
        Assert.Equal((null, parent, -1), (child.StructuralRoot, child.StructuralParent, child.StructuralKey));
    }

    [Fact]
    public void Utf8StringIsNotEqualToOtherObjects()
    {
        object text = new Utf8String("a"u8.ToArray());
        Assert.True(text.Equals(new Utf8String("a"u8.ToArray())));
        Assert.False(text.Equals(new Utf8String("b"u8.ToArray())));
        Assert.False(text.Equals("a"));
        Assert.False(text.Equals(null));
    }

    private static void CheckNoData<T>()
        where T : struct, Enum
    {
        // Nothing is written and nothing is read, so that the data around the value stays readable.
        var formatter = new GenericEnumFormatter<T>();
        var letter = Enum.Parse<T>("A");
        Assert.NotEqual(default, letter);
        Assert.Equal(letter, formatter.Clone(letter, Standard));

        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            formatter.Serialize(ref writer, letter, Standard);
            Assert.Equal(0, writer.Written);
        }
        finally
        {
            writer.Dispose();
        }

        var reader = new TinyhandReader([7]);
        var value = letter;
        formatter.Deserialize(ref reader, ref value, Standard);
        Assert.Equal(default, value); // The former value is not kept.
        Assert.Equal(0, reader.Consumed);
    }

    private sealed class StructuralNode : IStructuralObject
    {
        public IStructuralRoot? StructuralRoot { get; set; }

        public IStructuralObject? StructuralParent { get; set; }

        public int StructuralKey { get; set; }
    }
}

/// <summary>
/// The overloads with optional options use the default options, including their security policy.
/// </summary>
[Collection("SerializerDefaults")]
public class DefaultOptionsCoverageTest
{
    [Fact]
    public void MethodsWithoutOptionsUseTheDefaultOptions()
    {
        var original = TinyhandSerializer.DefaultOptions;
        try
        {
            var limits = TinyhandDeserializationLimits.UntrustedData with { MaximumStringBytes = 3, MaximumCollectionLength = 1 };
            TinyhandSerializer.DefaultOptions = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData.WithLimits(limits) };

            Assert.Equal("abc", TinyhandSerializer.DeserializeExact<string>([0xA3, .. "abc"u8]));
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeExact<string>([0xA4, .. "abcd"u8]));

            Assert.Equal(3, ReadStringConvertible([0xA3, .. "abc"u8]));
            Assert.Throws<TinyhandException>(() => ReadStringConvertible([0xA4, .. "abcd"u8]));

            Assert.Equal(7, ReadObject([0x91, 7]));
            Assert.Equal(0, ReadObject([0xC0])); // A new object with default values.
            Assert.Throws<TinyhandException>(() => ReadObject([0x92, 7, 8]));
        }
        finally
        {
            TinyhandSerializer.DefaultOptions = original;
        }

        static int ReadStringConvertible(byte[] data)
        {
            var reader = new TinyhandReader(data);
            StringLengthValue? value = null;
            TinyhandSerializer.ReadStringConvertibleOrDeserializeObject(ref reader, ref value);
            return value!.Length;
        }

        static int ReadObject(byte[] data)
        {
            var reader = new TinyhandReader(data);
            DefaultOptionsClass? value = null;
            TinyhandSerializer.DeserializeAndReconstructObject(ref reader, ref value);
            return value.X;
        }
    }
}

public sealed class CoverageSortedDictionary : SortedDictionary<int, int>
{
}

/// <summary>
/// A set that is not derived from <see cref="HashSet{T}"/>.
/// </summary>
public sealed class CoverageSet : ISet<long>
{
    private readonly HashSet<long> set = new();

    public int Count => this.set.Count;

    public bool IsReadOnly => false;

    public bool Add(long item) => this.set.Add(item);

    void ICollection<long>.Add(long item) => this.set.Add(item);

    public void Clear() => this.set.Clear();

    public bool Contains(long item) => this.set.Contains(item);

    public void CopyTo(long[] array, int arrayIndex) => this.set.CopyTo(array, arrayIndex);

    public bool Remove(long item) => this.set.Remove(item);

    public void ExceptWith(IEnumerable<long> other) => this.set.ExceptWith(other);

    public void IntersectWith(IEnumerable<long> other) => this.set.IntersectWith(other);

    public bool IsProperSubsetOf(IEnumerable<long> other) => this.set.IsProperSubsetOf(other);

    public bool IsProperSupersetOf(IEnumerable<long> other) => this.set.IsProperSupersetOf(other);

    public bool IsSubsetOf(IEnumerable<long> other) => this.set.IsSubsetOf(other);

    public bool IsSupersetOf(IEnumerable<long> other) => this.set.IsSupersetOf(other);

    public bool Overlaps(IEnumerable<long> other) => this.set.Overlaps(other);

    public bool SetEquals(IEnumerable<long> other) => this.set.SetEquals(other);

    public void SymmetricExceptWith(IEnumerable<long> other) => this.set.SymmetricExceptWith(other);

    public void UnionWith(IEnumerable<long> other) => this.set.UnionWith(other);

    public IEnumerator<long> GetEnumerator() => this.set.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
}
