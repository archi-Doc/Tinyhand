// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Boundaries of the text, security, and conversion helpers.
/// </summary>
public class HelperBoundaryTest
{
    private delegate void WriterAction(ref TinyhandWriter writer);

    private delegate void ReaderAction(ref TinyhandReader reader);

    private enum SByteEnum : sbyte
    {
        A = -1,
    }

    private enum ByteEnum : byte
    {
        A = 255,
    }

    private enum Int16Enum : short
    {
        A = -1,
    }

    private enum UInt16Enum : ushort
    {
        A = 65535,
    }

    private enum Int32Enum
    {
        A = -1,
    }

    private enum UInt32Enum : uint
    {
        A = uint.MaxValue,
    }

    private enum Int64Enum : long
    {
        A = -1,
    }

    private enum UInt64Enum : ulong
    {
        A = ulong.MaxValue,
    }

    [Fact]
    public void RangesAreInclusive()
    {
        foreach (var x in new[] { -4, -3, 0, 5, 6, int.MinValue, int.MaxValue })
        {
            var expected = x is >= -3 and <= 5;
            Assert.Equal(expected, TinyhandHelper.IsInRangeInclusive(x, -3, 5));
            Assert.Equal(expected, TinyhandHelper.IsInRangeInclusive((long)x, -3L, 5L));
            Assert.Equal(x is >= 3 and <= 5, TinyhandHelper.IsInRangeInclusive(unchecked((uint)x), 3U, 5U));
        }

        Assert.True(TinyhandHelper.IsInRangeInclusive(int.MaxValue, int.MinValue, int.MaxValue));
        Assert.True(TinyhandHelper.IsInRangeInclusive(long.MinValue, long.MinValue, long.MaxValue));
        Assert.True(TinyhandHelper.IsValidUnicodeScalar(0xD7FF) && TinyhandHelper.IsValidUnicodeScalar(0xE000) && TinyhandHelper.IsValidUnicodeScalar(0x10FFFF));
        Assert.False(TinyhandHelper.IsValidUnicodeScalar(0xD800) || TinyhandHelper.IsValidUnicodeScalar(0xDFFF) || TinyhandHelper.IsValidUnicodeScalar(0x110000));
        for (var i = 0; i < 256; i++)
        {
            Assert.Equal(char.IsAsciiDigit((char)i), TinyhandHelper.IsDigit((byte)i));
        }
    }

    [Fact]
    public void EscapesOfEveryLengthAreDecoded()
    {
        // One to four bytes in UTF-8.
        foreach (var scalar in new[] { 0, 0x1F, 0x41, 0x7F, 0x80, 0xE9, 0x7FF, 0x800, 0x3042, 0xD7FF, 0xE000, 0xFFFF, 0x10000, 0x1F600, 0x10FFFF })
        {
            var text = char.ConvertFromUtf32(scalar);
            var escaped = string.Concat(text.Select(static x => $"\\u{(int)x:X4}"));
            Assert.Equal(text, Unescape(escaped));
            Assert.Equal("a" + text + "b", Unescape("a" + escaped.ToLowerInvariant() + "b"));
            Assert.Equal(text, ParseString($"\"{escaped}\""));
        }

        // A long text uses a pooled buffer.
        var source = string.Concat(Enumerable.Repeat("\\u00E9\\n\\\"x", 500));
        Assert.Equal(string.Concat(Enumerable.Repeat("é\n\"x", 500)), Unescape(source));
        Assert.Equal("\b\f\n\r\t\"'/\\", Unescape("\\b\\f\\n\\r\\t\\\"\\'\\/\\\\"));

        // White space is kept, and other control characters are ignored.
        Assert.Equal("a\t\n\v\f\rb", Unescape("a\0\u0001\u0008\t\n\v\f\r\u000E\u001Fb"));
        Assert.Equal(string.Empty, Unescape(string.Empty));
    }

