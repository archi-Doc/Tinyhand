// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using Arc.Collections;

#pragma warning disable SA1201 // Elements should appear in the correct order
#pragma warning disable SA1405 // Debug.Assert should provide message text
#pragma warning disable SA1611 // Element parameters should be documented
#pragma warning disable SA1615 // Element return value should be documented

namespace Tinyhand;

/// <summary>
/// Provides methods for UTF-8 text, escape sequences, and reserved words. The library uses them itself.
/// </summary>
public static class TinyhandHelper
{
    static TinyhandHelper()
    {
        ReservedTable.TryAdd(TinyhandConstants.NullSpan, 1);
        ReservedTable.TryAdd(TinyhandConstants.TrueSpan, 1);
        ReservedTable.TryAdd(TinyhandConstants.FalseSpan, 1);

        foreach (var x in Enum.GetValues<TinyhandModifierType>())
        {
            if (x == TinyhandModifierType.None)
            {
                continue;
            }

            var name = Enum.GetName(x);
            if (name != null)
            {
                var s = Encoding.UTF8.GetBytes(name.ToLowerInvariant());
                ModifierTable.TryAdd(s, x);
                ReservedTable.TryAdd(s, 2);
            }
        }
    }

    /// <summary>
    /// Gets the reserved words. A key that is equal to one of them is written in quotation marks. The value is 1 for <c>null</c>, <c>true</c>, and <c>false</c>, and 2 for the names of modifiers.
    /// </summary>
    public static Utf8Hashtable<int> ReservedTable { get; } = new();

    /// <summary>
    /// Gets the names of the modifiers in lowercase letters, without <c>&amp;</c>.
    /// </summary>
    public static Utf8Hashtable<TinyhandModifierType> ModifierTable { get; } = new();

    /// <summary>
    /// Throws the exception for an object that cannot be created because the service provider does not know its type. This method is called by generated code.
    /// </summary>
    /// <param name="type">The type of the object.</param>
    /// <exception cref="TinyhandException">This exception is always thrown.</exception>
    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ThrowNoServiceException(Type type)
    {
        throw new TinyhandException($"There is no service of type: {type.FullName}");
    }

    /// <summary>
    /// Replaces the escape sequences of a string with the characters that they represent.
    /// </summary>
    /// <param name="utf8Source">The content of a quoted string as UTF-8 text, without quotation marks.</param>
    /// <returns>The result in a new array.</returns>
    /// <exception cref="TinyhandException">A <c>\uXXXX</c> escape sequence is not valid.</exception>
    /// <remarks>
    /// A backslash before a character other than <c>b</c>, <c>f</c>, <c>n</c>, <c>r</c>, <c>t</c>, and <c>u</c> stands for that character, and a backslash at the end is ignored.
    /// Control characters below U+0020 are removed, except U+0009 to U+000D.
    /// </remarks>
    public static ReadOnlySpan<byte> GetUnescapedSpan(ReadOnlySpan<byte> utf8Source)
    {
        // The escaped name is always >= than the unescaped, so it is safe to use escaped name for the buffer length.
        int length = utf8Source.Length;
        byte[]? pooledName = null;

        Span<byte> utf8Unescaped = length <= TinyhandConstants.StackallocThreshold
            ? stackalloc byte[length]
            : (pooledName = ArrayPool<byte>.Shared.Rent(length));

        try
        {
            Unescape(utf8Source, utf8Unescaped, out var written);
            return utf8Unescaped.Slice(0, written).ToArray();
        }
        finally
        {
            if (pooledName != null)
            {
                ArrayPool<byte>.Shared.Return(pooledName);
            }
        }
    }

    /// <summary>
    /// The encoding for text. It writes no byte order mark, and throws an exception for invalid text.
    /// </summary>
    // Reject any invalid UTF-8 data rather than silently replacing.
    public static readonly UTF8Encoding Utf8Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Determines whether a value is in a range.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="lowerBound">The smallest value of the range.</param>
    /// <param name="upperBound">The largest value of the range.</param>
    /// <returns><see langword="true"/> if the value is in the range; otherwise, <see langword="false"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsInRangeInclusive(uint value, uint lowerBound, uint upperBound)
        => (value - lowerBound) <= (upperBound - lowerBound);

    /// <summary>
    /// Determines whether a value is in a range.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="lowerBound">The smallest value of the range.</param>
    /// <param name="upperBound">The largest value of the range.</param>
    /// <returns><see langword="true"/> if the value is in the range; otherwise, <see langword="false"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsInRangeInclusive(int value, int lowerBound, int upperBound)
        => (uint)(value - lowerBound) <= (uint)(upperBound - lowerBound);

