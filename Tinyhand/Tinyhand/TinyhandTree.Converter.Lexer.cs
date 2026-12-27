// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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
        int start; // The string to write.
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
                start = p + 1;
                if (length - start >= 2 && Unsafe.Add(ref src, start) == b && Unsafe.Add(ref src, start + 1) == b)
                { // """Triple quoted string""". Multi-line literal.
                    start += 2;
                    count = FindEndOfLiteral(utf8, start, b) - start;
                    p = start + count + 3;
                    goto WriteString;
                }

                count = TinyhandTextScanner.FindEndOfShortString(utf8, start, b);
                if (count < 0)
                {
                    count = FindEndOfString(utf8, start, b);
                }

                if (count >= 0)
                {// Verbatim.
                    p = count + 1;
                    count -= start;
                    goto WriteString;
                }

                p = ~count + 1;
                position = WriteEscapedString(utf8.Slice(start, ~count - start), ref buffer, position);
                array = buffer.Array;
                goto ItemWritten;

            case CharClass.Digit:
                {
                    // A token made of digits only (at most 18) is scanned and parsed in one pass.
                    ulong value = (uint)(b - '0');
                    var q = p + 1;
                    for (; q < length; q++)
                    {
                        var d = (uint)(Unsafe.Add(ref src, q) - '0');
                        if (d > 9)
                        {
                            break;
                        }

                        value = (value * 10) + d;
                    }

                    if ((q - p) <= 18 && (q == length || IsDelimiter(ref src, q, length)))
                    {
                        p = q;
                        array = EnsureCapacity(ref buffer, array, position, 9);
                        position = WriteUInt64(array, position, value);
                        goto ItemWritten;
                    }

                    goto Number;
                }

            case CharClass.Plus:
                if (length - p >= 2 && Unsafe.Add(ref src, p + 1) == TinyhandConstants.Space)
                {// "+ ": an indented group.
                    groupStack.AddIndent();
                    p += 2;
                    goto Group;
                }

                goto Number;

            case CharClass.Hyphen:
                goto Number;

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
            var q = ScanToken(ref src, p, length);
            array = EnsureCapacity(ref buffer, array, position, 9);
            var newPosition = WriteNumber(utf8.Slice(p, q - p), array, position);
            if (newPosition < 0)
            {// Not a number: an identifier such as "123abc".
                goto RawToken;
            }

            position = newPosition;
            p = q;
            goto ItemWritten;
        }

RawToken:
        {// identifier, null, true, false, double.NaN, double.PositiveInfinity, double.NegativeInfinity
            start = p;
            p = ScanToken(ref src, p, length);
            count = p - start;
            Debug.Assert(count > 0, "The first byte is neither a white space nor a delimiter.");
            if (count is 4 or 5)
            {
                var v = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref src, start));
                if (!BitConverter.IsLittleEndian)
                {
                    v = BinaryPrimitives.ReverseEndianness(v);
                }

                byte code;
                if (count == 4)
                {// "null" or "true"
                    code = v == 0x6C6C756E ? MessagePackCode.Nil : v == 0x65757274 ? MessagePackCode.True : (byte)0;
                }
                else
                {// "false"
                    code = v == 0x736C6166 && Unsafe.Add(ref src, start + 4) == (byte)'e' ? MessagePackCode.False : (byte)0;
                }

                if (code != 0)
                {
                    array = EnsureCapacity(ref buffer, array, position, 1);
                    array[position++] = code;
                    goto ItemWritten;
                }
            }
            else if (b == (byte)'d' && count >= TinyhandConstants.DoubleNaNSpan.Length)
            {
                if (TryGetNonFinite(utf8.Slice(start, count), out var doubleValue))
                {
                    array = EnsureCapacity(ref buffer, array, position, 9);
                    array[position] = MessagePackCode.Float64;
                    BinaryPrimitives.WriteDoubleBigEndian(array.AsSpan(position + 1), doubleValue);
                    position += 9;
                    goto ItemWritten;
                }
            }
        }

WriteString:
        array = EnsureCapacity(ref buffer, array, position, count + 5);
        position = WriteStringHeader(array, position, count);
        CopySmall(ref Unsafe.Add(ref src, start), count, array, position);
        position += count;

