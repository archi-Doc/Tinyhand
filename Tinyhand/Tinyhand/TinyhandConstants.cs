// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;

#pragma warning disable SA1201 // Elements should appear in the correct order
#pragma warning disable SA1401 // Fields should be private
#pragma warning disable SA1516 // Elements should be separated by blank line

namespace Tinyhand;

/// <summary>
/// Defines the characters, keywords, and sizes that are used by the reader and the writer of Tinyhand text.
/// </summary>
public static class TinyhandConstants
{
    /// <summary>
    /// The character <c>{</c>, which starts a group.
    /// </summary>
    public const char OpenBraceChar = '{';

    /// <summary>
    /// The character <c>}</c>, which ends a group.
    /// </summary>
    public const char CloseBraceChar = '}';

    /// <summary>
    /// The character <c>{</c>, which starts a group.
    /// </summary>
    public const byte OpenBrace = (byte)OpenBraceChar;

    /// <summary>
    /// The character <c>}</c>, which ends a group.
    /// </summary>
    public const byte CloseBrace = (byte)CloseBraceChar;

    /// <summary>
    /// The character <c>[</c>, as a UTF-8 byte.
    /// </summary>
    public const byte OpenBracket = (byte)'[';

    /// <summary>
    /// The character <c>]</c>, as a UTF-8 byte.
    /// </summary>
    public const byte CloseBracket = (byte)']';

    /// <summary>
    /// The character space, as a UTF-8 byte.
    /// </summary>
    public const byte Space = (byte)' ';

    /// <summary>
    /// The character carriage return, as a UTF-8 byte.
    /// </summary>
    public const byte CarriageReturn = (byte)'\r';

    /// <summary>
    /// The character line feed, as a UTF-8 byte.
    /// </summary>
    public const byte LineFeed = (byte)'\n';

    /// <summary>
    /// The character tab, as a UTF-8 byte.
    /// </summary>
    public const byte Tab = (byte)'\t';

    /// <summary>
    /// The character <c>,</c>, which separates items.
    /// </summary>
    public const byte Separator = (byte)',';

    /// <summary>
    /// The character <c>;</c>, which separates items.
    /// </summary>
    public const byte Semicolon = (byte)';';

    /// <summary>
    /// The character <c>"</c>, which encloses strings.
    /// </summary>
    public const byte Quote = (byte)'"';

    /// <summary>
    /// The character <c>'</c>, which encloses strings.
    /// </summary>
    public const byte SingleQuote = (byte)'\'';

    /// <summary>
    /// The character <c>\</c>, which starts an escape sequence.
    /// </summary>
    public const byte BackSlash = (byte)'\\';

    /// <summary>
    /// The character <c>/</c>, which starts a comment.
    /// </summary>
    public const byte Slash = (byte)'/';

    /// <summary>
    /// The character <c>#</c>, which starts a comment.
    /// </summary>
    public const byte NumberSign = (byte)'#';

    /// <summary>
    /// The character backspace, as a UTF-8 byte.
    /// </summary>
    public const byte Backspace = (byte)'\b';

    /// <summary>
    /// The character form feed, as a UTF-8 byte.
    /// </summary>
    public const byte FormFeed = (byte)'\f';

    /// <summary>
    /// The character <c>*</c>, as a UTF-8 byte.
    /// </summary>
    public const byte Asterisk = (byte)'*';

    /// <summary>
    /// The character <c>:</c>, as a UTF-8 byte.
    /// </summary>
    public const byte Colon = (byte)':';

    /// <summary>
    /// The character <c>.</c>, as a UTF-8 byte.
    /// </summary>
    public const byte Period = (byte)'.';

    /// <summary>
    /// The character <c>+</c>, as a UTF-8 byte.
    /// </summary>
    public const byte Plus = (byte)'+';

    /// <summary>
    /// The character <c>-</c>, as a UTF-8 byte.
    /// </summary>
    public const byte Hyphen = (byte)'-';

    /// <summary>
    /// The character <c>=</c>, which assigns a value.
    /// </summary>
    public const byte EqualsSign = (byte)'=';

