// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

#pragma warning disable SA1202

namespace Tinyhand;

/// <content>
/// Provides the specialized lexer for converting UTF-8 text to binary data.
/// </content>
public static partial class TinyhandTreeConverter
{
    /// <summary>
    /// The class of the first byte of a token, used to dispatch with a single jump table.
    /// </summary>
    private static class CharClass
    {
        public const byte Blank = 0; // White space and separators: U+0009, U+000B, U+000C, U+000D, U+0020, ',', ';'
        public const byte LineFeed = 1;
        public const byte Slash = 2;
        public const byte Sharp = 3;
        public const byte MultiByte = 4; // 0xC2, 0xE2, 0xE3: may be a multi-byte white space.
        public const byte FirstToken = OpenBrace; // The following classes start a token, so that the indentation of the line matters.
        public const byte OpenBrace = 5;
        public const byte CloseBrace = 6;
        public const byte EqualsSign = 7;
        public const byte Quote = 8; // " '
        public const byte Digit = 9;
        public const byte Other = 10; // An identifier.
        public const byte Plus = 11;
        public const byte Hyphen = 12;
        public const byte BinaryPrefix = 13; // b
        public const byte Modifier = 14; // &
        public const byte At = 15; // @
        public const byte Invalid = 16; // ( )
    }

    private static readonly byte[] CharClassTable = CreateCharClassTable();

    private static readonly byte[] UnescapeTable = CreateUnescapeTable();

    // Unrecognized escapes stand for themselves. Unicode escapes are handled separately.
    private static byte[] CreateUnescapeTable()
    {
        var table = new byte[256];
        for (var i = 0; i < table.Length; i++)
        {
            table[i] = (byte)i;
        }

        table['n'] = TinyhandConstants.LineFeed;
        table['r'] = TinyhandConstants.CarriageReturn;
        table['t'] = TinyhandConstants.Tab;
        table['b'] = TinyhandConstants.Backspace;
        table['f'] = TinyhandConstants.FormFeed;
        return table;
    }

    private static byte[] CreateCharClassTable()
    {
        var table = new byte[256];
        table.AsSpan().Fill(CharClass.Other);
        table[TinyhandConstants.Space] = CharClass.Blank;
        table[0x09] = CharClass.Blank;
        table[0x0B] = CharClass.Blank;
        table[0x0C] = CharClass.Blank;
        table[0x0D] = CharClass.Blank;
        table[TinyhandConstants.Separator] = CharClass.Blank;
        table[TinyhandConstants.Semicolon] = CharClass.Blank;
        table[TinyhandConstants.LineFeed] = CharClass.LineFeed;
        table[TinyhandConstants.OpenBrace] = CharClass.OpenBrace;
        table[TinyhandConstants.CloseBrace] = CharClass.CloseBrace;
        table[TinyhandConstants.Quote] = CharClass.Quote;
        table[TinyhandConstants.SingleQuote] = CharClass.Quote;
        table[TinyhandConstants.EqualsSign] = CharClass.EqualsSign;
        table[TinyhandConstants.Slash] = CharClass.Slash;
        table[TinyhandConstants.NumberSign] = CharClass.Sharp;
        for (var i = '0'; i <= '9'; i++)
        {
            table[i] = CharClass.Digit;
        }

        table[TinyhandConstants.Plus] = CharClass.Plus;
        table[TinyhandConstants.Hyphen] = CharClass.Hyphen;
        table[(byte)'b'] = CharClass.BinaryPrefix;
        table[TinyhandConstants.ModifierPrefix] = CharClass.Modifier;
        table[TinyhandConstants.IdentifierPrefix] = CharClass.At;
        table[0xC2] = CharClass.MultiByte;
        table[0xE2] = CharClass.MultiByte;
        table[0xE3] = CharClass.MultiByte;
        table[TinyhandConstants.LeftParenthesis] = CharClass.Invalid;
        table[TinyhandConstants.RightParenthesis] = CharClass.Invalid;
        return table;
    }

    /// <summary>
    /// The open groups. The first entry is the top level group, whose brackets are omitted or do not exist. The group stack of the text limits the depth.
    /// </summary>
    [InlineArray(TinyhandGroupStack.MaxDepth + 1)]
    private struct OpenGroups
    {
        private OpenGroup group;
    }