ItemWritten:
        group.ItemCount++;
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
    /// Finds the closing quotes of a multi-line literal.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int FindEndOfLiteral(ReadOnlySpan<byte> utf8, int position, byte quote)
    {
        position = TinyhandTextScanner.FindEndOfLiteral(utf8, position, quote);
        if (position >= utf8.Length || utf8[position] != quote)
        {
            ThrowInvalidText();
        }

        return position;
    }

    /// <summary>
    /// Finds the closing quote of a single-line string.
    /// </summary>
    /// <returns>The position, or its bitwise complement if the string has escape sequences.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int FindEndOfString(ReadOnlySpan<byte> utf8, int position, byte quote)
    {
        position = TinyhandTextScanner.FindEndOfString(utf8, position, quote, out var hasEscape);
        if (position >= utf8.Length || utf8[position] != quote)
        {
            ThrowInvalidText();
        }

        return hasEscape ? ~position : position;
    }

    /// <summary>
    /// Unescapes a string straight into the buffer. The unescaped string is never longer than the escaped one.
    /// </summary>
    /// <returns>The position after the string.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteEscapedString(ReadOnlySpan<byte> utf8, ref BinaryBuffer buffer, int position)
    {
        var array = EnsureCapacity(ref buffer, buffer.Array, position, utf8.Length + 5);
        var headerLength = GetStringHeaderLength(utf8.Length);
        TinyhandHelper.Unescape(utf8, array.AsSpan(position + headerLength, utf8.Length), out var written);
        var actualHeaderLength = GetStringHeaderLength(written);
        if (actualHeaderLength != headerLength)
        {
            Array.Copy(array, position + headerLength, array, position + actualHeaderLength, written);
        }

        return WriteStringHeader(array, position, written) + written;
    }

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
        var end = FindEndOfString(utf8, start, utf8[start - 1]);
        if (end < 0)
        {// An escape sequence.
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
    /// Writes a number that is not a short run of digits.
    /// </summary>
    /// <returns>The position after the number, or -1 if the token is an identifier.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteNumber(ReadOnlySpan<byte> token, byte[] array, int position)
    {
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
            if (Utf8Parser.TryParse(token, out double doubleResult, out var bytesConsumed) && bytesConsumed == token.Length)
            {
                array[position] = MessagePackCode.Float64;
                BinaryPrimitives.WriteDoubleBigEndian(array.AsSpan(position + 1), doubleResult);
                return position + 9;
            }
        }
        else
        {
            if (TryParseInt64Fast(token, out var longResult) ||
                (Utf8Parser.TryParse(token, out longResult, out var bytesConsumed) && bytesConsumed == token.Length))
            {// long
                return WriteInt64(array, position, longResult);
            }

            if (Utf8Parser.TryParse(token, out ulong ulongResult, out bytesConsumed) && bytesConsumed == token.Length)
            {// Maybe ulong...
                return WriteUInt64(array, position, ulongResult);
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

    /// <summary>
    /// Parses "[+|-]digits" with at most 18 digits, which always fits in a <see cref="long"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryParseInt64Fast(ReadOnlySpan<byte> span, out long result)
    {
        var i = 0;
        var negative = false;
        if (span.Length > 0)
        {
            if (span[0] == (byte)'-')
            {
                negative = true;
                i = 1;
            }
            else if (span[0] == (byte)'+')
            {
                i = 1;
            }
        }

        var digits = span.Length - i;
        if ((uint)(digits - 1) >= 18)
        {// No digits, or too many for the fast path.
            result = 0;
            return false;
        }

        ulong value = 0;
        for (; i < span.Length; i++)
        {
            var d = (uint)(span[i] - '0');
            if (d > 9)
            {
                result = 0;
                return false;
            }

            value = (value * 10) + d;
        }

        result = negative ? -(long)value : (long)value;
        return true;
    }

    /// <summary>
    /// Copies bytes that are usually few (an identifier or a key) without the overhead of a memmove call.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopySmall(ref byte source, int length, byte[] array, int position)
    {
        ref byte destination = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(array), position);
        if (length > 16)
        {
            Unsafe.CopyBlockUnaligned(ref destination, ref source, (uint)length);
        }
        else if (length >= 8)
        {// The two copies may overlap.
            var first = Unsafe.ReadUnaligned<ulong>(ref source);
            var last = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, length - 8));
            Unsafe.WriteUnaligned(ref destination, first);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, length - 8), last);
        }
        else if (length >= 4)
        {
            var first = Unsafe.ReadUnaligned<uint>(ref source);
            var last = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, length - 4));
            Unsafe.WriteUnaligned(ref destination, first);
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref destination, length - 4), last);
        }
        else if (length > 0)
        {
            destination = source;
            Unsafe.Add(ref destination, length >> 1) = Unsafe.Add(ref source, length >> 1);
            Unsafe.Add(ref destination, length - 1) = Unsafe.Add(ref source, length - 1);
        }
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
