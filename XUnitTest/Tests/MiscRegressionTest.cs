// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Arc;
using Arc.Visceral;
using MessagePack.LZ4;
using Tinyhand.IO;
using Xunit;

namespace Tinyhand.Tests;

/// <summary>
/// A type whose parser throws instead of returning false.
/// </summary>
[TinyhandObject]
public partial class ThrowingParserClass : IStringConvertible<ThrowingParserClass>
{
    public static int MaxStringLength => 10;

    [Key(0)]
    public int Number { get; set; }

    public static bool TryParse(ReadOnlySpan<char> source, out ThrowingParserClass? instance, out int charsRead, IConversionOptions? conversionOptions = default)
        => throw new FormatException("Invalid text.");

    public int GetStringLength() => MaxStringLength;

    public bool TryFormat(Span<char> destination, out int charsWritten, IConversionOptions? conversionOptions = default)
    {
        charsWritten = 0;
        return false;
    }
}

/// <summary>
/// A structure that has a parser.
/// </summary>
[TinyhandObject]
public partial struct ParsableStruct : IStringConvertible<ParsableStruct>
{
    public static int MaxStringLength => 10;

    [Key(0)]
    public int Number { get; set; }

    public static bool TryParse(ReadOnlySpan<char> source, out ParsableStruct instance, out int charsRead, IConversionOptions? conversionOptions = default)
    {
        charsRead = source.Length;
        instance = default;
        if (!int.TryParse(source, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }

        instance.Number = number;
        return true;
    }

    public readonly int GetStringLength() => MaxStringLength;

    public readonly bool TryFormat(Span<char> destination, out int charsWritten, IConversionOptions? conversionOptions = default)
        => this.Number.TryFormat(destination, out charsWritten, default, CultureInfo.InvariantCulture);
}

public class MiscRegressionTest
{
    private static readonly Type[] Types = CreateTypes(2_000);

    [Fact]
    public void ReadKeyReturnsLittleEndianIntegers()
    {
        var bytes = Enumerable.Range(0x81, 20).Select(x => (byte)x).ToArray();
        for (var length = 1; length <= bytes.Length; length++)
        {
            ReadOnlySpan<byte> span = bytes.AsSpan(0, length);
            for (var position = 0; position < length;)
            {
                var count = Math.Min(8, length - position);
                var expected = 0ul;
                for (var i = 0; i < count; i++)
                {
                    expected |= (ulong)bytes[position + i] << (i * 8);
                }

                Assert.Equal(expected, VisceralTrieHelper.ReadKey(ref span));
                position += count;
                Assert.Equal(length - position, span.Length);
            }
        }

        Assert.ThrowsAny<Exception>(static () =>
        {
            var empty = ReadOnlySpan<byte>.Empty;
            VisceralTrieHelper.ReadKey(ref empty);
        });
    }

    [Fact]
    public void Utf8StringHashUsesEveryByte()
    {
        var hashes = new HashSet<int>();
        for (var i = 0; i < 1_000; i++)
        {
            hashes.Add(new Utf8String(Encoding.UTF8.GetBytes($"Item{i:D4}Name")).GetHashCode()); // Same length, first, and last bytes.
        }

        Assert.True(hashes.Count > 990, $"{hashes.Count} different hashes");
        Assert.Equal(new Utf8String("Name"u8).GetHashCode(), new Utf8String("Name"u8).GetHashCode());
        Assert.Equal(new Utf8String().GetHashCode(), default(Utf8String).GetHashCode());
        Assert.Equal(new Utf8String(), default);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    public void TypeTableRejectsInvalidLoadFactors(float loadFactor)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new ThreadSafeTypeKeyHashtable<int>(4, loadFactor));

    [Fact]
    public void TypeTableIsConsistentWhileTypesAreAdded()
    {
        var token = TestContext.Current.CancellationToken;
        for (var round = 0; round < 5; round++)
        {
            var table = new ThreadSafeTypeKeyHashtable<int>();
            var writer = Task.Run(
                () =>
                {
                    for (var i = 0; i < Types.Length; i++)
                    {
                        Assert.True((i & 1) == 0 ? table.TryAdd(Types[i], i) : table.TryAdd(Types[i], _ => i));
                    }
                },
                token);

            while (!writer.IsCompleted)
            {
                Assert.DoesNotContain(null, table.Keys);
                Assert.All(table.ToArray(), static x => Assert.Same(Types[x.Value], x.Key));
                var values = table.Values;
                Assert.Equal(values.Length, values.Distinct().Count());
            }

#pragma warning disable xUnit1031 // The task is completed.
            writer.GetAwaiter().GetResult();
#pragma warning restore xUnit1031
            Assert.Equal(Enumerable.Range(0, Types.Length), table.Values.Order());
        }
    }

    [Fact]
    public void TypeTableSnapshotsInsideAFactoryAreComplete()
    {
        var table = new ThreadSafeTypeKeyHashtable<int>();
        for (var i = 0; i < 200; i += 2)
        {
            var index = i;
            Assert.Equal(index, table.GetOrAdd(Types[index], _ =>
            {// The factory runs inside the lock, adds another entry, and reads the snapshots.
                Assert.True(table.TryAdd(Types[index + 1], index + 1));
                Assert.Equal(index + 1, table.Keys.Length);
                Assert.Equal(index + 1, table.Values.Length);
                Assert.Equal(index + 1, table.ToArray().Length);
                Assert.DoesNotContain(null, table.Keys);
                return index;
            }));
            Assert.Equal(index + 2, table.Keys.Length);
        }

        Assert.Equal(Enumerable.Range(0, 200), table.Values.Order());
    }