    /// <summary>
    /// Converts UTF-8 text to a sequence of byte with a lexer specialized for this conversion.<br/>
    /// It recognizes exactly the same syntax as <see cref="TinyhandUtf8Reader"/>, but does not materialize atoms it does not need
    /// (separators, comments, modifiers) and writes the values straight into the output buffer.<br/>
    /// It keeps the few variables that change with every token in registers. For this reason, scans and rare tokens are separate methods,
    /// and an error has no position (<see cref="FromUtf8ToBinary(ReadOnlySpan{byte}, bool, ref BinaryBuffer, int)"/> takes the message from the reader).
    /// </summary>
    /// <returns><see langword="false"/> if a brace is not closed, or if a group has equals signs, but not every item is "key = value".</returns>
    private static bool FromUtf8ToBinaryFast(ReadOnlySpan<byte> utf8, bool omitTopLevelBracket, ref BinaryBuffer buffer)
    {
        if (utf8.StartsWith(TinyhandConstants.Utf8Bom))
        { // Ignore UTF-8 BOM
            utf8 = utf8.Slice(TinyhandConstants.Utf8Bom.Length);
        }

        ref byte src = ref MemoryMarshal.GetReference(utf8);
        ref byte classTable = ref MemoryMarshal.GetArrayDataReference(CharClassTable);
        var length = utf8.Length;
        var p = 0; // The position in the text.
        var lineStart = 0; // The start of the line until its first token has been read, then -1.
        var groupStack = default(TinyhandGroupStack);

        var array = buffer.Array;
        var position = 0; // The position in the binary.
        Unsafe.SkipInit(out OpenGroups groups);
        ref var group = ref groups[0]; // The innermost group.
        group = default;

        byte b;
        byte cls;
        int count;

        if (omitTopLevelBracket)
        {// The header of the top level group.
            array = EnsureCapacity(ref buffer, array, position, 1);
            position = 1;
        }

Loop:
        if (p >= length)
        { // No data left.
            groupStack.TerminateIndent();
            if (groupStack.HasGroup)
            {
                goto Group;
            }

            goto Done;
        }

        b = Unsafe.Add(ref src, p);
        cls = Unsafe.Add(ref classTable, b);
        if (cls == CharClass.Blank)
        {
            p++;
            goto Loop;
        }

        if (lineStart >= 0 && cls >= CharClass.FirstToken)
        {
            goto Indent;
        }

Dispatch:
        switch (cls)
        {
            case CharClass.LineFeed:
                p++;
                lineStart = p;
                goto Loop;

            case CharClass.Slash: // // or /*
            case CharClass.Sharp: // #
                {
                    p = SkipComment(utf8, p, out var newLineStart);
                    if (newLineStart >= 0)
                    {
                        lineStart = newLineStart;
                    }

                    goto Loop;
                }

            case CharClass.MultiByte:
                {
                    var n = GetWhiteSpaceLength(ref src, p, length, out var isLineBreak);
                    if (n > 0)
                    {
                        p += n;
                        if (isLineBreak)
                        {
                            lineStart = p;
                        }

                        goto Loop;
                    }

                    // Otherwise the byte starts an identifier.
                    if (lineStart >= 0)
                    {
                        goto Indent;
                    }

                    goto RawToken;
                }

            case CharClass.OpenBrace: // {
                groupStack.AddOpenBracket();
                p++;
                goto Group;

            case CharClass.CloseBrace: // }
                groupStack.AddCloseBracket();
                p++;
                goto Group;

            case CharClass.EqualsSign: // =
                if (!group.HasKey)
                {
                    return false;
                }

                group.AssignmentCount++;
                p++;
                goto Loop;

            case CharClass.Quote: // "string" or 'string'
                // An empty string can use the same path unless a third quote starts a multiline string.
                if (Vector256.IsHardwareAccelerated && length - p > Vector256<byte>.Count)
                {// Most of the strings are short: copy 32 bytes and find the end, without a branch that depends on the length.
                    array = EnsureCapacity(ref buffer, array, position, Vector256<byte>.Count + 1);
                    var vector = Vector256.LoadUnsafe(ref src, (nuint)(p + 1));
                    ref var destination = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), position);
                    vector.StoreUnsafe(ref destination, 1);
                    count = BitOperations.TrailingZeroCount(GetEndOfRunMask(vector, b));
                    if (count < Vector256<byte>.Count && Unsafe.Add(ref src, p + 1 + count) == b && (count != 0 || Unsafe.Add(ref src, p + 2) != b))
                    {
                        destination = (byte)(MessagePackCode.MinFixStr | count);
                        position += count + 1;
                        p += count + 2;
                        goto ItemWritten;
                    }
                }
                else if (Vector128.IsHardwareAccelerated && length - p > Vector128<byte>.Count)
                {// Near the end of the text, or without 256-bit vectors.
                    array = EnsureCapacity(ref buffer, array, position, Vector128<byte>.Count + 1);
                    var vector = Vector128.LoadUnsafe(ref src, (nuint)(p + 1));
                    ref var destination = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), position);
                    vector.StoreUnsafe(ref destination, 1);
                    count = BitOperations.TrailingZeroCount(GetEndOfRunMask(vector, b));
                    if (count < Vector128<byte>.Count && Unsafe.Add(ref src, p + 1 + count) == b && (count != 0 || Unsafe.Add(ref src, p + 2) != b))
                    {
                        destination = (byte)(MessagePackCode.MinFixStr | count);
                        position += count + 1;
                        p += count + 2;
                        goto ItemWritten;
                    }
                }

                {
                    p = WriteString(utf8, p + 1, ref buffer, position, out var newPosition);
                    position = newPosition;
                    array = buffer.Array;
                    goto ItemWritten;
                }

            case CharClass.Plus:
                if (length - p >= 2 && Unsafe.Add(ref src, p + 1) == TinyhandConstants.Space)
                {// "+ ": an indented group.
                    groupStack.AddIndent();
                    p += 2;
                    goto Group;
                }

                goto Number;

            case CharClass.Digit:
                {
                    // Keep the first digit for short numbers. Decode full runs in blocks of eight.
                    var q = p + 1;
                    ulong value = (uint)(b - '0');
                    if (BitConverter.IsLittleEndian && length - p >= 8 && ReadDigitBlock(ref Unsafe.Add(ref src, p), out var digits) == 0)
                    {
                        value = ParseEightDigits(digits);
                        q = p + 8;
                        if (length - q >= 8 && ReadDigitBlock(ref Unsafe.Add(ref src, q), out digits) == 0)
                        {
                            value = (value * 100_000_000) + ParseEightDigits(digits);
                            q += 8;
                        }
                    }

                    q = ReadRemainingDigits(ref src, q, length, ref value);

                    // Up to 19 digits always fit. A 20-digit number starting with 1 wraps below 10^19 on overflow.
                    if (q - p >= 20 && (q - p != 20 || b != '1' || value < 10_000_000_000_000_000_000UL))
                    {
                        goto Number;
                    }

                    if (q < length && !IsDelimiter(ref src, q, length))
                    {
                        goto Number;
                    }

                    array = EnsureCapacity(ref buffer, array, position, 9);
                    position = WriteUInt64(array, position, value);
                    p = q;
                    goto ItemWritten;
                }

            case CharClass.Hyphen:
                {
                    var q = ReadNegativeMagnitude(ref src, p + 1, length, out var value);
                    if (q == p + 1 || value > (1UL << 63) || (q < length && !IsDelimiter(ref src, q, length)))
                    {
                        goto Number;
                    }

                    array = EnsureCapacity(ref buffer, array, position, 9);
                    position = WriteNegative(array, position, unchecked(0 - value));
                    p = q;
                    goto ItemWritten;
                }

            case CharClass.BinaryPrefix: // b"Base64" or b'Base64'
                if (length - p >= 2 && Unsafe.Add(ref src, p + 1) is TinyhandConstants.Quote or TinyhandConstants.SingleQuote)
                {
                    p = WriteBinary(utf8, p + 2, ref buffer, position, out var newPosition);
                    position = newPosition;
                    array = buffer.Array;
                    goto ItemWritten;
                }

                goto RawToken;

            case CharClass.Modifier: // &i32, &key, &required
                p = SkipModifier(utf8, p);
                goto Loop;

            case CharClass.At: // @ Special Identifier
                {
                    p = WriteSpecialIdentifier(utf8, p, ref buffer, position, out var newPosition);
                    position = newPosition;
                    array = buffer.Array;
                    goto ItemWritten;
                }

            case CharClass.Invalid: // ( )
                ThrowInvalidText();
                goto Loop;

            default: // CharClass.Other: identifier, null, true, false, double.NaN...
                goto RawToken;
        }