    [Theory]
    [InlineData("\\u")]
    [InlineData("\\u004")] // Three digits.
    [InlineData("\\u00G1")]
    [InlineData("\\u+041")]
    [InlineData("\\u 041")]
    [InlineData("\\uDC00")] // A low surrogate without a high surrogate.
    [InlineData("\\uDFFF\\uD800")]
    [InlineData("\\uD800")] // A high surrogate without a low surrogate.
    [InlineData("\\uD800abcdef")]
    [InlineData("\\uD800\\n12345")]
    [InlineData("\\uD800\\uDC0")]
    [InlineData("\\uD800\\uDC0G")]
    [InlineData("\\uD800\\u0041")]
    [InlineData("\\uD800\\uD800")]
    [InlineData("\\uD800\\uE000")]
    public void InvalidEscapesAreRejected(string text)
    {
        Assert.Throws<TinyhandException>(() => Unescape(text));
        Assert.Throws<TinyhandException>(() => ParseString($"\"{text}\""));
        Assert.Throws<TinyhandException>(() => TinyhandSerializer.DeserializeFromString<string>($"\"{text}\""));
    }

    [Fact]
    public void InvalidTextIsNotTranscoded()
    {
        Assert.Equal(0, TinyhandHelper.GetUtf8ByteCount(default));
        Assert.Equal(0, TinyhandHelper.GetUtf8FromText(default, default));
        Assert.Equal(string.Empty, TinyhandHelper.GetTextFromUtf8(default));
        const string Text = "aé\u3042\U0001F600";
        var utf8 = new byte[TinyhandHelper.GetUtf8ByteCount(Text)];
        Assert.Equal(utf8.Length, TinyhandHelper.GetUtf8FromText(Text, utf8));
        Assert.Equal(Encoding.UTF8.GetBytes(Text), utf8);
        Assert.Equal(Text, TinyhandHelper.GetTextFromUtf8(utf8));

        Assert.IsType<EncoderFallbackException>(Assert.Throws<TinyhandException>(static () => TinyhandHelper.GetUtf8ByteCount("\uD800")).InnerException);
        Assert.IsType<EncoderFallbackException>(Assert.Throws<TinyhandException>(static () => TinyhandHelper.GetUtf8FromText("\uD800", new byte[10])).InnerException);
        Assert.IsType<DecoderFallbackException>(Assert.Throws<TinyhandException>(static () => TinyhandHelper.GetTextFromUtf8([0x61, 0xFF])).InnerException);
    }

    [Fact]
    public void SecurityPoliciesAreImmutable()
    {
        Check(static (x, value) => x.WithHashCollisionResistant(value), static x => x.HashCollisionResistant);
        Check(static (x, value) => x.WithValidateStringValues(value), static x => x.ValidateStringValues);
        Check(static (x, value) => x.WithRejectDuplicateKeys(value), static x => x.RejectDuplicateKeys);
        Check(static (x, value) => x.WithRejectUnknownUnionTypes(value), static x => x.RejectUnknownUnionTypes);
        Check(static (x, value) => x.WithRequireCompleteInput(value), static x => x.RequireCompleteInput);
        Check(static (x, value) => x.WithCheckAvailableStack(value), static x => x.CheckAvailableStack);
        Check(static (x, value) => x.WithSortBeforeInsertion(value), static x => x.SortBeforeInsertion);
        Check(static (x, value) => x.WithMaximumObjectGraphDepth((value ? TinyhandSecurity.UntrustedData : TinyhandSecurity.TrustedData).MaximumObjectGraphDepth), static x => x.MaximumObjectGraphDepth == TinyhandSecurity.UntrustedData.MaximumObjectGraphDepth);
        Check(static (x, value) => x.WithLimits(value ? TinyhandSecurity.UntrustedData.Limits : TinyhandSecurity.TrustedData.Limits), static x => x.Limits == TinyhandSecurity.UntrustedData.Limits);
        Assert.Throws<ArgumentNullException>(static () => TinyhandSecurity.TrustedData.WithLimits(null!));
        Assert.Throws<ArgumentOutOfRangeException>(static () => TinyhandSecurity.TrustedData.WithMaximumObjectGraphDepth(-1));
        Assert.Throws<ArgumentNullException>(static () => new DerivedSecurity(null!));

        static void Check(Func<TinyhandSecurity, bool, TinyhandSecurity> with, Func<TinyhandSecurity, bool> get)
        {
            foreach (var (security, value) in new[] { (TinyhandSecurity.TrustedData, false), (TinyhandSecurity.UntrustedData, true), (new DerivedSecurity(TinyhandSecurity.UntrustedData), true) })
            {
                var before = Values(security);
                Assert.Equal(value, get(security));
                Assert.Same(security, with(security, value));

                var changed = with(security, !value);
                Assert.Equal(!value, get(changed));
                Assert.Equal(security.GetType(), changed.GetType());
                Assert.Equal(1, Values(changed).Zip(before).Count(static x => !Equals(x.First, x.Second))); // Nothing else is changed.
                Assert.Equal(before, Values(security));
                Assert.Equal(before, Values(with(changed, value)));
            }
        }

        static object[] Values(TinyhandSecurity x) =>
        [
            x.HashCollisionResistant, x.ValidateNativeValues, x.ValidateStringValues, x.RejectDuplicateKeys, x.RejectUnknownUnionTypes,
            x.RequireCompleteInput, x.CheckAvailableStack, x.SortBeforeInsertion, x.MaximumObjectGraphDepth, x.Limits,
        ];
    }

