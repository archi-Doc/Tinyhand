// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Arc;
using Tinyhand;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Checks <see cref="TinyhandWriter"/> and <see cref="TinyhandReader"/> against the MessagePack format, which is written out here independently,
/// and that data truncated at any position is reported as such.
/// </summary>
public class MessagePackFormatTest
{
    private static readonly int[] Lengths = [0, 1, 2, 3, 4, 5, 8, 15, 16, 17, 31, 32, 255, 256, 65_535, 65_536, 100_000];

    private delegate void WriterAction(ref TinyhandWriter writer);

    private delegate T ReaderFunction<T>(ref TinyhandReader reader);

    private delegate bool TryReaderFunction(ref TinyhandReader reader, out int count);

    [Fact]
    public void ArrayHeaders()
    {
        foreach (var length in Lengths)
        {
            var header = Header(length, 0x90, 15, null, 0xDC, 0xDD);
            Assert.Equal(header, Write((ref w) => w.WriteArrayHeader(length)));
            CheckHeader(header, length, length, (ref r) => r.ReadArrayHeader(), (ref r, out count) => r.TryReadArrayHeader(out count));
        }

        // A length can also be written in a larger format than necessary.
        CheckHeader([0xDC, 0, 1], 1, 1, (ref r) => r.ReadArrayHeader(), (ref r, out count) => r.TryReadArrayHeader(out count));
        CheckHeader([0xDD, 0, 0, 0, 1], 1, 1, (ref r) => r.ReadArrayHeader(), (ref r, out count) => r.TryReadArrayHeader(out count));
        CheckNegativeLength(0xDD, (ref r) => r.ReadArrayHeader(), (ref r, out count) => r.TryReadArrayHeader(out count));
        CheckInvalidCodes((ref r) => r.ReadArrayHeader(), x => x is (>= 0x90 and <= 0x9F) or 0xDC or 0xDD);
    }

    [Fact]
    public void MapHeaders()
    {
        foreach (var length in Lengths)
        {
            var header = Header(length, 0x80, 15, null, 0xDE, 0xDF);
            Assert.Equal(header, Write((ref w) => w.WriteMapHeader(length)));
            CheckHeader(header, length, length * 2, (ref r) => r.ReadMapHeader(), (ref r, out count) => r.TryReadMapHeader(out count));
            CheckHeader(header, length, length * 2, (ref r) => r.ReadMapHeaderOrEmptyArray(), (ref r, out count) => r.TryReadMapHeaderOrEmptyArray(out count));
        }

        CheckNegativeLength(0xDF, (ref r) => r.ReadMapHeader(), (ref r, out count) => r.TryReadMapHeader(out count));
        CheckNegativeLength(0xDF, (ref r) => r.ReadMapHeaderOrEmptyArray(), (ref r, out count) => r.TryReadMapHeaderOrEmptyArray(out count));
        CheckInvalidCodes((ref r) => r.ReadMapHeader(), x => x is (>= 0x80 and <= 0x8F) or 0xDE or 0xDF);
        CheckInvalidCodes((ref r) => r.ReadMapHeaderOrEmptyArray(), x => x is (>= 0x80 and <= 0x90) or (>= 0xDC and <= 0xDF));
    }

    [Fact]
    public void AnEmptyArrayIsAnEmptyMap()
    {
        foreach (var header in new byte[][] { [0x90], [0xDC, 0, 0], [0xDD, 0, 0, 0, 0] })
        {
            CheckHeader(header, 0, 0, (ref r) => r.ReadMapHeaderOrEmptyArray(), (ref r, out count) => r.TryReadMapHeaderOrEmptyArray(out count));

            // An array with elements is not.
            header[^1]++;
            byte[] utf8 = [.. header, .. new byte[4]];
            Assert.IsAssignableFrom<TinyhandException>(Record.Exception(() => Read(utf8, (ref r) => r.ReadMapHeaderOrEmptyArray())));
            Assert.IsAssignableFrom<TinyhandException>(Record.Exception(() => Read(utf8, (ref r) => r.TryReadMapHeaderOrEmptyArray(out _))));
        }
    }