Indent:
        {// The first token of a line: the indentation opens or closes indented groups.
            var indent = p - lineStart;
            lineStart = -1;
            if (indent != groupStack.Depth * 2 && b != TinyhandConstants.CloseBrace)
            {// A closing brace can have any indentation. It closes the indented groups in its own group.
                if (groupStack.TrySetIndent(indent) is not null)
                {
                    ThrowInvalidText();
                }

                if (groupStack.HasGroup)
                {
                    goto Group;
                }
            }

            goto Dispatch;
        }

Number:
        {// General number: sign, fraction, exponent, long digit runs.
            array = EnsureCapacity(ref buffer, array, position, 9);
            var end = WriteNumber(utf8, p, array, position, out var newPosition);
            if (end < 0)
            {// Not a number: an identifier such as "123abc".
                goto RawToken;
            }

            position = newPosition;
            p = end;
            goto ItemWritten;
        }

RawToken:
        {// identifier, null, true, false, double.NaN, double.PositiveInfinity, double.NegativeInfinity
            if (Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && length - p >= Vector128<byte>.Count)
            {// Most of the identifiers are short: copy 16 bytes and find the end at the same time.
                array = EnsureCapacity(ref buffer, array, position, Vector128<byte>.Count + 1);
                var vector = Vector128.LoadUnsafe(ref Unsafe.Add(ref src, p));
                ref var destination = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), position);
                vector.StoreUnsafe(ref destination, 1);
                count = BitOperations.TrailingZeroCount(GetDelimiterMask(vector));
                if (count < Vector128<byte>.Count && Unsafe.Add(ref src, p + count) < 0x80)
                {// The token ends with an ordinary delimiter.
                    if ((uint)(count - 4) <= 1)
                    {
                        var code = GetLiteralCode(vector.AsUInt64().ToScalar() << (64 - (count * 8)));
                        if (code != 0)
                        {
                            destination = (byte)code;
                            position++;
                            p += count;
                            goto ItemWritten;
                        }
                    }

                    if (b != (byte)'d' || count < TinyhandConstants.DoubleNaNSpan.Length)
                    {
                        destination = (byte)(MessagePackCode.MinFixStr | count);
                        position += count + 1;
                        p += count;
                        goto ItemWritten;
                    }
                }
            }

            {
                p = WriteToken(utf8, p, ref buffer, position, out var newPosition);
                position = newPosition;
                array = buffer.Array;
            }
        }