    /// <summary>
    /// The character <c>(</c>, as a UTF-8 byte.
    /// </summary>
    public const byte LeftParenthesis = (byte)'(';

    /// <summary>
    /// The character <c>)</c>, as a UTF-8 byte.
    /// </summary>
    public const byte RightParenthesis = (byte)')';

    /// <summary>
    /// The character <c>@</c>, which starts a special identifier.
    /// </summary>
    public const byte IdentifierPrefix = (byte)'@';

    /// <summary>
    /// The character <c>&amp;</c>, which starts a modifier.
    /// </summary>
    public const byte ModifierPrefix = (byte)'&';

    /// <summary>
    /// The character <c>d</c>, as a UTF-8 byte.
    /// </summary>
    public const byte DoubleSuffix = (byte)'d';

    /// <summary>
    /// The characters <c>+ </c>, which start a group, as a little-endian value.
    /// </summary>
    public const ushort StartGroup = 0x2B20; // '+ '

    /// <summary>
    /// The characters <c>{}</c>, which are an empty group, as a little-endian value.
    /// </summary>
    public const ushort OpenCloseBrace = 0x7B7D; // '{}'

    /// <summary>
    /// Gets the byte order mark of UTF-8.
    /// </summary>
    public static ReadOnlySpan<byte> Utf8Bom => new byte[] { 0xEF, 0xBB, 0xBF };

    /// <summary>
    /// Gets the text of an assignment with spaces.
    /// </summary>
    public static ReadOnlySpan<byte> AssignmentSpan => new byte[] { Space, EqualsSign, Space };

    /// <summary>
    /// Gets the text <c>true</c>.
    /// </summary>
    public static ReadOnlySpan<byte> TrueSpan => "true"u8; // new byte[] { (byte)'t', (byte)'r', (byte)'u', (byte)'e' };

    /// <summary>
    /// Gets the text <c>false</c>.
    /// </summary>
    public static ReadOnlySpan<byte> FalseSpan => "false"u8; // new byte[] { (byte)'f', (byte)'a', (byte)'l', (byte)'s', (byte)'e' };

    /// <summary>
    /// Gets the text <c>null</c>.
    /// </summary>
    public static ReadOnlySpan<byte> NullSpan => "null"u8; // new byte[] { (byte)'n', (byte)'u', (byte)'l', (byte)'l' };

    /// <summary>
    /// Gets the text of one level of indentation: two spaces.
    /// </summary>
    public static ReadOnlySpan<byte> IndentSpan => new byte[] { Space, Space, };

    /// <summary>
    /// Gets the text <c>"""</c>, which encloses a string with several lines.
    /// </summary>
    public static ReadOnlySpan<byte> TripleQuotesSpan => new byte[] { Quote, Quote, Quote, };

    /// <summary>
    /// Gets the text <c>:</c>.
    /// </summary>
    public static ReadOnlySpan<byte> ColonSpan => new byte[] { Colon, };

    /// <summary>
    /// Gets the text for <see cref="double.NaN"/>.
    /// </summary>
    public static ReadOnlySpan<byte> DoubleNaNSpan => "double.NaN"u8;

    /// <summary>
    /// Gets the text for <see cref="double.PositiveInfinity"/>.
    /// </summary>
    public static ReadOnlySpan<byte> DoublePositiveInfinitySpan => "double.PositiveInfinity"u8;

    /// <summary>
    /// Gets the text for <see cref="double.NegativeInfinity"/>.
    /// </summary>
    public static ReadOnlySpan<byte> DoubleNegativeInfinitySpan => "double.NegativeInfinity"u8;

    /// <summary>
    /// Gets the text for the floating-point number negative zero.
    /// </summary>
    public static ReadOnlySpan<byte> NegativeZeroSpan => "-0.0"u8;

    /*public static ReadOnlySpan<byte> FloatNaNSpan => "float.NaN"u8;

    public static ReadOnlySpan<byte> FloatPositiveInfinitySpan => "float.PositiveInfinity"u8;

    public static ReadOnlySpan<byte> FloatNegativeInfinitySpan => "float.NegativeInfinity"u8;*/