    [Fact]
    public void Binaries()
    {
        foreach (var length in Lengths)
        {
            var payload = Payload(length);
            byte[] expected = [.. Header(length, null, 0, 0xC4, 0xC5, 0xC6), .. payload];
            Assert.Equal(expected, Write((ref w) => w.Write(payload)));
            Assert.Equal(expected, Write((ref w) => w.Write(Split(payload))));
            Assert.Equal(expected, Write((ref w) =>
            {
                w.WriteBinHeader(length);
                w.WriteRaw(Split(payload));
            }));
            CheckBinary(expected, payload);

            // Binaries were strings in the old specification, which has no 8-bit length.
            CheckBinary([.. Header(length, 0xA0, 31, null, 0xDA, 0xDB), .. payload], payload);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => Write((ref w) => w.WriteBinHeader(-1)));
        Assert.Throws<EndOfStreamException>(() => Read([0xC6, 0xFF, 0xFF, 0xFF, 0xFF], (ref r) => r.ReadBytesToArray().Length));
        CheckInvalidCodes((ref r) => r.ReadBytesToNullableArray()?.Length, x => x is (>= 0xA0 and <= 0xBF) or 0xC0 or (>= 0xC4 and <= 0xC6) or 0xDA or 0xDB);

        // Nil
        Assert.Empty(Read([0xC0], (ref r) => r.ReadBytesToArray()));
        Assert.Null(Read([0xC0], (ref r) => r.ReadBytesToNullableArray()));
        Assert.True(Read([0xC0], (ref r) => r.ReadBytesToRentMemory().IsEmpty));
        Assert.False(Read([0xC0], (ref r) => r.TryReadBytes(out _)));
    }

    [Fact]
    public void Strings()
    {
        foreach (var length in Lengths)
        {
            // The number of the characters decides where the text is encoded first, and the number of the bytes decides the header.
            CheckString(new string('a', length));
            CheckString(new string('\u3042', length));
            CheckString(new string('\u3042', length / 3) + new string('b', length % 3));
            CheckString(new string('\u00E9', length / 2) + new string('b', length % 2));
        }

        Assert.Equal("C0", Convert.ToHexString(Write((ref w) => w.Write((string?)null))));
        Assert.Equal("A3EFBFBD", Convert.ToHexString(Write((ref w) => w.Write("\uD800"))));
        Assert.Throws<ArgumentOutOfRangeException>(() => Write((ref w) => w.WriteStringHeader(-1)));
        Assert.Throws<EndOfStreamException>(() => Read([0xDB, 0xFF, 0xFF, 0xFF, 0xFF], (ref r) => r.ReadString()));

        // Nil
        Assert.Null(Read([0xC0], (ref r) => r.ReadString()));
        Assert.Null(Read([0xC0], (ref r) => r.ReadStringIfPresent()));
        Assert.Equal((false, 0, false), Read([0xC0], (ref r) => (r.TryReadStringSpan(out var span), span.Length, r.End))); // It is not consumed.
        Assert.Equal((0, true), Read([0xC0], (ref r) => (r.ReadStringSpan().Length, r.End)));

        CheckInvalidCodes((ref r) => r.ReadStringSpan().Length, x => x is (>= 0xA0 and <= 0xBF) or 0xC0 or (>= 0xD9 and <= 0xDB));
        for (var code = 0; code < 256; code++)
        {// Nothing is read if it is not a string.
            var isString = code is (>= 0xA0 and <= 0xBF) or (>= 0xD9 and <= 0xDB);
            byte[] bytes = [(byte)code, .. new byte[6]];
            if (!isString)
            {
                Assert.Equal((null, 7), Read(bytes, (ref r) => (r.ReadStringIfPresent(), r.Remaining)));
            }
        }
    }