ItemWritten:
        group.ItemCount++;
        if (p < length)
        {// What usually follows: "=", or ", ".
            b = Unsafe.Add(ref src, p);
            if (b == TinyhandConstants.EqualsSign)
            {
                if (!group.HasKey)
                {
                    return false;
                }

                group.AssignmentCount++;
                p++;
            }
            else if (b == TinyhandConstants.Separator)
            {
                p++;
                if (p < length && Unsafe.Add(ref src, p) == TinyhandConstants.Space)
                {
                    p++;
                }
            }
        }

        goto Loop;

Group:
// Braces and changes of the indentation are stored in the group stack.
        do
        {
            if (groupStack.GetGroup() == TinyhandAtomType.StartGroup)
            {
                array = EnsureCapacity(ref buffer, array, position, 1);
                group = ref Unsafe.Add(ref group, 1);
                group.HeaderPosition = position;
                group.ItemCount = 0;
                group.AssignmentCount = 0;
                position++;
            }
            else
            {// EndGroup
                if (!group.IsRegular)
                {
                    return false;
                }

                array = FinalizeGroup(in group, ref buffer, array, ref position, null);
                group = ref Unsafe.Subtract(ref group, 1);
                group.ItemCount++;
            }
        }
        while (groupStack.HasGroup);
        goto Loop;

Done:
        if (!Unsafe.AreSame(ref group, ref groups[0]) || !group.IsRegular)
        {// The groups that are opened by the indentation have been closed, so a brace is open.
            return false;
        }

        if (omitTopLevelBracket)
        {
            array = FinalizeGroup(in group, ref buffer, array, ref position, null);
        }

        buffer.Length = position;
        return true;
    }

    /// <summary>
    /// Skips a comment.
    /// </summary>
    /// <param name="utf8">The text.</param>
    /// <param name="position">The position of the comment.</param>
    /// <param name="lineStart">The start of the last line in or directly after the comment, or -1 if the line does not end.</param>
    /// <returns>The position after the comment.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SkipComment(ReadOnlySpan<byte> utf8, int position, out int lineStart)
    {
        lineStart = -1;
        var first = utf8[position++];
        if (position == utf8.Length)
        { // No data left.
            if (first == TinyhandConstants.Slash)
            {// A single slash is not a comment.
                ThrowInvalidText();
            }

            return position;
        }

        if (first == TinyhandConstants.Slash)
        {
            if (utf8[position] == TinyhandConstants.Asterisk)
            { // Multi line comment.
                position++; // Skip asterisk, so that "/*/" does not close the comment.
                var end = utf8.Slice(position).IndexOf("*/"u8);
                var comment = end < 0 ? utf8.Slice(position) : utf8.Slice(position, end);
                while (true)
                {
                    var next = TinyhandTextScanner.IndexOfLineBreak(comment, out var lineBreakLength);
                    if (next < 0)
                    {
                        break;
                    }

                    position += next + lineBreakLength;
                    comment = comment.Slice(next + lineBreakLength);
                    lineStart = position;
                }

                // The comment may be terminated by the end of the data.
                return end < 0 ? utf8.Length : position + comment.Length + 2;
            }
            else if (utf8[position] != TinyhandConstants.Slash)
            { // Unexpected character.
                ThrowInvalidText();
            }
        }

        // Single line comment.
        var index = TinyhandTextScanner.IndexOfLineBreak(utf8.Slice(position), out var length);
        if (index < 0)
        {// The comment is terminated by the end of the data.
            return utf8.Length;
        }

        lineStart = position + index + length;
        return lineStart;
    }

    /// <summary>
    /// Writes a string that is long, has escape sequences, or is at the end of the text.
    /// </summary>
    /// <param name="utf8">The text.</param>
    /// <param name="start">The position after the opening quote.</param>
    /// <param name="buffer">The buffer.</param>
    /// <param name="position">The position in the buffer.</param>
    /// <param name="newPosition">The position after the string in the buffer.</param>
    /// <returns>The position after the closing quote.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteString(ReadOnlySpan<byte> utf8, int start, ref BinaryBuffer buffer, int position, out int newPosition)
    {
        ref var src = ref MemoryMarshal.GetReference(utf8);
        var length = utf8.Length;
        var array = buffer.Array;
        var quote = Unsafe.Add(ref src, start - 1);
        if (length - start >= 2 && Unsafe.Add(ref src, start) == quote && Unsafe.Add(ref src, start + 1) == quote)
        {// """Triple quoted string""". Multi-line literal.
            start += 2;
            var end = TinyhandTextScanner.FindEndOfLiteral(utf8, start, quote);
            if (end >= length || Unsafe.Add(ref src, end) != quote)
            {
                ThrowInvalidText();
            }

            var literal = utf8.Slice(start, end - start);
            array = EnsureCapacity(ref buffer, array, position, literal.Length + 5);
            position = WriteStringHeader(array, position, literal.Length);
            literal.CopyTo(array.AsSpan(position));
            newPosition = position + literal.Length;
            return end + 3;
        }

        var p = FindEndOfRun(ref src, start, length, quote); // The end of the string, or its first escape sequence.
        var count = p - start;
        if (p < length && Unsafe.Add(ref src, p) == quote)
        {// Verbatim.
            array = EnsureCapacity(ref buffer, array, position, count + 5 + Vector256<byte>.Count);
            position = WriteStringHeader(array, position, count);
            newPosition = position + count;
            ref var from = ref Unsafe.Add(ref src, start);
            ref var to = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), position);
            if (count > 256 || length - p < Vector256<byte>.Count)
            {
                Unsafe.CopyBlockUnaligned(ref to, ref from, (uint)count);
            }
            else
            {// The bytes behind the string are overwritten later.
                for (var i = 0; i < count; i += Vector256<byte>.Count)
                {
                    Vector256.LoadUnsafe(ref from, (nuint)i).StoreUnsafe(ref to, (nuint)i);
                }
            }

            return p + 1;
        }

        // Copy the string, find its end, and replace the escape sequences in one pass. The length of the header is not known yet, so it is estimated.
        const int MaxHeaderLength = 5;
        var expectedHeaderLength = GetStringHeaderLength(count + 1);
        var contentPosition = position + expectedHeaderLength;
        array = EnsureCapacity(ref buffer, array, contentPosition, count);
        utf8.Slice(start, count).CopyTo(array.AsSpan(contentPosition));
        var q = contentPosition + count;
        while (true)
        {
            array = EnsureCapacity(ref buffer, array, q, Vector256<byte>.Count + MaxHeaderLength);
            if (p < length && Unsafe.Add(ref src, p) == TinyhandConstants.BackSlash)
            {
                // Avoid a vector load for each of several consecutive escapes.
                goto Escape;
            }

            if (Vector256.IsHardwareAccelerated && length - p >= Vector256<byte>.Count)
            {
                var vector = Vector256.LoadUnsafe(ref src, (nuint)p);
                vector.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(array), (nuint)q);
                var mask = GetEndOfRunMask(vector, quote);
                if (mask == 0)
                {
                    p += Vector256<byte>.Count;
                    q += Vector256<byte>.Count;
                    continue;
                }

                var run = BitOperations.TrailingZeroCount(mask);
                p += run;
                q += run;
            }
            else if (Vector128.IsHardwareAccelerated && length - p >= Vector128<byte>.Count)
            {
                var vector = Vector128.LoadUnsafe(ref src, (nuint)p);
                vector.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(array), (nuint)q);
                var mask = GetEndOfRunMask(vector, quote);
                if (mask == 0)
                {
                    p += Vector128<byte>.Count;
                    q += Vector128<byte>.Count;
                    continue;
                }

                var run = BitOperations.TrailingZeroCount(mask);
                p += run;
                q += run;
            }
            else if (p >= length)
            {// The closing quote is missing.
                ThrowInvalidText();
            }