    /// <summary>
    /// The maximum number of elements of a temporary buffer on the stack.
    /// </summary>
    public const int StackallocThreshold = 1024;

    /// <summary>
    /// The maximum size of a requested buffer, in bytes.
    /// </summary>
    public const int MaxHintSize = 1024 * 1024;

    /// <summary>
    /// The maximum number of bytes that one byte needs when it is escaped.
    /// </summary>
    // In the worst case, an ASCII character represented as a single utf-8 byte could expand 6x when escaped.
    // For example: '+' becomes '\u0043'
    // Escaping surrogate pairs (represented by 3 or 4 utf-8 bytes) would expand to 12 bytes (which is still <= 6x).
    // The same factor applies to utf-16 characters.
    public const int MaxExpansionFactorWhileEscaping = 6;

    /// <summary>
    /// The maximum number of UTF-8 bytes that one UTF-16 character needs.
    /// </summary>
    // In the worst case, a single UTF-16 character could be expanded to 3 UTF-8 bytes.
    // Only surrogate pairs expand to 4 UTF-8 bytes but that is a transformation of 2 UTF-16 characters goign to 4 UTF-8 bytes (factor of 2).
    // All other UTF-16 characters can be represented by either 1 or 2 UTF-8 bytes.
    public const int MaxExpansionFactorWhileTranscoding = 3;

    /// <summary>
    /// The maximum length of a <see cref="long"/> as text.
    /// </summary>
    public const int MaximumFormatInt64Length = 20;   // 19 + sign (i.e. -9223372036854775808)

    /// <summary>
    /// The maximum length of a <see cref="ulong"/> as text.
    /// </summary>
    public const int MaximumFormatUInt64Length = 20;  // i.e. 18446744073709551615

    /// <summary>
    /// The maximum length of a <see cref="double"/> as text.
    /// </summary>
    public const int MaximumFormatDoubleLength = 32;

    /// <summary>
    /// The maximum length of a <see cref="float"/> as text.
    /// </summary>
    public const int MaximumFormatSingleLength = 32;

    /// <summary>
    /// The maximum length of a <see cref="decimal"/> as text.
    /// </summary>
    public const int MaximumFormatDecimalLength = 31; // default (i.e. 'G')

    /// <summary>
    /// The length of a <see cref="Guid"/> as text.
    /// </summary>
    public const int MaximumFormatGuidLength = 36;    // default (i.e. 'D'), 8 + 4 + 4 + 4 + 12 + 4 for the hyphens (e.g. 094ffa0a-0442-494d-b452-04003fa755cc)

    /// <summary>
    /// The maximum length of a <see cref="Guid"/> as escaped text.
    /// </summary>
    public const int MaximumEscapedGuidLength = MaxExpansionFactorWhileEscaping * MaximumFormatGuidLength;

    /// <summary>
    /// The first code point that needs a surrogate pair.
    /// </summary>
    public const int UnicodePlane01StartValue = 0x10000;

    /// <summary>
    /// The first high surrogate.
    /// </summary>
    public const int HighSurrogateStartValue = 0xD800;

    /// <summary>
    /// The last high surrogate.
    /// </summary>
    public const int HighSurrogateEndValue = 0xDBFF;

    /// <summary>
    /// The first low surrogate.
    /// </summary>
    public const int LowSurrogateStartValue = 0xDC00;

    /// <summary>
    /// The last low surrogate.
    /// </summary>
    public const int LowSurrogateEndValue = 0xDFFF;

    /// <summary>
    /// The factor that is equal to a shift by 10 bits.
    /// </summary>
    public const int BitShiftBy10 = 0x400;

    /// <summary>
    /// Gets a table that classifies the first byte of a UTF-8 character. 0: other, 1: may be white space, 2: white space, 3: delimiter.
    /// </summary>
    public static ReadOnlySpan<byte> FirstByteTable =>
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 2, 2, 2, 2, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        2, 0, 3, 3, 0, 0, 0, 0, 3, 3, 0, 0, 3, 0, 0, 3,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0, 3, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 3, 0, 3, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
    ];
}