    [Fact]
    public void Identifiers()
    {
        foreach (var identifier in new[] { string.Empty, "a", "identifier", "\u8B58\u5225\u5B50", new string('x', 300) })
        {
            var utf8 = Encoding.UTF8.GetBytes(identifier);
            byte[] expected = [0xC9, (byte)(utf8.Length >> 24), (byte)(utf8.Length >> 16), (byte)(utf8.Length >> 8), (byte)utf8.Length, MessagePackExtensionCodes.Identifier, .. utf8];
            Assert.Equal(expected, Write((ref w) => w.WriteIdentifier(identifier)));
            Assert.Equal(expected, Write((ref w) => w.WriteIdentifier(utf8)));
            Assert.Equal(identifier, Read(expected, (ref r) => r.ReadString()));
            Assert.Equal(identifier, Read(expected, (ref r) => r.ReadStringIfPresent()));
            Assert.Equal(utf8, Read(expected, (ref r) => r.ReadIdentifierUtf8().ToArray()));
            Assert.Equal(identifier, Read(expected, (ref r) => r.ReadIdentifierUtf16()));
            CheckTruncation(expected, (ref r) => r.ReadString());
        }
    }

    [Fact]
    public void Extensions()
    {
        foreach (var length in Lengths)
        {
            const byte TypeCode = 0x35;
            byte[] header = length switch
            {
                1 => [0xD4, TypeCode],
                2 => [0xD5, TypeCode],
                4 => [0xD6, TypeCode],
                8 => [0xD7, TypeCode],
                16 => [0xD8, TypeCode],
                _ => [.. Header(length, null, 0, 0xC7, 0xC8, 0xC9), TypeCode],
            };

            var payload = Payload(length);
            byte[] expected = [.. header, .. payload];
            Assert.Equal(header, Write((ref w) => w.WriteExtensionFormatHeader(new(TypeCode, length))));
            Assert.Equal(expected, Write((ref w) => w.WriteExtensionFormat(new(TypeCode, payload.AsMemory()))));
            Assert.Equal(expected, Write((ref w) => w.WriteExtensionFormat(new(TypeCode, Split(payload)))));

            Assert.Equal((true, length), Read(expected, (ref r) => (r.ReadExtensionFormatHeader().Equals(new ExtensionHeader(TypeCode, (uint)length)), r.Remaining)));
            for (var i = 0; i < header.Length; i++)
            {
                Assert.False(Read(header[..i], (ref r) => r.TryReadExtensionFormatHeader(out _)));
                Assert.Throws<EndOfStreamException>(() => Read(header[..i], (ref r) => r.ReadExtensionFormatHeader()));
            }

            if (length > 0)
            {// The header is complete, but the payload is not.
                Assert.True(Read(expected[..^1], (ref r) => r.TryReadExtensionFormatHeader(out _)));
                Assert.Throws<EndOfStreamException>(() => Read(expected[..^1], (ref r) => r.ReadExtensionFormatHeader()));
            }
        }

        Assert.False(new ExtensionHeader(1, 2).Equals(new ExtensionHeader(2, 2)));
        Assert.False(new ExtensionHeader(1, 2).Equals(new ExtensionHeader(1, 3)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExtensionHeader(1, -1));
        CheckInvalidCodes((ref r) => r.TryReadExtensionFormatHeader(out _), x => x is (>= 0xC7 and <= 0xC9) or (>= 0xD4 and <= 0xD8));
    }

    [Fact]
    public void NumbersCanBeReadAsFloatingPoint()
    {
        (string Hex, double Value)[] numbers =
        [
            ("00", 0), ("7F", 127), ("E0", -32), ("FF", -1),
            ("CC80", 128), ("CCFF", 255), ("CDFFFE", 65_534), ("CEFFFFFF00", 4_294_967_040), ("CFFFFFFFFFFFFFF800", 18_446_744_073_709_549_568),
            ("D080", -128), ("D07F", 127), ("D18000", -32_768), ("D17FFF", 32_767), ("D280000000", -2_147_483_648), ("D27FFFFF80", 2_147_483_520),
            ("D38000000000000000", -9_223_372_036_854_775_808), ("D30000000000000003", 3),
            ("CA3FC00000", 1.5), ("CAFF800000", double.NegativeInfinity), ("CB3FF8000000000000", 1.5), ("CB47EFFFFFE0000000", float.MaxValue), ("CB7FF0000000000000", double.PositiveInfinity),
        ];

        foreach (var (hex, value) in numbers)
        {
            var bytes = Convert.FromHexString(hex);
            Assert.Equal((value, 0), Read(bytes, (ref r) => (r.ReadDouble(), r.Remaining)));
            Assert.Equal(((float)value, 0), Read(bytes, (ref r) => (r.ReadSingle(), r.Remaining)));

            // The fast path reads the following bytes neither.
            Assert.Equal((value, 1), Read([.. bytes, 0xC0], (ref r) => (r.ReadDouble(), r.Remaining)));
            Assert.Equal(((float)value, 1), Read([.. bytes, 0xC0], (ref r) => (r.ReadSingle(), r.Remaining)));
            CheckTruncation(bytes, (ref r) => r.ReadDouble());
            CheckTruncation(bytes, (ref r) => r.ReadSingle());
        }

        CheckInvalidCodes((ref r) => r.ReadDouble(), x => x is <= 0x7F or >= 0xE0 or (>= 0xCA and <= 0xD3));
        CheckInvalidCodes((ref r) => r.ReadSingle(), x => x is <= 0x7F or >= 0xE0 or (>= 0xCA and <= 0xD3));
    }

    [Fact]
    public void DateTimes()
    {
        var utc = new DateTime(2026, 12, 24, 1, 2, 3, DateTimeKind.Utc);
        var bytes = Write((ref w) => w.Write(utc));
        Assert.Equal("D7" + MessagePackExtensionCodes.DateTime.ToString("X2") + utc.ToBinary().ToString("X16"), Convert.ToHexString(bytes));
        Assert.Equal(utc, Read(bytes, (ref r) => r.ReadDateTime()));
        CheckTruncation(bytes, (ref r) => r.ReadDateTime());

        // The other encodings of the same extension.
        Assert.Equal(utc, Read([0xC7, 8, .. bytes[1..]], (ref r) => r.ReadDateTime()));
        Assert.Equal(utc, Read([0xC9, 0, 0, 0, 8, .. bytes[1..]], (ref r) => r.ReadDateTime()));

        var text = Read(Write((ref w) => w.Write("2026-12-24T01:02:03")), (ref r) => r.ReadDateTime());
        Assert.Equal((utc, DateTimeKind.Utc), (text, text.Kind));
        Assert.Equal(utc, Read(Write((ref w) => w.Write("2026-12-24T10:02:03+09:00")), (ref r) => r.ReadDateTime()));

        // Another type, and another length.
        Assert.Throws<TinyhandException>(() => Read([0xD7, 0x01, .. new byte[8]], (ref r) => r.ReadDateTime()));
        Assert.Throws<TinyhandException>(() => Read([0xD6, MessagePackExtensionCodes.DateTime, .. new byte[4]], (ref r) => r.ReadDateTime()));
        CheckInvalidCodes((ref r) => r.ReadExtensionFormatHeader().Length, x => x is (>= 0xC7 and <= 0xC9) or (>= 0xD4 and <= 0xD8));
    }

    [Fact]
    public void DateTimeStrings()
    {
        const DateTimeStyles Styles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
        string[] values =
        [
            "2026-12-24T01:02:03.1234567Z", "2026-12-24T01:02:03", "2026-12-24T10:02:03+09:00", "2026-12-24", "12/24/2026", " 2026-12-24 ",
            "2026-12-24T01:02:03" + new string(' ', 45), // 64 bytes: the longest text that is parsed on the stack.
            "2026-12-24T01:02:03" + new string(' ', 46), // 65 bytes
            "2026-12-24T01:02:03" + new string(' ', 300), // str 16
            "2026-12-24T01:02:03\u3000", // A character of 3 bytes.
            string.Empty, "x", new string('1', 64), new string('1', 65), "\ud83d\ude00", new string('\u3042', 30),
        ];

        var parsed = 0;
        foreach (var value in values)
        {
            var bytes = Write((ref w) => w.Write(value));
            DateTime expected;
            try
            {
                expected = DateTime.Parse(value, CultureInfo.InvariantCulture, Styles);
            }
            catch (FormatException)
            {
                Assert.Throws<FormatException>(() => Read(bytes, (ref r) => r.ReadDateTime()));
                continue;
            }

            var actual = Read(bytes, (ref r) => (Value: r.ReadDateTime(), r.End));
            Assert.Equal((expected, DateTimeKind.Utc, true), (actual.Value, actual.Value.Kind, actual.End));
            parsed++;
        }

        Assert.Equal(10, parsed);

        // Invalid UTF-8 is replaced, so it is not a date.
        Assert.Throws<FormatException>(() => Read([0xA2, 0xFF, 0xFE], (ref r) => r.ReadDateTime()));
        Assert.Throws<TinyhandException>(() => new TinyhandReader(new byte[] { 0xA2, 0xFF, 0xFE }, TinyhandSecurity.UntrustedData).ReadDateTime()); // The text is still validated.
        CheckTruncation(Write((ref w) => w.Write("2026-12-24T01:02:03")), (ref r) => r.ReadDateTime());

        // An identifier is not accepted.
        Assert.Throws<TinyhandException>(() => Read(Write((ref w) => w.WriteIdentifier("2026-12-24")), (ref r) => r.ReadDateTime()));

        // A date in text is parsed without a temporary string.
        var data = Write((ref w) => w.Write("2026-12-24T01:02:03.1234567Z"));
        Assert.Equal(0, Tinyhand.Tests.TestHelper.MeasureAllocation(() => Read(data, (ref r) => r.ReadDateTime())));
    }

    [Fact]
    public void AnyValueIsSkipped()
    {
        string[] values =
        [
            "00", "7F", "80", "810102", "8FA16101A16202A16303A16404A16505A16606A16707A16808A16909A16A0AA16B0BA16C0CA16D0DA16E0EA16F0F", "90", "93010203", "A0", "A3616263",
            "C0", "C2", "C3", "C400", "C403010203", "C500020102", "C60000000101", "C70301020304", "C700FF", "C80002010203", "C9000000020103E9",
            "CA00000000", "CB0000000000000000", "CC80", "CD0100", "CE00010000", "CF0000000100000000", "D080", "D18000", "D280000000", "D38000000000000000",
            "D40102", "D5010203", "D60102030405", "D7010203040506070809", "D8010203040506070809101112131415161718"[..36],
            "D900", "D90161", "DA000161", "DB0000000161", "DC0000", "DC0002C2C3", "DD00000001C0", "DE0000", "DE00010102", "DF000000010102", "E0", "FF",
            "9281A161DC00019191C0C0", // Nested
        ];

        foreach (var hex in values)
        {
            var bytes = Convert.FromHexString(hex);
            byte[] followed = [.. bytes, 0xC1, 0xC1];
            Assert.Equal((hex, 2), Read(followed, (ref r) => (Convert.ToHexString(r.ReadRaw()), r.Remaining)));
            Assert.Equal((true, 2), Read(followed, (ref r) => (r.TrySkip(), r.Remaining)));
            Assert.Equal((hex, 0), Read(bytes, (ref r) => (Convert.ToHexString(r.ReadRaw()), r.Remaining)));
            CheckTruncation(bytes, (ref r) => r.ReadRaw().Length);
            for (var i = 0; i < bytes.Length; i++)
            {
                Assert.False(Read(bytes[..i], (ref r) => r.TrySkip()));
            }
        }

        Assert.IsAssignableFrom<TinyhandException>(Record.Exception(() => Read([0xC1], (ref r) => r.TrySkip()))); // The code that is never used.
        Assert.Throws<EndOfStreamException>(() => Read([1, 2], (ref r) => r.ReadRaw(3).Length));
        Assert.Throws<EndOfStreamException>(() => Read([1, 2], (ref r) => r.ReadRaw(-1).Length));
    }

    [Fact]
    public void RawValuesHaveNoHeader()
    {
        Assert.Equal("FE", Convert.ToHexString(Write((ref w) => w.WriteRawInt8(-2))));
        Assert.Equal("FE", Convert.ToHexString(Write((ref w) => w.WriteRawUInt8(0xFE))));
        Assert.Equal("FEDC", Convert.ToHexString(Write((ref w) => w.WriteRawInt16(-0x0124))));
        Assert.Equal("FEDC", Convert.ToHexString(Write((ref w) => w.WriteRawUInt16(0xFEDC))));
        Assert.Equal("FEDCBA98", Convert.ToHexString(Write((ref w) => w.WriteRawInt32(unchecked((int)0xFEDCBA98)))));
        Assert.Equal("FEDCBA98", Convert.ToHexString(Write((ref w) => w.WriteRawUInt32(0xFEDCBA98))));
        Assert.Equal("FEDCBA9876543210", Convert.ToHexString(Write((ref w) => w.WriteRawInt64(unchecked((long)0xFEDCBA9876543210)))));
        Assert.Equal("FEDCBA9876543210", Convert.ToHexString(Write((ref w) => w.WriteRawUInt64(0xFEDCBA9876543210))));
        var value = new UInt128(0xFEDCBA9876543210, 0x0123456789ABCDEF);
        Assert.Equal("FEDCBA98765432100123456789ABCDEF", Convert.ToHexString(Write((ref w) => w.WriteRawInt128((Int128)value))));
        Assert.Equal("FEDCBA98765432100123456789ABCDEF", Convert.ToHexString(Write((ref w) => w.WriteRawUInt128(value))));

        // Native byte order
        var guid = Guid.NewGuid();
        var bytes = Write((ref w) =>
        {
            w.WriteUnsafe(guid);
            w.WriteUnsafe(1.5d);
            w.WriteUnsafe((short)-2);
        });
        Assert.Equal([.. guid.ToByteArray(!BitConverter.IsLittleEndian), .. BitConverter.GetBytes(1.5d), .. BitConverter.GetBytes((short)-2)], bytes);
        Assert.Equal((true, guid, 1.5d, (short)-2, false, true), Read(bytes, (ref r) => (r.TryReadUnsafe(out Guid x), x, r.ReadUnsafe<double>(), r.ReadUnsafe<short>(), r.TryReadUnsafe(out byte _), r.End)));
    }

    [Fact]
    public void WriterSettingsAreCopied()
    {
        var writer = new TinyhandWriter(new byte[16]) { Level = 3 };
        writer.Write(1);

        var external = new ArrayBufferWriter<byte>();
        var writer2 = writer.CreateWithSameSettings(external);
        var writer3 = writer.CreateWithSameSettings(new byte[2]);
        var writer4 = writer.CreateWithSameSettings();
        Assert.Equal((3, 3, 3), (writer2.Level, writer3.Level, writer4.Level));

        writer2.Write("external");
        writer2.Flush();
        writer3.Write("larger than the buffer");
        writer4.Write("default");
        Assert.Equal((1L, 9L, 23L, 8L), (writer.Written, writer2.Written, writer3.Written, writer4.Written));
        Assert.Equal("external", Read(external.WrittenSpan.ToArray(), (ref r) => r.ReadString()));
        Assert.Equal("larger than the buffer", Read(writer3.FlushAndGetArray(), (ref r) => r.ReadString()));
        Assert.Equal("default", Read(writer4.FlushAndGetArray(), (ref r) => r.ReadString()));

        writer4.Dispose();
        writer3.Dispose();
        writer2.Dispose();
        writer.Dispose();
    }

    [Fact]
    public void StringConvertibleValues()
    {
        Assert.Equal("C0", Convert.ToHexString(Write((ref w) => w.WriteStringConvertible<Convertible<Known>>(null))));
        foreach (var length in new[] { 0, 5, 31, 32, 1_000, 5_000 })
        {
            var text = new string('c', length);
            var expected = Write((ref w) => w.Write(text));
            Assert.Equal(expected, Write((ref w) => w.WriteStringConvertible(new Convertible<Known>(text, length))));
            Assert.Equal(expected, Write((ref w) => w.WriteStringConvertible(new Convertible<Known>(text, -1)))); // The maximum length is used.

            // Neither the length nor the maximum length is known.
            Assert.Equal("C0", Convert.ToHexString(Write((ref w) => w.WriteStringConvertible(new Convertible<Unknown>(text, -1)))));
        }

        // The value does not fit in the length that it reports.
        Assert.Equal("A0", Convert.ToHexString(Write((ref w) => w.WriteStringConvertible(new Convertible<Unknown>("text", 3)))));
    }

    /// <summary>
    /// Gets the header: the format code with the length in it, or followed by a big-endian length of 1, 2, or 4 bytes.
    /// </summary>
    private static byte[] Header(int length, byte? fixCode, int maxFixLength, byte? code8, byte code16, byte code32)
    {
        if (fixCode is not null && length <= maxFixLength)
        {
            return [(byte)(fixCode.Value + length)];
        }
        else if (code8 is not null && length <= 0xFF)
        {
            return [code8.Value, (byte)length];
        }
        else if (length <= 0xFFFF)
        {
            return [code16, (byte)(length >> 8), (byte)length];
        }
        else
        {
            return [code32, (byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length];
        }
    }

    private static void CheckHeader(byte[] header, int count, int minimumPayload, ReaderFunction<int> read, TryReaderFunction tryRead)
    {
        byte[] bytes = [.. header, .. new byte[minimumPayload]];
        Assert.Equal((count, minimumPayload), Read(bytes, (ref r) => (read(ref r), r.Remaining)));
        Assert.Equal((true, count, minimumPayload), Read(bytes, (ref r) => (tryRead(ref r, out var x), x, r.Remaining)));
        for (var i = 0; i < header.Length; i++)
        {
            Assert.False(Read(header[..i], (ref r) => tryRead(ref r, out _)));
            Assert.Throws<EndOfStreamException>(() => Read(header[..i], read));
        }

        if (minimumPayload > 0)
        {// There is not even one byte for every element.
            Assert.Throws<EndOfStreamException>(() => Read(bytes[..^1], read));
            Assert.True(Read(bytes[..^1], (ref r) => tryRead(ref r, out _)));
        }
    }

    private static void CheckNegativeLength(byte code, ReaderFunction<int> read, TryReaderFunction tryRead)
    {
        byte[] bytes = [code, 0x80, 0, 0, 0, 0, 0];
        Assert.False(Read(bytes, (ref r) => tryRead(ref r, out _)));
        Assert.Throws<EndOfStreamException>(() => Read(bytes, read));
    }

    private static void CheckInvalidCodes<T>(ReaderFunction<T> read, Func<int, bool> isValid)
    {
        for (var code = 0; code < 256; code++)
        {
            byte[] bytes = [(byte)code, .. new byte[40]];
            var exception = Record.Exception(() => Read(bytes, read));
            if (isValid(code))
            {
                Assert.True(exception is null, $"{code:X2}: {exception}");
            }
            else
            {
                Assert.True(exception is TinyhandException, $"{code:X2}: {exception}");
            }
        }
    }

    private static void CheckTruncation<T>(byte[] bytes, ReaderFunction<T> read)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            Assert.Throws<EndOfStreamException>(() => Read(bytes[..i], read));
        }
    }