    /// <summary>
    /// Determines whether a value is in a range.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="lowerBound">The smallest value of the range.</param>
    /// <param name="upperBound">The largest value of the range.</param>
    /// <returns><see langword="true"/> if the value is in the range; otherwise, <see langword="false"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsInRangeInclusive(long value, long lowerBound, long upperBound)
        => (ulong)(value - lowerBound) <= (ulong)(upperBound - lowerBound);

    /// <summary>
    /// Determines whether a value is a valid Unicode code point that is not a surrogate.
    /// </summary>
    /// <param name="value">The code point.</param>
    /// <returns><see langword="true"/> if it is valid; otherwise, <see langword="false"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsValidUnicodeScalar(uint value)
    {
        // By XORing the incoming value with 0xD800, surrogate code points
        // are moved to the range [ U+0000..U+07FF ], and all valid scalar
        // values are clustered into the single range [ U+0800..U+10FFFF ],
        // which allows performing a single fast range check.

        return IsInRangeInclusive(value ^ 0xD800U, 0x800U, 0x10FFFFU);
    }

    /// <summary>
    /// Determines whether a character is a decimal digit (0 to 9).
    /// </summary>
    /// <param name="value">The character as a UTF-8 byte.</param>
    /// <returns><see langword="true"/> if it is a digit; otherwise, <see langword="false"/>.</returns>
    public static bool IsDigit(byte value) => (uint)(value - '0') <= '9' - '0';

    /// <summary>
    /// Gets the size of text in UTF-8.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The number of bytes.</returns>
    /// <exception cref="TinyhandException">The text contains a surrogate without its partner.</exception>
    public static int GetUtf8ByteCount(ReadOnlySpan<char> text)
    {
        try
        {
#if BUILDING_INBOX_LIBRARY
            return s_utf8Encoding.GetByteCount(text);
#else
            if (text.IsEmpty)
            {
                return 0;
            }

            unsafe
            {
                fixed (char* charPtr = text)
                {
                    return Utf8Encoding.GetByteCount(charPtr, text.Length);
                }
            }
#endif
        }
        catch (EncoderFallbackException ex)
        {
            // We want to be consistent with the exception being thrown
            // so the user only has to catch a single exception.
            // Since we already throw ArgumentException when validating other arguments,
            // using that exception for failure to encode invalid UTF-16 chars as well.
            // Therefore, wrapping the EncoderFallbackException around an ArgumentException.
            throw new TinyhandException("Cannot transcode invalid UTF-16 string.", ex);
        }
    }

    /// <summary>
    /// Converts text to UTF-8.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="dest">The memory that receives the bytes. It must be large enough.</param>
    /// <returns>The number of bytes that were written.</returns>
    /// <exception cref="TinyhandException">The text contains a surrogate without its partner.</exception>
    /// <exception cref="ArgumentException"><paramref name="dest"/> is too small.</exception>
    public static int GetUtf8FromText(ReadOnlySpan<char> text, Span<byte> dest)
    {
        try
        {
#if BUILDING_INBOX_LIBRARY
            return s_utf8Encoding.GetBytes(text, dest);
#else
            if (text.IsEmpty)
            {
                return 0;
            }

            unsafe
            {
                fixed (char* charPtr = text)
                {
                    fixed (byte* destPtr = dest)
                    {
                        return Utf8Encoding.GetBytes(charPtr, text.Length, destPtr, dest.Length);
                    }
                }
            }
#endif
        }
        catch (EncoderFallbackException ex)
        {
            // We want to be consistent with the exception being thrown
            // so the user only has to catch a single exception.
            // Since we already throw ArgumentException when validating other arguments,
            // using that exception for failure to encode invalid UTF-16 chars as well.
            // Therefore, wrapping the EncoderFallbackException around an ArgumentException.
            throw new TinyhandException("Cannot transcode invalid UTF-16 string.", ex);
        }
    }

    /// <summary>
    /// Converts UTF-8 text to a string.
    /// </summary>
    /// <param name="utf8Text">The UTF-8 text.</param>
    /// <returns>The string.</returns>
    /// <exception cref="TinyhandException">The bytes are not valid UTF-8 text.</exception>
    public static string GetTextFromUtf8(ReadOnlySpan<byte> utf8Text)
    {
        try
        {
            if (utf8Text.IsEmpty)
            {
                return string.Empty;
            }

            unsafe
            {
                fixed (byte* bytePtr = utf8Text)
                {
                    return Utf8Encoding.GetString(bytePtr, utf8Text.Length);
                }
            }
        }
        catch (DecoderFallbackException ex)
        {
            throw new TinyhandException("Invalid UTF-8 text", ex);
        }
    }

    private const int LongStringLength = 64; // Strings of at least this length are unescaped by UnescapeLong.
    private const int LongRunLength = 32; // After this number of ordinary bytes, the end of the run is searched.

