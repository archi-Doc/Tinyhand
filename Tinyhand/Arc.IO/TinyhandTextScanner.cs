// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Tinyhand;

/// <summary>
/// Finds the ends of strings and lines in UTF-8 text. <see cref="TinyhandUtf8Reader"/> and the specialized lexer share it.
/// </summary>
internal static class TinyhandTextScanner
{
    /// <summary>
    /// The bytes that end a string or need a closer look: control characters, quotes, and the backslash.
    /// </summary>
    private static readonly SearchValues<byte> StringSearchValues = SearchValues.Create("\"'\\\u0000\u0001\u0002\u0003\u0004\u0005\u0006\u0007\b\t\n\u000b\f\r\u000e\u000f\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001a\u001b\u001c\u001d\u001e\u001f"u8);

    /// <summary>
    /// Finds the closing quote of a single-line string with a single comparison. Most of the strings are short and have no escape sequences.
    /// </summary>
    /// <param name="utf8">The text.</param>
    /// <param name="position">The position after the opening quote.</param>
    /// <param name="quote">The quote.</param>
    /// <returns>The position of the closing quote, or -1 if <see cref="FindEndOfString"/> is necessary.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int FindEndOfShortString(ReadOnlySpan<byte> utf8, int position, byte quote)
    {
        if (Vector128.IsHardwareAccelerated && utf8.Length - position >= Vector128<byte>.Count)
        {
            var vector = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(utf8), (nuint)position);
            var found = Vector128.Equals(vector, Vector128.Create(quote)) | Vector128.Equals(vector, Vector128.Create(TinyhandConstants.BackSlash)) | Vector128.LessThan(vector, Vector128.Create(TinyhandConstants.Space));
            var bits = found.ExtractMostSignificantBits();
            if (bits != 0)
            {
                position += BitOperations.TrailingZeroCount(bits);
                if (utf8[position] == quote)
                {
                    return position;
                }
            }
        }

        return -1;
    }

    /// <summary>
    /// Finds the closing quote of a single-line string, or the first control character in it.
    /// </summary>
    /// <param name="utf8">The text.</param>
    /// <param name="position">The position after the opening quote.</param>
    /// <param name="quote">The quote.</param>
    /// <param name="hasEscape"><see langword="true"/> if the string contains an escape sequence.</param>
    /// <returns>The position, or the length of the text if there is none.</returns>
    public static int FindEndOfString(ReadOnlySpan<byte> utf8, int position, byte quote, out bool hasEscape)
    {
        hasEscape = false;
        while (position < utf8.Length)
        {
            var next = utf8.Slice(position).IndexOfAny(StringSearchValues);
            if (next < 0)
            {
                break;
            }

            position += next;
            var v = utf8[position];
            if (v == TinyhandConstants.BackSlash)
            { // Skip \?
                hasEscape = true;
                position += 2;
            }
            else if (v == quote || v < 0x20)
            {
                return position;
            }
            else
            {// The other quote.
                position++;
            }
        }

        return utf8.Length;
    }

    /// <summary>
    /// Finds the closing quotes of a multi-line literal ("""), or the first control character that is not allowed in it.
    /// </summary>
    /// <param name="utf8">The text.</param>
    /// <param name="position">The position after the opening quotes.</param>
    /// <param name="quote">The quote.</param>
    /// <returns>The position, or the length of the text if there is none.</returns>
    public static int FindEndOfLiteral(ReadOnlySpan<byte> utf8, int position, byte quote)
    {
        for (; position < utf8.Length; position++)
        {
            var next = utf8.Slice(position).IndexOfAny(StringSearchValues);
            if (next < 0)
            {
                break;
            }

            position += next;
            var v = utf8[position];
            if (v == quote)
            {
                if (position + 2 < utf8.Length && utf8[position + 1] == quote && utf8[position + 2] == quote)
                { // """
                    return position;
                }
            }
            else if (v < 0x09 || (v > 0x0D && v < 0x20))
            {
                return position;
            }
        }

        return utf8.Length;
    }

    /// <summary>
    /// Finds a line feed, U+2028, or U+2029.
    /// </summary>
    /// <param name="utf8">The text.</param>
    /// <param name="length">The length of the line break in bytes.</param>
    /// <returns>The index of the line break, or -1 if there is none.</returns>
    public static int IndexOfLineBreak(ReadOnlySpan<byte> utf8, out int length)
    {
        var position = 0;
        while (true)
        {
            var next = utf8.Slice(position).IndexOfAny(TinyhandConstants.LineFeed, (byte)0xE2);
            if (next < 0)
            {
                length = 0;
                return -1;
            }

            position += next;
            if (utf8[position] == TinyhandConstants.LineFeed)
            { // \n
                length = 1;
                return position;
            }
            else if (utf8.Length - position >= 3 && utf8[position + 1] == 0x80 && (utf8[position + 2] == 0xA8 || utf8[position + 2] == 0xA9))
            {// U+2028- U+2029, E2 80 A8 to E2 80 A9
                length = 3;
                return position;
            }

            position++;
        }
    }
}
