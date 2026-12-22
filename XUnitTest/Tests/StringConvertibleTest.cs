// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using Arc;
using Arc.Crypto;
using Xunit;

namespace Tinyhand.Tests;

[TinyhandObject]
public partial class StringConvertibleTestClass : IStringConvertible<StringConvertibleTestClass>, IEquatable<StringConvertibleTestClass>
{// @Base64.Url(Byte16)
    public static int MaxStringLength
        => 23;

    [Key(0)]
    public byte[] Byte16 { get; set; } = [];

    public static bool TryParse(ReadOnlySpan<char> source, out StringConvertibleTestClass? instance, out int charsRead, IConversionOptions? conversionOptions = default)
    {
        instance = null;
        charsRead = 0;
        if (source.Length < MaxStringLength ||
            source[0] != '@')
        {
            return false;
        }

        source = source.Slice(1);
        var byteArray = new byte[FastBase64Url.GetDecodedLength(source)];
        FastBase64Url.Decode(source, byteArray);
        if (byteArray.Length != 16)
        {
            return false;
        }

        instance = new();
        instance.Byte16 = byteArray;
        charsRead = source.Length + 1;
        return true;
    }

    public bool Equals(StringConvertibleTestClass? other)
    {
        if (other == null)
        {
            return false;
        }

        return this.Byte16.SequenceEqual(other.Byte16);
    }

    int IStringConvertible<StringConvertibleTestClass>.GetStringLength()
        => MaxStringLength;

    bool IStringConvertible<StringConvertibleTestClass>.TryFormat(Span<char> destination, out int charsWritten, IConversionOptions? conversionOptions)
    {
        if (destination.Length < MaxStringLength)
        {
            charsWritten = 0;
            return false;
        }

        destination[0] = '@';
        destination = destination.Slice(1);
        charsWritten = FastBase64Url.Encode(this.Byte16, destination);
        if (charsWritten < 0)
        {
            charsWritten = 0;
            return false;
        }

        charsWritten++;
        return true;
    }
}

[TinyhandObject]
public partial class StringConvertibleTestClass2
{
    [Key("Class1")]
    public StringConvertibleTestClass Class1 { get; set; } = new();

    [MemberNameAsKey]
    public StringConvertibleTestClass? Class2 { get; set; } = new();

    // [MemberNameAsKey(ConvertToString = true)]
    // TestRecord Class3 { get; set; } = new();
}

[TinyhandObject]
public partial class StringConvertibleTestClass3
{
    [Key(0)]
    public StringConvertibleTestClass[] Array { get; set; } = [];

    [Key(1)]
    public List<StringConvertibleTestClass> List { get; set; } = new();
}

[TinyhandObject(AddAlternateKey = true)]
public partial record StringConvertibleTestClass4
{
    [Key(0)]
    public string Code { get; init; } = string.Empty;

    [Key(1)]
    public string LongKeyKeyKey { get; init; } = string.Empty;
}

public class StringConvertibleTest
{
    [Fact]
    public void Test5()
    {
        var options = TinyhandSerializerOptions.ConvertToStrictString;

        var tc = new StringConvertibleTestClass();
        tc.Byte16 = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16,];
        var st = tc.ConvertToString();
        StringConvertibleTestClass.TryParse(st, out var tc2, out var read);
        tc.Equals(tc2).IsTrue();
        var st2 = TinyhandSerializer.SerializeToString(tc, options);

        tc2 = TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<StringConvertibleTestClass>(st, options);
        tc.Equals(tc2).IsTrue();
        tc2 = TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<StringConvertibleTestClass>(st2, options);
        tc.Equals(tc2).IsTrue();

        var typeIdentifier = TinyhandTypeIdentifier.GetTypeIdentifier<StringConvertibleTestClass>();
        tc2 = (StringConvertibleTestClass)TinyhandTypeIdentifier.TryParseOrDeserializeFromString(typeIdentifier, st, options);
        tc.Equals(tc2).IsTrue();
        tc2 = (StringConvertibleTestClass)TinyhandTypeIdentifier.TryParseOrDeserializeFromString(typeIdentifier, st2, options);
        tc.Equals(tc2).IsTrue();
    }

    [Fact]
    public void Test4()
    {
        var options = TinyhandSerializerOptions.ConvertToStrictString;
        var tc = new StringConvertibleTestClass4() with { Code = "AB", };
        var st = TinyhandSerializer.SerializeToString(tc, options);
        var tc2 = TinyhandSerializer.DeserializeFromString<StringConvertibleTestClass4>(st, options);
        tc2.Code.Is(tc.Code);
        tc2 = TinyhandSerializer.DeserializeFromString<StringConvertibleTestClass4>("{Member1=2, Member2=\"3\", Code=\"AB\"}", options);
        tc2.Code.Is(tc.Code);
    }

    [Fact]
    public void Test1()
    {
        var tc = new StringConvertibleTestClass();
        tc.Byte16 = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16,];
        var st = tc.ConvertToString();
        StringConvertibleTestClass.TryParse(st, out var tc2, out var read);
        read.Is(st.Length);

        var tc3 = new StringConvertibleTestClass2();
        tc3.Class1 = tc2!;
        tc3.Class2 = tc2!;
        st = TinyhandSerializer.SerializeToString(tc3);
        var list = st.Replace("\r\n", "\n").Split(['\n', '\r',]);
        list[0].Is("Class1=\"@AQIDBAUGBwgJCgsMDQ4PEA\"");
        list[1].Is("Class2=\"@AQIDBAUGBwgJCgsMDQ4PEA\"");

        var tc4 = TinyhandSerializer.DeserializeFromString<StringConvertibleTestClass2>(st);
        tc4.Class1.Byte16.SequenceEqual(tc3.Class1.Byte16).IsTrue();
        tc4.Class2.Byte16.SequenceEqual(tc3.Class2.Byte16).IsTrue();

        var tc5 = new StringConvertibleTestClass3();
        tc5.Array = [tc, tc2!,];
        tc5.List = [tc, tc2!,];
        st = TinyhandSerializer.SerializeToString(tc5, TinyhandSerializerOptions.ConvertToSimpleString);
        var tc6 = TinyhandSerializer.DeserializeFromString<StringConvertibleTestClass3>(st);
        tc6.Array.SequenceEqual(tc5.Array).IsTrue();
        tc6.List.SequenceEqual(tc5.List).IsTrue();
    }
}