    // Control characters and the backslash: every byte that is not copied as it is.
    private static readonly SearchValues<byte> EscapeOrControl = SearchValues.Create(
    [
        0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F,
        0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F,
        TinyhandConstants.BackSlash,
    ]);

    internal static void Unescape(ReadOnlySpan<byte> source, Span<byte> destination, out int written)
    {
        Debug.Assert(destination.Length >= source.Length);

        // Two methods: searching for the end of a run makes the simple loop slower for short strings.
        if (source.Length >= LongStringLength)
        {
            UnescapeLong(source, destination, out written);
        }
        else
        {
            UnescapeShort(source, destination, out written);
        }
    }

    /// <summary>
    /// Unescapes a long string. The first bytes of a run of ordinary bytes are copied one at a time;
    /// if the run is longer than <see cref="LongRunLength"/>, its end is searched and the rest is copied at once.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UnescapeLong(ReadOnlySpan<byte> source, Span<byte> destination, out int written)
    {
        var w = 0;
        var i = 0;
        while (i < source.Length)
        {
            var limit = Math.Min(i + LongRunLength, source.Length);
            byte b = 0;
            while (i < limit)
            {
                b = source[i];
                if (b < 0x20 || b == TinyhandConstants.BackSlash)
                {
                    break;
                }

                destination[w++] = b;
                i++;
            }

            if (i == limit)
            {
                if (i == source.Length)
                {
                    break;
                }

                // A long run.
                var rest = source.Slice(i);
                var run = rest.IndexOfAny(EscapeOrControl);
                if (run < 0)
                {
                    run = rest.Length;
                }

                rest.Slice(0, run).CopyTo(destination.Slice(w));
                w += run;
                i += run;
                if (i == source.Length)
                {
                    break;
                }

                b = source[i];
            }

            if (b < 0x20)
            { // Control characters.
                if (b >= 0x09 && b <= 0x0D)
                {
                    destination[w++] = b;
                }

                i++;
                continue;
            }

            // Escape.
            i++;
            if (i >= source.Length)
            {
                break;
            }

            b = source[i];
            switch (b)
            {
                case (byte)'b':
                    destination[w++] = TinyhandConstants.Backspace;
                    break;
                case (byte)'f':
                    destination[w++] = TinyhandConstants.FormFeed;
                    break;
                case (byte)'n':
                    destination[w++] = TinyhandConstants.LineFeed;
                    break;
                case (byte)'r':
                    destination[w++] = TinyhandConstants.CarriageReturn;
                    break;
                case (byte)'t':
                    destination[w++] = TinyhandConstants.Tab;
                    break;
                case (byte)'u':
                    var position = w; // A copy, so that w stays in a register.
                    UnescapeUnicodeCharacter(source.Slice(i - 1), out var consumed, destination, ref position); // Throws if the sequence is not valid.
                    w = position;
                    i += consumed - 2;
                    break;
                default: // Any other escaped character stands for itself.
                    destination[w++] = b;
                    break;
            }

            i++;
        }

        written = w;
    }

    /// <summary>
    /// Unescapes a short string, one byte at a time.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UnescapeShort(ReadOnlySpan<byte> source, Span<byte> destination, out int written)
    {
        written = 0;
        for (var i = 0; i < source.Length; i++)
        {
            var b = source[i];

            if (b < 0x20)
            { // Control characters.
                if (b >= 0x09 && b <= 0x0D)
                {
                    destination[written++] = b;
                }

                // Ignore other.
                continue;
            }
            else if (b == TinyhandConstants.BackSlash)
            { // Escape.
                i++;
                if (i >= source.Length)
                {
                    return;
                }

                b = source[i];

                switch (b)
                {
                    case (byte)'b':
                        destination[written++] = TinyhandConstants.Backspace;
                        break;
                    case (byte)'f':
                        destination[written++] = TinyhandConstants.FormFeed;
                        break;
                    case (byte)'n':
                        destination[written++] = TinyhandConstants.LineFeed;
                        break;
                    case (byte)'r':
                        destination[written++] = TinyhandConstants.CarriageReturn;
                        break;
                    case (byte)'t':
                        destination[written++] = TinyhandConstants.Tab;
                        break;

                    case (byte)'u':
                        i--;
                        UnescapeUnicodeCharacter(source.Slice(i), out var consumed, destination, ref written); // Throws if the sequence is not valid.
                        i += consumed;
                        i--; // i++ in for loop.
                        break;

                    default: // \" \' \/ \\ and any other escaped character stand for the character itself.
                        destination[written++] = b;
                        break;
                }
            }
            else
            {
                destination[written++] = b;
            }
        }
    }