Escape:
            var b = Unsafe.Add(ref src, p++);
            if (b == quote)
            {
                break;
            }
            else if (b == TinyhandConstants.BackSlash)
            {
                if (p >= length)
                {
                    ThrowInvalidText();
                }

                b = Unsafe.Add(ref src, p++);
                if (b == (byte)'u')
                {// \uXXXX, or \uXXXX\uXXXX if the first one is a high surrogate.
                    var sequence = utf8.Slice(p - 2);
                    var sequenceLength = sequence.Length >= 6 && (sequence[2] | 0x20) == 'd' && (sequence[3] | 0x20) is '8' or '9' or 'a' or 'b' ? 12 : 6;
                    TinyhandHelper.Unescape(sequence.Slice(0, Math.Min(sequence.Length, sequenceLength)), array.AsSpan(q), out var written); // Throws if the sequence is not valid.
                    p += sequenceLength - 2;
                    q += written;
                    continue;
                }

                b = Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(UnescapeTable), b);
            }
            else if (b < TinyhandConstants.Space)
            {
                ThrowInvalidText();
            }

            Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), q++) = b;
        }

        count = q - contentPosition;
        var headerLength = GetStringHeaderLength(count);
        if (headerLength != expectedHeaderLength)
        {
            Array.Copy(array, contentPosition, array, position + headerLength, count);
        }

        newPosition = WriteStringHeader(array, position, count) + count;
        return p;
    }

    /// <summary>
    /// Finds the first quote, backslash, or control character.
    /// </summary>
    /// <returns>The position, or the length of the text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FindEndOfRun(ref byte src, int p, int length, byte quote)
    {// Not p += TrailingZeroCount(mask) for every vector: the next read would have to wait for it.
        uint mask;
        if (Vector256.IsHardwareAccelerated)
        {
            for (; length - p >= Vector256<byte>.Count; p += Vector256<byte>.Count)
            {
                mask = GetEndOfRunMask(Vector256.LoadUnsafe(ref src, (nuint)p), quote);
                if (mask != 0)
                {
                    return p + BitOperations.TrailingZeroCount(mask);
                }
            }
        }

        if (Vector128.IsHardwareAccelerated && length >= Vector128<byte>.Count)
        {
            for (; length - p >= Vector128<byte>.Count; p += Vector128<byte>.Count)
            {
                mask = GetEndOfRunMask(Vector128.LoadUnsafe(ref src, (nuint)p), quote);
                if (mask != 0)
                {
                    return p + BitOperations.TrailingZeroCount(mask);
                }
            }

            // The last bytes of the text, together with bytes before them.
            mask = GetEndOfRunMask(Vector128.LoadUnsafe(ref src, (nuint)(length - Vector128<byte>.Count)), quote) >> (Vector128<byte>.Count - (length - p));
            return mask != 0 ? p + BitOperations.TrailingZeroCount(mask) : length;
        }

        while (p < length)
        {
            var b = Unsafe.Add(ref src, p);
            if (b == quote || b == TinyhandConstants.BackSlash || b < TinyhandConstants.Space)
            {
                break;
            }

            p++;
        }

        return p;
    }

    /// <summary>
    /// Gets a bit for every quote, backslash, and control character.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetEndOfRunMask(Vector128<byte> vector, byte quote)
        => (Vector128.Equals(vector, Vector128.Create(quote)) |
            Vector128.Equals(vector, Vector128.Create(TinyhandConstants.BackSlash)) |
            Vector128.LessThan(vector, Vector128.Create(TinyhandConstants.Space))).ExtractMostSignificantBits();

    /// <summary>
    /// Gets a bit for every quote, backslash, and control character.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetEndOfRunMask(Vector256<byte> vector, byte quote)
        => (Vector256.Equals(vector, Vector256.Create(quote)) |
            Vector256.Equals(vector, Vector256.Create(TinyhandConstants.BackSlash)) |
            Vector256.LessThan(vector, Vector256.Create(TinyhandConstants.Space))).ExtractMostSignificantBits();

    /// <summary>
    /// Writes b"Base64".
    /// </summary>
    /// <param name="utf8">The text.</param>
    /// <param name="start">The position after the opening quote.</param>
    /// <param name="buffer">The buffer.</param>
    /// <param name="position">The position in the buffer.</param>
    /// <param name="newPosition">The position after the binary.</param>
    /// <returns>The position after the closing quote.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteBinary(ReadOnlySpan<byte> utf8, int start, ref BinaryBuffer buffer, int position, out int newPosition)
    {
        var quote = utf8[start - 1];
        var end = TinyhandTextScanner.FindEndOfString(utf8, start, quote, out var hasEscape);
        if (hasEscape || end >= utf8.Length || utf8[end] != quote)
        {
            ThrowInvalidText();
        }

        var base64 = utf8.Slice(start, end - start);
        var decodedLength = Arc.Crypto.FastBase64Url.GetDecodedLength(base64);
        var array = EnsureCapacity(ref buffer, buffer.Array, position, decodedLength + 5);
        position = WriteBinHeader(array, position, decodedLength);
        if (!Arc.Crypto.FastBase64Url.TryDecode(base64, array.AsSpan(position, decodedLength), out var written) ||
            written != decodedLength)
        {
            ThrowInvalidText();
        }

        newPosition = position + decodedLength;
        return end + 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SkipModifier(ReadOnlySpan<byte> utf8, int position)
    {
        var end = ScanToken(ref MemoryMarshal.GetReference(utf8), position, utf8.Length);
        if (!TinyhandHelper.ModifierTable.TryGetValue(utf8.Slice(position + 1, end - position - 1), out _))
        {
            ThrowInvalidText();
        }

        return end;
    }

    /// <summary>
    /// Writes @identifier.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteSpecialIdentifier(ReadOnlySpan<byte> utf8, int start, ref BinaryBuffer buffer, int position, out int newPosition)
    {
        var end = ScanToken(ref MemoryMarshal.GetReference(utf8), start, utf8.Length);
        var identifier = utf8.Slice(start, end - start);
        if (identifier.Length < 2 || TinyhandHelper.IsDigit(identifier[1]) || identifier[1] == TinyhandConstants.Plus || identifier[1] == TinyhandConstants.Hyphen)
        { // Empty, or a number.
            ThrowInvalidText();
        }

        var array = EnsureCapacity(ref buffer, buffer.Array, position, identifier.Length + 5);
        position = WriteStringHeader(array, position, identifier.Length);
        identifier.CopyTo(array.AsSpan(position));
        newPosition = position + identifier.Length;
        return end;
    }

    /// <summary>
    /// Writes a token that is long, is at the end of the text, or contains a byte of a multi-byte character that looks like a white space: an identifier, null, true, false, or a floating-point number that is not finite.
    /// </summary>
    /// <returns>The position after the token.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteToken(ReadOnlySpan<byte> utf8, int start, ref BinaryBuffer buffer, int position, out int newPosition)
    {
        var end = ScanToken(ref MemoryMarshal.GetReference(utf8), start, utf8.Length);
        var token = utf8.Slice(start, end - start);
        Debug.Assert(token.Length > 0, "The first byte is neither a white space nor a delimiter.");
        var array = EnsureCapacity(ref buffer, buffer.Array, position, token.Length + 9);
        var code = token.Length is 4 or 5 ? GetLiteralCode(((ulong)BinaryPrimitives.ReadUInt32LittleEndian(token) << (64 - (token.Length * 8))) | (token.Length == 5 ? (ulong)token[4] << 56 : 0)) : 0;
        if (code != 0)
        {
            array[position] = (byte)code;
            newPosition = position + 1;
        }
        else if (token[0] == (byte)'d' && TryGetNonFinite(token, out var doubleValue))
        {
            array[position] = MessagePackCode.Float64;
            BinaryPrimitives.WriteDoubleBigEndian(array.AsSpan(position + 1), doubleValue);
            newPosition = position + 9;
        }
        else
        {
            position = WriteStringHeader(array, position, token.Length);
            token.CopyTo(array.AsSpan(position));
            newPosition = position + token.Length;
        }

        return end;
    }

    /// <summary>
    /// Gets the code of null, true, and false without a branch, because the values are often unpredictable.
    /// </summary>
    /// <param name="word">The four or five characters. The last one is in the highest byte, and the bytes below the first one are 0.</param>
    /// <returns>The code, or 0 if the word is another one.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetLiteralCode(ulong word)
        => (-(word == 0x6C6C_756E_0000_0000 ? 1 : 0) & MessagePackCode.Nil) |
            (-(word == 0x6575_7274_0000_0000 ? 1 : 0) & MessagePackCode.True) |
            (-(word == 0x6573_6C61_6600_0000 ? 1 : 0) & MessagePackCode.False);

    // Return start for an empty run or a possible overflow. The general parser handles these tokens.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ReadNegativeMagnitude(ref byte src, int start, int length, out ulong value)
    {
        var q = start;
        if (BitConverter.IsLittleEndian && length - q >= 8)
        {
            var mask = ReadDigitBlock(ref Unsafe.Add(ref src, q), out var digits);
            var digitCount = BitOperations.TrailingZeroCount(mask) >> 3;

            // Pad a short run on the left with zero digits.
            value = ParseEightDigits(digits << (64 - (digitCount * 8)));
            q += digitCount;
            if (digitCount < 8)
            {
                return q;
            }

            if (length - q >= 8 && ReadDigitBlock(ref Unsafe.Add(ref src, q), out digits) == 0)
            {
                value = (value * 100_000_000) + ParseEightDigits(digits);
                q += 8;
            }
        }
        else
        {
            value = 0;
        }

        q = ReadRemainingDigits(ref src, q, length, ref value);
        return q - start <= 19 ? q : start;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ReadRemainingDigits(ref byte src, int q, int length, ref ulong value)
    {
        for (; q < length; q++)
        {
            var d = (uint)(Unsafe.Add(ref src, q) - '0');
            if (d > 9)
            {
                break;
            }

            value = unchecked((value * 10) + d);
        }

        return q;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ReadDigitBlock(ref byte source, out ulong digits)
    {
        // The first non-digit sets its high bit on subtraction (below '0') or addition (above '9').
        // Borrows or carries into later bytes do not affect the first match.
        var bytes = Unsafe.ReadUnaligned<ulong>(ref source);
        digits = unchecked(bytes - AsciiZeros);
        return (digits | unchecked(bytes + 0x4646_4646_4646_4646)) & 0x8080_8080_8080_8080;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ParseEightDigits(ulong digits)
    {
        // SWAR: combine adjacent digits into four pairs, then weight alternating pairs in parallel.
        const ulong Mask = 0x0000_00FF_0000_00FF;
        const ulong EvenWeights = (1_000_000UL << 32) | 100;
        const ulong OddWeights = (10_000UL << 32) | 1;
        unchecked
        {
            var pairs = (digits * 10) + (digits >> 8);
            return (uint)((((pairs & Mask) * EvenWeights) + (((pairs >> 16) & Mask) * OddWeights)) >> 32);
        }
    }

    /// <summary>
    /// Handles fractions, exponents and tokens outside the integer fast path.
    /// </summary>
    /// <param name="utf8">The text.</param>
    /// <param name="start">The position of the number.</param>
    /// <param name="array">The buffer. 9 bytes must be available.</param>
    /// <param name="position">The position in the buffer.</param>
    /// <param name="newPosition">The position after the number in the buffer.</param>
    /// <returns>The position after the number, or -1 if the token is an identifier.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteNumber(ReadOnlySpan<byte> utf8, int start, byte[] array, int position, out int newPosition)
    {
        var end = ScanToken(ref MemoryMarshal.GetReference(utf8), start, utf8.Length);
        var token = utf8.Slice(start, end - start);
        newPosition = position + 9;
        if (TryParseDouble(token, out var doubleResult))
        {
            array[position] = MessagePackCode.Float64;
            BinaryPrimitives.WriteDoubleBigEndian(array.AsSpan(position + 1), doubleResult);
            return end;
        }

        var isDouble = false;
        foreach (var x in token)
        {
            if (TinyhandHelper.IsDigit(x))
            {// Most of the bytes are digits.
                continue;
            }
            else if (x == '.' || x == 'e' || x == 'E')
            {
                isDouble = true;
            }
            else if (x != '+' && x != '-')
            {
                return -1;
            }
        }

        // The whole token must be consumed; otherwise a value like "1.2.3" would silently become 1.2.
        if (isDouble)
        {
            if (Utf8Parser.TryParse(token, out doubleResult, out var bytesConsumed) && bytesConsumed == token.Length)
            {
                array[position] = MessagePackCode.Float64;
                BinaryPrimitives.WriteDoubleBigEndian(array.AsSpan(position + 1), doubleResult);
                return end;
            }
        }
        else
        {
            if (TinyhandUtf8Reader.TryParseInt64Fast(token, out var longResult) ||
                (Utf8Parser.TryParse(token, out longResult, out var bytesConsumed) && bytesConsumed == token.Length))
            {// long
                newPosition = WriteInt64(array, position, longResult);
                return end;
            }

            if (Utf8Parser.TryParse(token, out ulong ulongResult, out bytesConsumed) && bytesConsumed == token.Length)
            {// Maybe ulong...
                newPosition = WriteUInt64(array, position, ulongResult);
                return end;
            }
        }

        ThrowInvalidText(); // Not a valid number.
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryGetNonFinite(ReadOnlySpan<byte> token, out double value)
    {
        if (token.SequenceEqual(TinyhandConstants.DoubleNaNSpan))
        {
            value = double.NaN;
            return true;
        }
        else if (token.SequenceEqual(TinyhandConstants.DoublePositiveInfinitySpan))
        {
            value = double.PositiveInfinity;
            return true;
        }
        else if (token.SequenceEqual(TinyhandConstants.DoubleNegativeInfinitySpan))
        {
            value = double.NegativeInfinity;
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>
    /// Returns the position of the first white space or delimiter at or after <paramref name="position"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ScanToken(ref byte src, int position, int length)
    {
        while (Vector128.IsHardwareAccelerated && length - position >= Vector128<byte>.Count)
        {
            var mask = GetDelimiterMask(Vector128.LoadUnsafe(ref src, (nuint)position));
            if (mask == 0)
            {
                position += Vector128<byte>.Count;
                continue;
            }

            position += BitOperations.TrailingZeroCount(mask);
            if (Unsafe.Add(ref src, position) < 0x80 || GetWhiteSpaceLength(ref src, position, length, out _) > 0)
            {
                return position;
            }

            position++;
        }

        for (; position < length; position++)
        {
            // UTF-8 first byte table. 0:other, 1:may be white space, 2:white space, 3:delimiters
            var tv = TinyhandConstants.FirstByteTable[Unsafe.Add(ref src, position)];
            if (tv == 0)
            {
                continue;
            }
            else if (tv >= 2 || GetWhiteSpaceLength(ref src, position, length, out _) > 0)
            {
                break;
            }
        }

        return position;
    }

    /// <summary>
    /// Determines whether the byte at <paramref name="position"/> terminates a token (white space or delimiter).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsDelimiter(ref byte src, int position, int length)
    {
        // UTF-8 first byte table. 0:other, 1:may be white space, 2:white space, 3:delimiters
        var tv = TinyhandConstants.FirstByteTable[Unsafe.Add(ref src, position)];
        return tv >= 2 || (tv != 0 && GetWhiteSpaceLength(ref src, position, length, out _) > 0);
    }

    /// <summary>
    /// Gets the length of the multi-byte white space at <paramref name="position"/>, or 0 if there is none.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int GetWhiteSpaceLength(ref byte src, int position, int length, out bool isLineBreak)
    {
        isLineBreak = false;
        var remaining = length - position;
        var first = Unsafe.Add(ref src, position);
        if (first == 0xC2)
        {
            if (remaining >= 2 && Unsafe.Add(ref src, position + 1) == 0xA0)
            { // U+00A0 (C2 A0)
                return 2;
            }
        }
        else if (remaining >= 3 && Unsafe.Add(ref src, position + 1) == 0x80)
        {
            var third = Unsafe.Add(ref src, position + 2);
            if (first == 0xE2)
            {
                if (third == 0xA8 || third == 0xA9)
                {// U+2028- U+2029, E2 80 A8 to E2 80 A9
                    isLineBreak = true;
                    return 3;
                }
                else if (third >= 0x80 && third <= 0x8A)
                {// U+2000 to U+200A, E2 80 80 to E2 80 8A
                    return 3;
                }
            }
            else if (first == 0xE3 && third == 0x80)
            { // U+3000, E3 80 80
                return 3;
            }
        }

        return 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetStringHeaderLength(int byteCount)
        => byteCount <= MessagePackRange.MaxFixStringLength ? 1 : byteCount <= byte.MaxValue ? 2 : byteCount <= ushort.MaxValue ? 3 : 5;

    /// <summary>
    /// Stops the conversion. The caller takes the message and the position from the reader.
    /// </summary>
    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowInvalidText()
        => throw new TinyhandException("Invalid Tinyhand syntax.");
}