    [Fact]
    public void ResistantComparersFollowEquality()
    {
        Check(SByteEnum.A, default);
        Check(ByteEnum.A, default);
        Check(Int16Enum.A, default);
        Check(UInt16Enum.A, default);
        Check(Int32Enum.A, default);
        Check(UInt32Enum.A, default);
        Check(true, false);
        Check('a', 'b');
        Check<sbyte>(-1, 1);
        Check<byte>(1, 2);
        Check<short>(-1, 1);
        Check<ushort>(1, 2);
        Check(-1, 1);
        Check(1U, 2U);
        Check(-1L, 1L);
        Check(1UL, 2UL);
        Check(1f, 2f);
        Check(1d, 2d);
        Check("a", "b");
        Check(new Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11), Guid.Empty);
        Check(DateTime.UnixEpoch, DateTime.MaxValue);
        Check(DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue);

        // Equal values with different representations.
        CheckEqual(0f, -0f);
        CheckEqual(0d, -0d);
        CheckEqual(float.NaN, BitConverter.UInt32BitsToSingle(0xFFC00001));
        CheckEqual(double.NaN, BitConverter.UInt64BitsToDouble(0xFFF8000000000001));
        CheckEqual(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.ToOffset(TimeSpan.FromHours(9)));
        CheckEqual(new DateTime(1, DateTimeKind.Utc), new DateTime(1, DateTimeKind.Local));

        // The hash of these types is not known to be resistant.
        Assert.Throws<TypeAccessException>(TinyhandSecurity.UntrustedData.GetEqualityComparer<Int64Enum>);
        Assert.Throws<TypeAccessException>(TinyhandSecurity.UntrustedData.GetEqualityComparer<UInt64Enum>);
        Assert.Throws<TypeAccessException>(TinyhandSecurity.UntrustedData.GetEqualityComparer<object>);
        Assert.Throws<TypeAccessException>(TinyhandSecurity.UntrustedData.GetEqualityComparer<(int, int)>);
        Assert.Same(EqualityComparer<Int64Enum>.Default, TinyhandSecurity.TrustedData.GetEqualityComparer<Int64Enum>());
        Assert.Same(EqualityComparer<object>.Default, new DerivedSecurity(TinyhandSecurity.UntrustedData).GetEqualityComparer<object>()); // An application can support more types.

        static void Check<T>(T value, T other)
            where T : notnull
        {
            CheckEqual(value, value);
            var comparer = TinyhandSecurity.UntrustedData.GetEqualityComparer<T>();
            Assert.NotSame(EqualityComparer<T>.Default, comparer);
            Assert.False(comparer.Equals(value, other));
            Assert.NotEqual(comparer.GetHashCode(value), comparer.GetHashCode(other)); // A collision of the random hashes is improbable.
        }

