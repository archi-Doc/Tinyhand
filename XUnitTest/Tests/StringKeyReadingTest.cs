// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// The generated code reads the members of a string key type in the order in which they are written, and searches the key of another entry.
/// </summary>
public class StringKeyReadingTest
{
    private static readonly TinyhandSerializerOptions Options = TinyhandSerializerOptions.Standard;

    private static readonly TinyhandSerializerOptions RejectDuplicates = Options with { Security = Options.Security.WithRejectDuplicateKeys(true) };

    [Fact]
    public void AnyOrderIsRead()
    {
        var keys = typeof(StringKeyReadingClass).GetProperties().Select(x => x.GetCustomAttribute<KeyAttribute>()?.StringKey ?? x.Name).ToArray();
        string[] unknown = [string.Empty, "A", "Id0", "Name_", new string('y', 40), new string('z', 300), "\u540D\u524D2"];
        var random = new Random(1);
        for (var i = 0; i < 500; i++)
        {
            // A mostly ordered sequence of entries, with missing, moved, repeated, and unknown keys.
            var entries = keys.Select(x => (Key: x, Value: random.Next())).ToList();
            for (var j = random.Next(8); j > 0; j--)
            {
                var index = random.Next(entries.Count);
                switch (random.Next(4))
                {
                    case 0:
                        entries.RemoveAt(index);
                        break;
                    case 1:
                        entries.Insert(random.Next(entries.Count), (unknown[random.Next(unknown.Length)], random.Next()));
                        break;
                    case 2:
                        entries.Insert(random.Next(entries.Count), (entries[index].Key, random.Next()));
                        break;
                    default:
                        (entries[0], entries[index]) = (entries[index], entries[0]);
                        break;
                }
            }

            var expected = new Dictionary<string, int>();
            var hasDuplicate = false;
            foreach (var x in entries)
            {
                hasDuplicate |= expected.ContainsKey(x.Key) && keys.Contains(x.Key);
                expected[x.Key] = x.Value; // The last value is used.
            }

            var binary = Write(entries, random.Next(2) == 0);
            Check(TinyhandSerializer.Deserialize<StringKeyReadingClass>(binary)!);
            Check(TinyhandSerializer.Deserialize<StringKeyReadingStruct>(binary));
            if (hasDuplicate)
            {
                Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<StringKeyReadingClass>(binary, RejectDuplicates));
            }
            else
            {
                Check(TinyhandSerializer.Deserialize<StringKeyReadingClass>(binary, RejectDuplicates)!);
            }

            void Check<T>(T value)
            {
                foreach (var x in typeof(T).GetProperties())
                {
                    var key = x.GetCustomAttribute<KeyAttribute>()?.StringKey ?? x.Name;
                    Assert.Equal((i, key, expected.GetValueOrDefault(key)), (i, key, (int)x.GetValue(value)!));
                }
            }
        }
    }

    [Fact]
    public void ManyMembersAreRead()
    {
        var value = new StringKeyReadingLarge();
        var properties = typeof(StringKeyReadingLarge).GetProperties();
        foreach (var x in properties)
        {
            x.SetValue(value, x.Name.GetHashCode());
        }

        Check(TinyhandSerializer.Serialize(value));
        Check(Write(properties.Select(x => (x.Name, (int)x.GetValue(value)!)).Reverse().ToList(), false));
        Check(Write(properties.Select(x => (x.Name, (int)x.GetValue(value)!)).Order().ToList(), true));

        void Check(byte[] binary)
        {
            foreach (var options in new[] { Options, RejectDuplicates })
            {
                var value2 = TinyhandSerializer.Deserialize<StringKeyReadingLarge>(binary, options);
                Assert.All(properties, x => Assert.Equal(x.GetValue(value), x.GetValue(value2)));
            }
        }
    }

    [Fact]
    public void ObjectWithoutMembersSkipsAllEntries()
    {
        var binary = Write([("a", 1), ("Id", 2)], false);
        var reader = new TinyhandReader([.. binary, 5]);
        StringKeyReadingEmpty? value = null;
        TinyhandSerializer.DeserializeObject(ref reader, ref value, Options);
        Assert.NotNull(value);
        Assert.Equal(5, reader.ReadInt32());
    }

    [Fact]
    public void IdentifierIsNotAKey()
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            writer.WriteMapHeader(1);
            writer.WriteIdentifier("Id");
            writer.Write(1);
            var binary = writer.FlushAndGetArray();
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<StringKeyReadingClass>(binary));
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Fact]
    public void KeysAreIncludedInTheLimits()
    {
        var value = new StringKeyReadingClass() { Id = 1, };
        var binary = TinyhandSerializer.Serialize(value);
        var payload = typeof(StringKeyReadingClass).GetProperties().Sum(x => Encoding.UTF8.GetByteCount(x.GetCustomAttribute<KeyAttribute>()?.StringKey ?? x.Name));

        Assert.Equal(1, Read(TinyhandDeserializationLimits.UntrustedData with { MaximumTotalPayloadBytes = payload, MaximumStringBytes = 300 }).Id);
        Assert.Throws<TinyhandException>(() => Read(TinyhandDeserializationLimits.UntrustedData with { MaximumTotalPayloadBytes = payload - 1 }));
        Assert.Throws<TinyhandException>(() => Read(TinyhandDeserializationLimits.UntrustedData with { MaximumStringBytes = 299 }));

        StringKeyReadingClass Read(TinyhandDeserializationLimits limits)
            => TinyhandSerializer.Deserialize<StringKeyReadingClass>(binary, Options with { Security = Options.Security.WithLimits(limits) })!;
    }

    [Fact]
    public void TruncatedDataIsRejected()
    {
        var binary = TinyhandSerializer.Serialize(new StringKeyReadingClass());
        for (var i = 0; i < binary.Length; i++)
        {
            Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<StringKeyReadingClass>(binary.AsSpan(0, i)));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(65_535)]
    [InlineData(65_536)]
    public void TryReadKeyReadsTheSpecifiedString(int length)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            writer.WriteString(Encoding.UTF8.GetBytes(new string('k', length)));
            var key = writer.FlushAndGetArray();

            byte[] data = [.. key, 7];
            var reader = new TinyhandReader(data);
            Assert.True(reader.TryReadKey(key));
            Assert.Equal(7, reader.ReadInt32());
            Assert.True(reader.End);
            Assert.False(reader.TryReadKey(key));

            // The reader does not move if the value is different, or incomplete.
            data[key.Length - 1]++;
            reader = new TinyhandReader(data);
            Assert.False(reader.TryReadKey(key));
            Assert.Equal(0, reader.Consumed);
            reader = new TinyhandReader(key.AsSpan(0, key.Length - 1));
            Assert.False(reader.TryReadKey(key));
            Assert.Equal(0, reader.Consumed);

            // The bytes of the string are counted, but not the header.
            Assert.True(ReadWithLimit(key, length));
            if (length > 0)
            {
                Assert.Throws<TinyhandException>(() => ReadWithLimit(key, length - 1));
            }
        }
        finally
        {
            writer.Dispose();
        }

        static bool ReadWithLimit(byte[] key, int limit)
            => new TinyhandReader(key, TinyhandSecurity.UntrustedData.WithLimits(TinyhandDeserializationLimits.UntrustedData with { MaximumTotalPayloadBytes = limit })).TryReadKey(key);
    }

    private static byte[] Write(IReadOnlyCollection<(string Key, int Value)> entries, bool longHeader)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            writer.WriteMapHeader(entries.Count);
            foreach (var x in entries)
            {
                if (longHeader)
                {// A valid header that is longer than necessary.
                    var utf8 = Encoding.UTF8.GetBytes(x.Key);
                    writer.WriteRaw([MessagePackCode.Str16, (byte)(utf8.Length >> 8), (byte)utf8.Length, .. utf8]);
                }
                else
                {
                    writer.Write(x.Key);
                }

                writer.Write(x.Value);
            }

            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class StringKeyReadingClass
{
    public const string Key40 = "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx";
    public const string Key300 = Key40 + Key40 + Key40 + Key40 + Key40 + Key40 + Key40 + "xxxxxxxxxxxxxxxxxxxx";

    public int Id { get; set; }

    public int Id2 { get; set; }

    [Key("\u540D\u524D")]
    public int Name { get; set; }

    [Key(Key40)]
    public int Long40 { get; set; }

    public int I { get; set; }

    [Key(Key300)]
    public int Long300 { get; set; }

    [Key("a\"\\b")]
    public int Escaped { get; set; }
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial struct StringKeyReadingStruct
{
    [Key(StringKeyReadingClass.Key300)]
    public int Long300 { get; set; }

    public int Id2 { get; set; }

    public int Id { get; set; }
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class StringKeyReadingEmpty
{
}

[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial class StringKeyReadingLarge
{
    public int Member0 { get; set; }

    public int Member1 { get; set; }

    public int Member2 { get; set; }

    public int Member3 { get; set; }

    public int Member4 { get; set; }

    public int Member5 { get; set; }

    public int Member6 { get; set; }

    public int Member7 { get; set; }

    public int Member8 { get; set; }

    public int Member9 { get; set; }

    public int Member10 { get; set; }

    public int Member11 { get; set; }

    public int Member12 { get; set; }

    public int Member13 { get; set; }

    public int Member14 { get; set; }

    public int Member15 { get; set; }

    public int Member16 { get; set; }

    public int Member17 { get; set; }

    public int Member18 { get; set; }

    public int Member19 { get; set; }

    public int Member20 { get; set; }

    public int Member21 { get; set; }

    public int Member22 { get; set; }

    public int Member23 { get; set; }

    public int Member24 { get; set; }

    public int Member25 { get; set; }

    public int Member26 { get; set; }

    public int Member27 { get; set; }

    public int Member28 { get; set; }

    public int Member29 { get; set; }

    public int Member30 { get; set; }

    public int Member31 { get; set; }

    public int Member32 { get; set; }

    public int Member33 { get; set; }

    public int Member34 { get; set; }

    public int Member35 { get; set; }

    public int Member36 { get; set; }

    public int Member37 { get; set; }

    public int Member38 { get; set; }

    public int Member39 { get; set; }

    public int Member40 { get; set; }

    public int Member41 { get; set; }

    public int Member42 { get; set; }

    public int Member43 { get; set; }

    public int Member44 { get; set; }

    public int Member45 { get; set; }

    public int Member46 { get; set; }

    public int Member47 { get; set; }

    public int Member48 { get; set; }

    public int Member49 { get; set; }

    public int Member50 { get; set; }

    public int Member51 { get; set; }

    public int Member52 { get; set; }

    public int Member53 { get; set; }

    public int Member54 { get; set; }

    public int Member55 { get; set; }

    public int Member56 { get; set; }

    public int Member57 { get; set; }

    public int Member58 { get; set; }

    public int Member59 { get; set; }

    public int Member60 { get; set; }

    public int Member61 { get; set; }

    public int Member62 { get; set; }

    public int Member63 { get; set; }

    public int Member64 { get; set; }

    public int Member65 { get; set; }

    public int Member66 { get; set; }

    public int Member67 { get; set; }

    public int Member68 { get; set; }

    public int Member69 { get; set; }
}