    private static void CheckBinary(byte[] bytes, byte[] payload)
    {
        Assert.Equal(payload, Read(bytes, (ref r) => r.ReadBytesToArray()));
        Assert.Equal(payload, Read(bytes, (ref r) => r.ReadBytesToNullableArray()));
        Assert.Equal(payload, Read(bytes, (ref r) => r.TryReadBytes(out var span) ? span.ToArray() : null));
        var memory = Read(bytes, (ref r) => r.ReadBytesToRentMemory());
        Assert.Equal(payload, memory.Span.ToArray());
        memory.Return();

        foreach (var length in Truncations(bytes.Length))
        {
            Assert.Throws<EndOfStreamException>(() => Read(bytes[..length], (ref r) => r.ReadBytesToArray()));
            Assert.Throws<EndOfStreamException>(() => Read(bytes[..length], (ref r) => r.ReadBytesToNullableArray()));
            Assert.Throws<EndOfStreamException>(() => Read(bytes[..length], (ref r) => r.TryReadBytes(out _)));
            Assert.Throws<EndOfStreamException>(() => Read(bytes[..length], (ref r) => r.ReadBytesToRentMemory()));
        }
    }

    private static void CheckString(string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        byte[] expected = [.. Header(utf8.Length, 0xA0, 31, 0xD9, 0xDA, 0xDB), .. utf8];
        Assert.True(expected.AsSpan().SequenceEqual(Write((ref w) => w.Write(text))));
        Assert.True(expected.AsSpan().SequenceEqual(Write((ref w) => w.Write(text.AsSpan()))));
        Assert.True(expected.AsSpan().SequenceEqual(Write((ref w) => w.WriteString(utf8))));
        Assert.True(expected.AsSpan().SequenceEqual(Write((ref w) => w.WriteString(Split(utf8)))));
        Assert.True(expected.AsSpan().SequenceEqual(Write((ref w) =>
        {
            w.WriteStringHeader(utf8.Length);
            w.WriteRaw(utf8);
        })));

        Assert.Equal(text, Read(expected, (ref r) => r.ReadString()));
        Assert.Equal(text, Read(expected, (ref r) => r.ReadStringIfPresent()));
        Assert.True(Read(expected, (ref r) => r.ReadStringSpan().SequenceEqual(utf8) && r.End));
        Assert.True(Read(expected, (ref r) => r.TryReadStringSpan(out var span) && span.SequenceEqual(utf8) && r.End));
        foreach (var length in Truncations(expected.Length))
        {
            Assert.Throws<EndOfStreamException>(() => Read(expected[..length], (ref r) => r.ReadString()));
            Assert.Throws<EndOfStreamException>(() => Read(expected[..length], (ref r) => r.ReadStringSpan().Length));
            Assert.Throws<EndOfStreamException>(() => Read(expected[..length], (ref r) => r.TryReadStringSpan(out _)));
        }
    }