        static void CheckEqual<T>(T x, T y)
            where T : notnull
        {
            var comparer = TinyhandSecurity.UntrustedData.GetEqualityComparer<T>();
            Assert.True(comparer.Equals(x, y));
            Assert.Equal(comparer.GetHashCode(x), comparer.GetHashCode(y));
        }
    }

    [Fact]
    public void Int128ConversionsMatchTheRuntime()
    {
        var values = new List<double> { 0, -0d, 0.5, -0.5, 1.5, -1.5, double.Epsilon, double.MaxValue, double.MinValue, double.PositiveInfinity, double.NegativeInfinity, double.NaN, };
        for (var exponent = 1; exponent <= 39; exponent++)
        {
            var x = Math.Pow(10, exponent);
            values.AddRange([x, -x, Math.BitIncrement(x), Math.BitDecrement(x), x / 3, -x / 3]);
        }

        for (var exponent = 61; exponent <= 129; exponent++)
        {
            var x = Math.Pow(2, exponent);
            values.AddRange([x, -x, Math.BitIncrement(x), Math.BitDecrement(x), -Math.BitIncrement(x), -Math.BitDecrement(x)]);
        }

        foreach (var x in values)
        {
            Assert.Equal((Int128)x, x.ToInt128());
            Assert.Equal((UInt128)x, x.ToUInt128());
            CheckInt128((Int128)x);
            CheckUInt128((UInt128)x);
        }

        for (var i = 0; i < 128; i++)
        {
            var x = Int128.One << i;
            foreach (var y in new[] { x, x - 1, x + 1, -x, -x - 1, -x + 1 })
            {
                CheckInt128(y);
                CheckUInt128((UInt128)y);
            }
        }

        Int128 ripped = (Int128)new UInt128(1, 2);
        Assert.Equal("(1, 2)", System.Runtime.CompilerServices.Unsafe.As<Int128, Int128Ripper>(ref ripped).ToString());

        static void CheckInt128(Int128 x) => Assert.Equal(BitConverter.DoubleToInt64Bits((double)x), BitConverter.DoubleToInt64Bits(x.ToDouble()));

        static void CheckUInt128(UInt128 x) => Assert.Equal(BitConverter.DoubleToInt64Bits((double)x), BitConverter.DoubleToInt64Bits(x.ToDouble()));
    }

    [Fact]
    public void ExceptionsKeepTheirDetails()
    {
        var inner = new InvalidOperationException();
        var exception = new TinyhandUnexpectedCodeException("message", MessagePackType.Nil, MessagePackType.Integer, inner);
        Assert.Equal(("message", MessagePackType.Nil, MessagePackType.Integer), (exception.Message, exception.ActualType, exception.ExpectedType));
        Assert.Same(inner, exception.InnerException);
        exception = new("message", MessagePackType.Map, MessagePackType.Array);
        Assert.Equal((MessagePackType.Map, MessagePackType.Array, null), (exception.ActualType, exception.ExpectedType, exception.InnerException));

        var reported = Assert.Throws<TinyhandUnexpectedCodeException>(static () => new TinyhandReader([MessagePackCode.True]).ReadInt32());
        Assert.Equal(MessagePackType.Boolean, reported.ActualType);
    }

    [Fact]
    public void Utf8StringsAreCopied()
    {
        var bytes = "abc"u8.ToArray();
        var text = new Utf8String(bytes);
        var copy = new Utf8String(text);
        var copy2 = new Utf8String(bytes.AsSpan());
        bytes[0] = (byte)'x';
        Assert.Equal(("xbc", "abc", "abc"), (text.ToString(), copy.ToString(), copy2.ToString()));
        Assert.True(copy == copy2 && copy != text && copy.GetHashCode() == copy2.GetHashCode());
        Assert.True(new Utf8String() == default && default(Utf8String).ToString().Length == 0 && new Utf8String(default(Utf8String)).Span.IsEmpty);
        Assert.Equal("a\uFFFD", new Utf8String([(byte)'a', 0xFF]).ToString()); // Invalid bytes are replaced.
        Assert.Equal(string.Empty, new Utf8String((byte[])null!).ToString());
    }

    [Fact]
    public void ReplayContinuesAfterAFailure()
    {
        // Three records: the value is processed, rejected, and causes an exception.
        var target = new Target();
        byte[] Create(params byte[] values) => [.. values.SelectMany(static x => new byte[] { 0, 0, 1, (byte)JournalType.Record, x })];
        Assert.True(JournalHelper.ReplayJournal(target, Create(1, 2)));
        Assert.False(JournalHelper.ReplayJournal(target, Create(3, Target.Rejected, 4)));
        Assert.False(JournalHelper.ReplayJournal(target, Create(5, Target.Failing, 6)));
        Assert.Equal([1, 2, 3, 4, 5, 6], target.Values);
        Assert.True(JournalHelper.ReplayJournal(target, default));
    }

    [Fact]
    public void JournalRecordsAreMarked()
    {
        var bytes = Write(static (ref w) =>
        {
            w.WriteLocatorRecord();
            w.WriteKeyRecord();
            w.WriteValueRecord();
            w.Write(JournalRecordType.Delete);
        });
        Assert.Equal([(byte)JournalRecordType.Locator, (byte)JournalRecordType.Key, (byte)JournalRecordType.Value, (byte)JournalRecordType.Delete], bytes);

        var reader = new TinyhandReader(bytes);
        Assert.True(reader.TryPeekJournalRecord(out var record) && record == JournalRecordType.Locator && reader.IsNextNonValueRecord() && !reader.IsNextKeyRecord());
        reader.ReadLocatorRecord();
        Assert.True(reader.IsNextKeyRecord());
        reader.ReadKeyRecord();
        Assert.False(reader.IsNextNonValueRecord());
        reader.ReadValueRecord();
        Assert.True(reader.TryReadJournalRecord(out record) && record == JournalRecordType.Delete);
        Assert.False(reader.TryPeekJournalRecord(out record));
        Assert.Equal(JournalRecordType.Invalid, record);
        Assert.False(reader.TryReadJournalRecord(out _) || reader.IsNextKeyRecord() || reader.IsNextNonValueRecord());

        foreach (var data in new byte[][] { [], [(byte)JournalRecordType.Delete] })
        {
            Assert.Throws<InvalidDataException>(() => Read(data, static (ref r) => r.ReadLocatorRecord()));
            Assert.Throws<InvalidDataException>(() => Read(data, static (ref r) => r.ReadKeyRecord()));
            Assert.Throws<InvalidDataException>(() => Read(data, static (ref r) => r.ReadValueRecord()));
        }
    }

    [Fact]
    public void JournalRecordTypesAreOneByte()
    {// Every type is one raw byte, also Invalid (255), which MessagePack would write as two bytes.
        foreach (var type in Enum.GetValues<JournalRecordType>())
        {
            var bytes = Write((ref w) => w.Write(type));
            Assert.Equal([(byte)type], bytes);

            var reader = new TinyhandReader(bytes);
            Assert.True(reader.TryPeekJournalRecord(out var record));
            Assert.Equal(type, record);
            Assert.True(reader.TryReadJournalRecord(out record));
            Assert.Equal(type, record);
            Assert.True(reader.End);
        }

        // The same through the interface: a header of 4 bytes and the record.
        var root = new JournalTester();
        ((IStructuralObject)root).AddJournalRecord(JournalRecordType.Invalid);
        Assert.Equal([0, 0, 1, (byte)JournalType.Record, 255], root.GetJournal());
    }

    [Fact]
    public async Task StructuralObjectsHaveDefaults()
    {
        var root = new JournalTester();
        IStructuralObject top = root;
        Assert.Equal((root, null, 0), (top.StructuralRoot, top.StructuralParent, top.StructuralKey));
        top.StructuralRoot = null; // The tester is always its own root.
        top.StructuralParent = new Node();
        top.StructuralKey = 5;
        Assert.Equal((root, null, 0), (top.StructuralRoot, top.StructuralParent, top.StructuralKey));

        IStructuralObject node = new Node();
        IStructuralObject child = new CustomNode();
        node.SetupStructure(top, 3);
        child.SetupStructure(node);
        Assert.Equal((root, top, 3), (node.StructuralRoot, node.StructuralParent, node.StructuralKey));
        Assert.Equal((root, node, -1), (child.StructuralRoot, child.StructuralParent, child.StructuralKey));

        node.AddJournalRecord(JournalRecordType.Delete);
        node.AddJournalRecord(JournalRecordType.Value, false);
        child.AddJournalRecord(JournalRecordType.AddItem); // It has a custom locator instead of a key.
        Assert.Equal(
            [
                0, 0, 3, (byte)JournalType.Record, (byte)JournalRecordType.Key, 3, (byte)JournalRecordType.Delete,
                0, 0, 1, (byte)JournalType.Record, (byte)JournalRecordType.Value,
                0, 0, 4, (byte)JournalType.Record, (byte)JournalRecordType.Key, 3, 99, (byte)JournalRecordType.AddItem,
            ],
            root.GetJournal());

        child.SetParentAndKey(null);
        Assert.Equal((null, null, -1), (child.StructuralRoot, child.StructuralParent, child.StructuralKey));
        child.AddJournalRecord(JournalRecordType.Delete); // There is no root.
        Assert.Equal(20, root.GetJournal().Length);

        Assert.True(await node.StoreData(StoreMode.StoreOnly));
        await node.DeleteData();
        Assert.False(Process(node));
        Assert.Empty(Write((ref w) => node.WriteLocator(ref w)));
        Assert.Empty(Write((ref w) => ((ITinyhandCustomJournal)new DefaultJournal()).WriteCustomLocator(ref w)));

        static bool Process(IStructuralObject x)
        {
            var reader = new TinyhandReader([1]);
            return x.ProcessJournalRecord(ref reader);
        }
    }

    private static string Unescape(string text) => Encoding.UTF8.GetString(TinyhandHelper.GetUnescapedSpan(Encoding.UTF8.GetBytes(text)));

    private static string ParseString(string text) => ((Tinyhand.Tree.StringValue)Assert.Single(((Tinyhand.Tree.Group)TinyhandParser.Parse($"{{ {text} }}")).ElementList)).Utf16;

    private static byte[] Write(WriterAction action)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            action(ref writer);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static void Read(byte[] bytes, ReaderAction action)
    {
        var reader = new TinyhandReader(bytes);
        action(ref reader);
    }

    private sealed class DerivedSecurity(TinyhandSecurity source) : TinyhandSecurity(source)
    {
        protected override TinyhandSecurity Clone() => new DerivedSecurity(this);

        protected override IEqualityComparer<T> GetHashCollisionResistantEqualityComparer<T>()
            => typeof(T) == typeof(object) ? EqualityComparer<T>.Default : base.GetHashCollisionResistantEqualityComparer<T>();
    }

    private class Node : IStructuralObject
    {
        public IStructuralRoot? StructuralRoot { get; set; }

        public IStructuralObject? StructuralParent { get; set; }

        public int StructuralKey { get; set; } = -1;
    }

    private sealed class CustomNode : Node, ITinyhandCustomJournal
    {
        public void WriteCustomLocator(ref TinyhandWriter writer) => writer.Write(99);

        public bool ReadCustomRecord(ref TinyhandReader reader) => false;
    }

    private sealed class DefaultJournal : ITinyhandCustomJournal
    {
        public bool ReadCustomRecord(ref TinyhandReader reader) => false;
    }

    private sealed class Target : IStructuralObject
    {
        public const int Rejected = 20;
        public const int Failing = 21;

        public List<int> Values { get; } = [];

        public IStructuralRoot? StructuralRoot { get; set; }

        public IStructuralObject? StructuralParent { get; set; }

        public int StructuralKey { get; set; }

        public bool ProcessJournalRecord(ref TinyhandReader reader)
        {
            switch (reader.ReadInt32())
            {
                case Rejected:
                    return false;

                case Failing:
                    throw new InvalidOperationException();

                case var x:
                    this.Values.Add(x);
                    return true;
            }
        }
    }
}