    [Fact]
    public void ParserExceptionsAreNotPropagated()
    {
        TinyhandTypeIdentifier.RegisterStringConvertible<ThrowingParserClass>();
        var identifier = TinyhandTypeIdentifier.GetTypeIdentifier<ThrowingParserClass>();

        Assert.Null(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "abc"));
        Assert.Null(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(0, "abc"));
    }

    [Fact]
    public void InvalidTextOfStructuresIsReported()
    {
        TinyhandTypeIdentifier.Register<int>();
        var identifier = TinyhandTypeIdentifier.GetTypeIdentifier<int>();
        Assert.Equal(5, TinyhandTypeIdentifier.TryDeserializeFromString(identifier, "5"));
        Assert.Equal(5, TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "5"));
        Assert.Null(TinyhandTypeIdentifier.TryDeserializeFromString(identifier, "x"));
        Assert.Null(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "x"));
        Assert.Equal(0, TinyhandSerializer.DeserializeFromStringOrDefault<int>("x"));

        TinyhandTypeIdentifier.RegisterStringConvertible<ParsableStruct>();
        identifier = TinyhandTypeIdentifier.GetTypeIdentifier<ParsableStruct>();
        Assert.Equal(5, Assert.IsType<ParsableStruct>(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "5")).Number);
        Assert.Equal(6, Assert.IsType<ParsableStruct>(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "{6}")).Number);
        Assert.Null(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "x"));
        Assert.Null(TinyhandTypeIdentifier.TryParseOrDeserializeFromString(identifier, "{x}"));
        Assert.Null(TinyhandTypeIdentifier.TryDeserializeFromString(identifier, "x"));

        Assert.Equal(7, TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<ParsableStruct>("7").Number);
        Assert.Equal(8, TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<ParsableStruct>("{8}").Number);
        Assert.Equal(0, TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<ParsableStruct>("x").Number);
        Assert.Equal(0, TinyhandSerializer.ParseOrDeserializeFromStringOrDefault<ParsableStruct>("{x}").Number);
    }

    [Fact]
    public void JournalRecordsCanOverlap()
    {
        var tester = new JournalTester(100);
        Assert.True(tester.TryGetJournalWriter(JournalType.Record, out var first));
        first.Write(1);
        Assert.True(tester.TryGetJournalWriter(JournalType.Record, out var second)); // Started before the first one is added.
        second.Write(2);
        tester.AddJournalAndDispose(ref second);
        first.Write(3);
        Assert.Equal(11ul, tester.AddJournalAndDispose(ref first));

        const byte Record = (byte)JournalType.Record;
        Assert.Equal<byte>([0, 0, 1, Record, 2, 0, 0, 2, Record, 1, 3], tester.GetJournal());
    }

    [Fact]
    public void FullJournalIsReported()
    {
        var tester = new JournalTester { JournalLength = 9 };
        Assert.Equal(9, tester.JournalLength);

        Add(1);
        var exception = Assert.Throws<InvalidDataException>(() => Add(2));
        Assert.Contains("9 bytes", exception.Message);
        Assert.Equal(5, tester.GetJournal().Length); // The first record is kept.

        void Add(int value)
        {
            Assert.True(tester.TryGetJournalWriter(JournalType.Record, out var writer));
            writer.Write(value);
            tester.AddJournalAndDispose(ref writer);
        }
    }

    [Fact]
    public void OversizedJournalRecordIsRejected()
    {
        var tester = new JournalTester();
        Assert.Throws<InvalidDataException>(() =>
        {
            tester.TryGetJournalWriter(JournalType.Record, out var writer);
            writer.Write(new byte[20_000]);
            tester.AddJournalAndDispose(ref writer);
        });
        Assert.Empty(tester.GetJournal());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1_000)]
    [InlineData(100_000)]
    public void Lz4RejectsOutputWhichMayBeTooSmall(int length)
    {
        var input = new byte[length];
        new Random(length).NextBytes(input); // Not compressible, so the output is larger than the input.
        var maximum = LZ4Codec.MaximumOutputLength(length);

        Assert.Throws<LZ4Exception>(() => LZ4Codec.Encode(input, new byte[maximum - 1]));
        Assert.InRange(LZ4Codec.Encode(input, new byte[maximum]), length, maximum);
    }

    [Fact]
    public void Lz4CopiesLiteralRunsOfAnyLength()
    {
        var random = new Random(1);
        for (var literals = 1; literals < 200; literals++)
        {// Literals and a long match alternate.
            var input = new byte[(literals * 3) + 300];
            random.NextBytes(input);
            input.AsSpan(literals, 100).Clear();
            input.AsSpan((literals * 2) + 100, 200).Fill(1);

            var compressed = new byte[LZ4Codec.MaximumOutputLength(input.Length)];
            var written = LZ4Codec.Encode(input, compressed);
            var output = new byte[input.Length];
            LZ4Codec.Decode(compressed.AsSpan(0, written), output);
            Assert.Equal(input, output);
        }
    }

    private static Type[] CreateTypes(int count)
    {
        Type[] seeds = [typeof(int), typeof(string), typeof(long), typeof(byte), typeof(double), typeof(char), typeof(Guid), typeof(object), typeof(DateTime), typeof(decimal)];
        var types = new List<Type>(count);
        foreach (var x in seeds)
        {
            foreach (var y in seeds)
            {
                foreach (var z in seeds)
                {
                    types.Add(typeof(Tuple<,,>).MakeGenericType(x, y, z));
                    types.Add(typeof(ValueTuple<,,>).MakeGenericType(x, y, z));
                }
            }
        }

        return [.. types.Take(count)];
    }
}