    private static IEnumerable<int> Truncations(int length)
        => Enumerable.Range(0, Math.Min(length, 6)).Append(length - 1).Distinct();

    private static byte[] Payload(int length)
        => Enumerable.Range(1, length).Select(static x => (byte)x).ToArray();

    /// <summary>
    /// Splits the bytes into the segments of a sequence.
    /// </summary>
    private static ReadOnlySequence<byte> Split(byte[] bytes)
    {
        var first = new Segment(bytes.AsMemory(0, bytes.Length / 3), null);
        var second = new Segment(bytes.AsMemory(bytes.Length / 3, bytes.Length / 2), first);
        var third = new Segment(bytes.AsMemory((bytes.Length / 3) + (bytes.Length / 2)), second);
        return new(first, 0, third, third.Memory.Length);
    }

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

    private static T Read<T>(byte[] bytes, ReaderFunction<T> function)
    {
        var reader = new TinyhandReader(bytes);
        return function(ref reader);
    }

    private interface IMaxLength
    {
        static abstract int MaxLength { get; }
    }

    private struct Known : IMaxLength
    {
        public static int MaxLength => 6_000;
    }

    private struct Unknown : IMaxLength
    {
        public static int MaxLength => -1;
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory, Segment? previous)
        {
            this.Memory = memory;
            if (previous is not null)
            {
                this.RunningIndex = previous.RunningIndex + previous.Memory.Length;
                previous.Next = this;
            }
        }
    }

    private sealed class Convertible<T> : IStringConvertible<Convertible<T>>
        where T : struct, IMaxLength
    {
        private readonly string text;
        private readonly int length;

        public Convertible(string text, int length)
        {
            this.text = text;
            this.length = length;
        }

        public static int MaxStringLength => T.MaxLength;

        public static bool TryParse(ReadOnlySpan<char> source, out Convertible<T>? instance, out int charsRead, IConversionOptions? conversionOptions = default)
        {
            instance = new(source.ToString(), source.Length);
            charsRead = source.Length;
            return true;
        }

        public int GetStringLength() => this.length;

        public bool TryFormat(Span<char> destination, out int charsWritten, IConversionOptions? conversionOptions = default)
        {
            charsWritten = this.text.TryCopyTo(destination) ? this.text.Length : 0;
            return this.text.Length <= destination.Length;
        }
    }
}