    private static void UnescapeUnicodeCharacter(ReadOnlySpan<byte> source, out int consumed, Span<byte> destination, ref int written)
    {
        consumed = 0;

        if (source.Length < 6 || source[0] != TinyhandConstants.BackSlash || source[1] != (byte)'u')
        {
            throw new TinyhandException("Invalid UTF-8 text");
        }

        source = source.Slice(2);
        consumed += 2;

        // A \uXXXX escape is exactly four hex digits; without the slice the parser would also consume any hex digits that follow.
        bool result = Utf8Parser.TryParse(source.Slice(0, 4), out int scalar, out var bytesConsumed, 'x') && bytesConsumed == 4;
        if (result != true)
        {
            throw new TinyhandException("Invalid UTF-8 text");
        }

        source = source.Slice(bytesConsumed);
        consumed += bytesConsumed;

        if (TinyhandHelper.IsInRangeInclusive((uint)scalar, TinyhandConstants.HighSurrogateStartValue, TinyhandConstants.LowSurrogateEndValue))
        {
            // The first hex value cannot be a low surrogate.
            if (scalar >= TinyhandConstants.LowSurrogateStartValue)
            {
                throw new TinyhandException("Invalid UTF-8 text");
            }

            if (source.Length < 6 || source[0] != TinyhandConstants.BackSlash || source[1] != (byte)'u')
            {
                throw new TinyhandException("Invalid UTF-8 text");
            }

            source = source.Slice(2);
            consumed += 2;

            result = Utf8Parser.TryParse(source.Slice(0, 4), out int lowSurrogate, out bytesConsumed, 'x') && bytesConsumed == 4;
            if (result != true)
            {
                throw new TinyhandException("Invalid UTF-8 text");
            }

            consumed += bytesConsumed;

            // If the first hex value is a high surrogate, the next one must be a low surrogate.
            if (!TinyhandHelper.IsInRangeInclusive((uint)lowSurrogate, TinyhandConstants.LowSurrogateStartValue, TinyhandConstants.LowSurrogateEndValue))
            {
                throw new TinyhandException("Invalid UTF-8 text");
            }

            // To find the unicode scalar:
            // (0x400 * (High surrogate - 0xD800)) + Low surrogate - 0xDC00 + 0x10000
            scalar = (TinyhandConstants.BitShiftBy10 * (scalar - TinyhandConstants.HighSurrogateStartValue))
                + (lowSurrogate - TinyhandConstants.LowSurrogateStartValue)
                + TinyhandConstants.UnicodePlane01StartValue;
        }

        EncodeToUtf8Bytes((uint)scalar, destination.Slice(written), out int bytesWritten);
        written += bytesWritten;
    }

    /// <summary>
    /// Copies the UTF-8 code unit representation of this scalar to an output buffer.
    /// The buffer must be large enough to hold the required number of <see cref="byte"/>s.
    /// </summary>
    private static void EncodeToUtf8Bytes(uint scalar, Span<byte> utf8Destination, out int bytesWritten)
    {
        Debug.Assert(IsValidUnicodeScalar(scalar));
        Debug.Assert(utf8Destination.Length >= 4);

        if (scalar < 0x80U)
        {
            // Single UTF-8 code unit
            utf8Destination[0] = (byte)scalar;
            bytesWritten = 1;
        }
        else if (scalar < 0x800U)
        {
            // Two UTF-8 code units
            utf8Destination[0] = (byte)(0xC0U | (scalar >> 6));
            utf8Destination[1] = (byte)(0x80U | (scalar & 0x3FU));
            bytesWritten = 2;
        }
        else if (scalar < 0x10000U)
        {
            // Three UTF-8 code units
            utf8Destination[0] = (byte)(0xE0U | (scalar >> 12));
            utf8Destination[1] = (byte)(0x80U | ((scalar >> 6) & 0x3FU));
            utf8Destination[2] = (byte)(0x80U | (scalar & 0x3FU));
            bytesWritten = 3;
        }
        else
        {
            // Four UTF-8 code units
            utf8Destination[0] = (byte)(0xF0U | (scalar >> 18));
            utf8Destination[1] = (byte)(0x80U | ((scalar >> 12) & 0x3FU));
            utf8Destination[2] = (byte)(0x80U | ((scalar >> 6) & 0x3FU));
            utf8Destination[3] = (byte)(0x80U | (scalar & 0x3FU));
            bytesWritten = 4;
        }
    }

    /*public static uint GetFullNameId<T>()
        => IdCache<T>.Id;

    public static uint GetFullNameId(Type type)
        => (uint)Arc.Crypto.FarmHash.Hash64(type.FullName ?? string.Empty);

    private static class IdCache<T>
    {
        public static readonly uint Id;

        static IdCache()
        {
            Id = GetFullNameId(typeof(T));
        }
    }*/
}
