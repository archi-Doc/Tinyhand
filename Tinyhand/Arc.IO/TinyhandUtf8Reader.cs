// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Text;

#pragma warning disable SA1201 // Elements should appear in the correct order
#pragma warning disable SA1202 // Elements should be ordered by access
#pragma warning disable SA1204 // Static elements should appear before instance elements
#pragma warning disable SA1309
#pragma warning disable SA1513 // Closing brace should be followed by blank line
#pragma warning disable SA1602 // Enumeration items should be documented

namespace Tinyhand;

/// <summary>
/// Specifies the type of a token of Tinyhand text.
/// </summary>
public enum TinyhandAtomType
{
    /// <summary>
    /// There is no token.
    /// </summary>
    None, // None

    /// <summary>
    /// A separator: <c>,</c> or <c>;</c>.
    /// </summary>
    Separator, // , ;

    /// <summary>
    /// A line break. It is returned only if contextual information is read.
    /// </summary>
    LineFeed, // \n

    /// <summary>
    /// The start of a group: <c>{</c>, a deeper indentation, or a <c>+ </c> marker.
    /// </summary>
    StartGroup, // {

    /// <summary>
    /// The end of a group: <c>}</c>, or the end of an indented group.
    /// </summary>
    EndGroup, // }

    /// <summary>
    /// An identifier, such as <c>name</c>.
    /// </summary>
    Identifier, // objectA

    /// <summary>
    /// An identifier that starts with <c>@</c>. The value does not contain this character.
    /// </summary>
    SpecialIdentifier, // @mode

    /// <summary>
    /// A modifier, such as <c>&amp;i32</c>. The type is <see cref="TinyhandUtf8Reader.ValueModifierType"/>.
    /// </summary>
    Modifier, // &i32, &key(1), &required

    /// <summary>
    /// An assignment: <c>=</c>.
    /// </summary>
    Assignment, // =

    /// <summary>
    /// A comment: <c>// text</c>, <c># text</c>, or <c>/* text */</c>.
    /// </summary>
    Comment, // // comment

    /// <summary>
    /// Binary data as Base64Url text, such as <c>b"AQID"</c>.
    /// </summary>
    Binary, // b"Base64"

    /// <summary>
    /// A quoted string.
    /// </summary>
    String, // "text"

    /// <summary>
    /// An integer that fits in a <see cref="long"/>.
    /// </summary>
    Long, // -123(long)

    /// <summary>
    /// An integer that fits only in a <see cref="ulong"/>.
    /// </summary>
    ULong, // 123(ulong)

    /// <summary>
    /// A floating-point number.
    /// </summary>
    Double, // 1.23(double)

    /// <summary>
    /// The value <c>null</c>.
    /// </summary>
    Null, // null

    /// <summary>
    /// The value <c>true</c>.
    /// </summary>
    True, // true

    /// <summary>
    /// The value <c>false</c>.
    /// </summary>
    False, // false
}

/// <summary>
/// Specifies a modifier of Tinyhand text. Modifiers are parsed, but they have no effect when text is converted to a value.
/// </summary>
public enum TinyhandModifierType
{
    /// <summary>
    /// There is no modifier.
    /// </summary>
    None,

    /// <summary>
    /// The modifier <c>&amp;bool</c>.
    /// </summary>
    Bool,

    /// <summary>
    /// The modifier <c>&amp;i32</c>.
    /// </summary>
    I32,

    /// <summary>
    /// The modifier <c>&amp;i64</c>.
    /// </summary>
    I64,

    /// <summary>
    /// The modifier <c>&amp;u32</c>.
    /// </summary>
    U32,

    /// <summary>
    /// The modifier <c>&amp;u64</c>.
    /// </summary>
    U64,

    /// <summary>
    /// The modifier <c>&amp;single</c>.
    /// </summary>
    Single,

    /// <summary>
    /// The modifier <c>&amp;double</c>.
    /// </summary>
    Double,

    /// <summary>
    /// The modifier <c>&amp;string</c>.
    /// </summary>
    String,

    /// <summary>
    /// The modifier <c>&amp;key</c>.
    /// </summary>
    Key,

    /// <summary>
    /// The modifier <c>&amp;array</c>.
    /// </summary>
    Array,

    /// <summary>
    /// The modifier <c>&amp;map</c>.
    /// </summary>
    Map,

    /// <summary>
    /// The modifier <c>&amp;required</c>.
    /// </summary>
    Required,

    /// <summary>
    /// The modifier <c>&amp;optional</c>.
    /// </summary>
    Optional,
}

/// <summary>
/// A position in UTF-8 text.
/// </summary>
public struct TinyhandUtf8LinePosition
{
    /// <summary>
    /// The number of the line. The first line is 1.
    /// </summary>
    public int LineNumber;

    /// <summary>
    /// The position in the line, in bytes. The first byte is 1.
    /// </summary>
    public int BytePositionInLine;
}

/// <summary>
/// Splits UTF-8 text into tokens (atoms). Use it only if you need single tokens. To get a syntax tree, use <see cref="TinyhandParser"/>.
/// </summary>
/// <remarks>
/// Call <see cref="Read"/> until it returns false. The properties of the current token are valid until the next call.<br/>
/// Only the tokens are checked: open braces, missing keys, and missing values are not reported.
/// </remarks>
/// <example>
/// <code>
/// var reader = new TinyhandUtf8Reader(utf8);
/// while (reader.Read())
/// {
///     if (reader.AtomType == TinyhandAtomType.String)
///     {
///         Console.WriteLine($"{reader.AtomLineNumber}: {reader.ValueString}");
///     }
/// }
/// </code>
/// </example>
public ref struct TinyhandUtf8Reader
{
    private const int InitialLinePosition = 1;
    private const int LineFeedFlag = 1 << 30; // 0x4000_0000
    private const int BytePositionMask = ~LineFeedFlag;
    private const int MinimumUnescapeBufferLength = 64;

    /// <summary>
    /// Gets a value indicating whether the current position is at the end of the text.
    /// </summary>
    public bool End => this.Position >= this.Length;

    /// <summary>
    /// Gets the length of the text in bytes, without the byte order mark.
    /// </summary>
    public int Length => this.buffer.Length;

    /// <summary>
    /// Gets the number of bytes after the current position.
    /// </summary>
    public int Remaining => this.buffer.Length - this.Position;

    /// <summary>
    /// Gets the byte at the current position. Check <see cref="End"/> first.
    /// </summary>
    public byte Current => this.buffer[this.Position];

    /// <summary>
    /// Gets the type of the current token.
    /// </summary>
    public TinyhandAtomType AtomType { get; private set; }

    /// <summary>
    /// Gets the number of the line where the current token starts. The first line is 1. Separators and line breaks do not change it.
    /// </summary>
    public int AtomLineNumber { get; private set; }

    /// <summary>
    /// Gets the position in the line where the current token starts, in bytes. The first byte is 1. Separators and line breaks do not change it.
    /// </summary>
    public int AtomBytePositionInLine { get; private set; }

    /// <summary>
    /// Gets the content of the current token as UTF-8 text. Strings are unescaped, and binary data is Base64Url text.
    /// </summary>
    /// <remarks>
    /// Quotation marks and the prefixes <c>@</c>, <c>&amp;</c>, and <c>b</c> are not included. A comment includes its <c>//</c>, <c>#</c>, or <c>/* */</c>.
    /// The span has no meaning for separators, line breaks, and the start and the end of a group.<br/>
    /// The span is valid until the next call of <see cref="Read"/>. Copy it if it is needed longer.
    /// </remarks>
    public ReadOnlySpan<byte> ValueSpan { get; private set; }

    /// <summary>
    /// Gets the modifier of a <see cref="TinyhandAtomType.Modifier"/> token. The value has no meaning for other tokens, so check <see cref="AtomType"/> first.
    /// </summary>
    public TinyhandModifierType ValueModifierType { get; private set; }

    /// <summary>
    /// A buffer reused for unescaping. Escape sequences never grow the text, so a buffer
    /// as large as the escaped string is always enough.
    /// </summary>
    private byte[]? unescapeBuffer;

    /// <summary>
    /// Gets <see cref="ValueSpan"/> as a string. Each call creates a new string.
    /// </summary>
    public string ValueString => Encoding.UTF8.GetString(this.ValueSpan);

    /// <summary>
    /// Gets the value of a <see cref="TinyhandAtomType.Long"/> token. For a <see cref="TinyhandAtomType.String"/> token, the value is 1 if the string is enclosed in triple quotation marks.
    /// </summary>
    public long ValueLong { get; private set; }

    /// <summary>
    /// Gets the value of a <see cref="TinyhandAtomType.ULong"/> token. The value has no meaning for other tokens, so check <see cref="AtomType"/> first.
    /// </summary>
    public ulong ValueULong { get; private set; }

    /// <summary>
    /// Gets the value of a <see cref="TinyhandAtomType.Double"/> token.
    /// </summary>
    public double ValueDouble { get; private set; }

    /// <summary>
    /// Gets the decoded data of a <see cref="TinyhandAtomType.Binary"/> token, or null for other tokens. The data is decoded when the property is read for the first time.
    /// </summary>
    /// <exception cref="TinyhandException">The text is not valid Base64Url.</exception>
    public byte[]? ValueBinary
    {
        get
        {
            if (this.valueBinary is null && this.AtomType == TinyhandAtomType.Binary)
            {
                var decoded = new byte[this.GetBase64DecodedLength()];
                if (!Arc.Crypto.FastBase64Url.TryDecode(this.ValueSpan, decoded, out _))
                {
                    this.ThrowBase64Exception();
                }

                this.valueBinary = decoded;
            }

            return this.valueBinary;
        }
    }

    private byte[]? valueBinary;

    /// <summary>
    /// Gets the number of the line of the current position. The first line is 1.
    /// </summary>
    public int LineNumber => this.lineNumber;

    /// <summary>
    /// Gets the current position in the line, in bytes. The first byte is 1.
    /// </summary>
    public int BytePositionInLine => this.bytePositionInLine & BytePositionMask;

    private ReadOnlySpan<byte> buffer;
    private bool readContextualInformation;
    private bool ignoreSeparators;
    private int lineNumber;
    private int bytePositionInLine;

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandUtf8Reader"/> struct.
    /// </summary>
    /// <param name="utf8Data">The UTF-8 text. It must not change while the reader is used. A byte order mark is ignored.</param>
    /// <param name="readContextualInformation"><see langword="true"/> to return line breaks as tokens. Comments are always returned.</param>
    public TinyhandUtf8Reader(ReadOnlySpan<byte> utf8Data, bool readContextualInformation = false)
        : this(utf8Data, readContextualInformation, false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandUtf8Reader"/> struct.
    /// </summary>
    /// <param name="utf8Data">The UTF-8 text.</param>
    /// <param name="readContextualInformation"><see langword="true"/> to return line feeds as atoms, and to leave the line feed after a comment to the next atom.</param>
    /// <param name="ignoreSeparators"><see langword="true"/> to treat separators (',' and ';') as white space, so that no <see cref="TinyhandAtomType.Separator"/> atom is produced.</param>
    internal TinyhandUtf8Reader(ReadOnlySpan<byte> utf8Data, bool readContextualInformation, bool ignoreSeparators)
    {
        this.buffer = utf8Data;
        if (this.buffer.StartsWith(TinyhandConstants.Utf8Bom))
        { // Ignore UTF-8 BOM
            this.buffer = this.buffer.Slice(TinyhandConstants.Utf8Bom.Length);
        }
        this.readContextualInformation = readContextualInformation;
        this.ignoreSeparators = ignoreSeparators;

        this.lineNumber = InitialLinePosition;
        this.bytePositionInLine = InitialLinePosition;
        this._position = 0;
        this.AtomType = TinyhandAtomType.None;
        this.AtomLineNumber = InitialLinePosition;
        this.AtomBytePositionInLine = InitialLinePosition;
        this.ValueSpan = ReadOnlySpan<byte>.Empty;
        this.ValueModifierType = TinyhandModifierType.None;
        this.ValueLong = 0;
        this.ValueDouble = 0;
        this.valueBinary = null;
    }

    private TinyhandGroupStack groupStack;

    private int _position;

    /// <summary>
    /// Gets the current position in the text, in bytes. The first position is 0. A byte order mark is not counted.
    /// </summary>
    public int Position => this._position;

    /// <summary>
    /// Moves the current position. Use it only to skip text that is not Tinyhand text.
    /// </summary>
    /// <param name="difference">The number of bytes. They must be on the current line.</param>
    /// <returns>The new position.</returns>
    /// <remarks>
    /// Bytes that are skipped in front of the first token of a line count as the indentation of that token.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int AddPosition(int difference)
    {
        this.bytePositionInLine += difference;
        return this._position += difference;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void IncrementLineNumber()
    {
        this.lineNumber++;
        this.bytePositionInLine = InitialLinePosition;
    }

    internal void ThrowException(string message)
    {
        throw new TinyhandException($"Line: {this.lineNumber}, Byte Position: {this.BytePositionInLine}, {message}");
    }

    /// <summary>
    /// Throws the Base64 decoding exception, positioned at the start of the Base64 content (2 bytes after the atom: b").
    /// </summary>
    internal void ThrowBase64Exception()
    {
        throw new TinyhandException($"Line: {this.AtomLineNumber}, Byte Position: {this.AtomBytePositionInLine + 2}, Cannot decode Base64 string.");
    }

    /// <summary>
    /// Gets the decoded length of the Base64 text of the current atom. An invalid length or padding is reported like any other Base64 error.
    /// </summary>
    /// <returns>The decoded length in bytes.</returns>
    internal int GetBase64DecodedLength()
    {
        try
        {
            return Arc.Crypto.FastBase64Url.GetDecodedLength(this.ValueSpan);
        }
        catch (FormatException)
        {
            this.ThrowBase64Exception();
            return 0;
        }
    }

    internal void ThrowUnexpectedCharacterException(byte b)
    {// A control character or a byte of a multi-byte character is shown as a number.
        this.ThrowException(b is >= 0x20 and < 0x7F ? $"Unexpected character \"{(char)b}\"." : $"Unexpected character 0x{b:X2}.");
    }

    internal void ThrowUnexpectedEndException()
    {
        this.ThrowException($"Tinyhand Reader reached the end of the data before the data is complete.");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void InitializeValue()
    {
        this.ValueSpan = ReadOnlySpan<byte>.Empty;
        this.ValueLong = 0;
        this.ValueDouble = 0;
        this.valueBinary = null;
    }

    private bool SkipWhiteSpace()
    {
        var separatorFlag = false;

        // Create local copy to avoid bounds checks.
        ReadOnlySpan<byte> localBuffer = this.buffer;
        while (this._position < localBuffer.Length)
        {
            // Derived from the position so that it can never get out of step with it.
            var val = localBuffer[this._position];
            if (val > TinyhandConstants.Space && val < 0xC2 && val != TinyhandConstants.Separator && val != TinyhandConstants.Semicolon)
            { // Neither white space nor a separator: the common case.
                break;
            }

            var remaining = localBuffer.Length - this._position;
            if ((val <= 0x0D && val >= 0x09) || val == 0x20)
            { // U+0009 to U+000D, U+0020
                this.AddPosition(1);

                if (val == TinyhandConstants.LineFeed)
                {
                    this.IncrementLineNumber();
                    if (this.readContextualInformation)
                    { // LineFeed
                        this.AtomType = TinyhandAtomType.LineFeed;
                        return true;
                    }
                }

                continue;
            }
            else if (val == TinyhandConstants.Separator || val == TinyhandConstants.Semicolon)
            { // Separator
                this.AddPosition(1);

                if (this.ignoreSeparators)
                {
                    continue;
                }

                if (this.readContextualInformation)
                { // Separator
                    this.AtomType = TinyhandAtomType.Separator;
                    return true;
                }

                // Flag: leave the loop so that one separator produces one atom.
                separatorFlag = true;
                break;
            }

            if (val == 0xC2 && remaining >= 2 && localBuffer[this._position + 1] == 0xA0)
            { // U+00A0 (C2 A0)
                this.AddPosition(2);
                continue;
            }

            if (val == 0xE2 && remaining >= 3 && localBuffer[this._position + 1] == 0x80)
            {
                if (localBuffer[this._position + 2] >= 0x80 && localBuffer[this._position + 2] <= 0x8A)
                {// U+2000 to U+200A, E2 80 80 to E2 80 8A
                    this.AddPosition(3);
                    continue;
                }
                else if (localBuffer[this._position + 2] == 0xA8 || localBuffer[this._position + 2] == 0xA9)
                {// U+2028- U+2029, E2 80 A8 to E2 80 A9
                    this.AddPosition(3);
                    this.IncrementLineNumber();
                    if (this.readContextualInformation)
                    { // LineFeed
                        this.AtomType = TinyhandAtomType.LineFeed;
                        return true;
                    }

                    continue;
                }
            }

            if (val == 0xE3 && remaining >= 3 && localBuffer[this._position + 1] == 0x80 && localBuffer[this._position + 2] == 0x80)
            { // U+3000, E3 80 80
                this.AddPosition(3);
                continue;
            }

            // Not white space.
            break;
        }

        if (separatorFlag)
        {
            this.AtomType = TinyhandAtomType.Separator;
            return true;
        }
        else
        {// Other
            return false;
        }
    }

    /// <summary>
    /// Reads the next token.
    /// </summary>
    /// <returns><see langword="true"/> if a token was read; <see langword="false"/> at the end of the text.</returns>
    /// <exception cref="TinyhandException">The text is not valid. The message contains the line and the byte position.</exception>
    public bool Read()
    {
        this.AtomType = this.groupStack.GetGroup();
        if (this.AtomType != TinyhandAtomType.None)
        {
            return true;
        }

        this.InitializeValue();

        // Local copies avoid reloading the fields of this ref struct and skip the bounds checks.
        ReadOnlySpan<byte> localBuffer = this.buffer;
        var position = this._position;
        byte b;
        if ((uint)position < (uint)localBuffer.Length)
        {
            b = localBuffer[position];
            if (b > TinyhandConstants.Space && b < 0xC2 && b != TinyhandConstants.Separator && b != TinyhandConstants.Semicolon)
            { // The token starts right here (no white space, separator or multi-byte white space): the common case.
                goto Token;
            }
        }

        if (this.SkipWhiteSpace())
        { // Separator, (Comment, LineFeed)
            return true;
        }

        position = this._position;
        if (position >= localBuffer.Length)
        { // No data left.
            this.groupStack.TerminateIndent();
            this.AtomType = this.groupStack.GetGroup();
            return this.AtomType != TinyhandAtomType.None;
        }

        b = localBuffer[position];

Token:
        this.AtomLineNumber = this.lineNumber; // A group that is opened by the indentation starts at its first token.
        this.AtomBytePositionInLine = this.bytePositionInLine & BytePositionMask;
        if ((this.bytePositionInLine & LineFeedFlag) == 0 &&
            b != TinyhandConstants.Slash &&
            b != TinyhandConstants.NumberSign)
        {
            if (b != TinyhandConstants.CloseBrace && this.groupStack.TrySetIndent(this.bytePositionInLine - 1) is { } ex)
            {// A closing brace can have any indentation. It closes the indented groups in its own group.
                this.ThrowException(ex);
            }

            this.bytePositionInLine |= LineFeedFlag; // Set line feed flag.

            this.AtomType = this.groupStack.GetGroup();
            if (this.AtomType != TinyhandAtomType.None)
            {
                return true;
            }
        }

        switch (b)
        {
            case TinyhandConstants.OpenBrace: // {
                this.groupStack.AddOpenBracket();
                this.AtomType = this.groupStack.GetGroup();
                this.ValueSpan = localBuffer.Slice(position, 1);
                this.AddPosition(1);
                return true;

            case TinyhandConstants.CloseBrace: // }
                if (!this.groupStack.TryAddCloseBracket())
                {
                    this.ThrowException("Close brace without a matching open brace.");
                }

                this.AtomType = this.groupStack.GetGroup();
                this.ValueSpan = localBuffer.Slice(position, 1);
                this.AddPosition(1);
                return true;

            case TinyhandConstants.Quote: // "string"
                return this.ReadQuote(TinyhandConstants.Quote);

            case TinyhandConstants.SingleQuote: // 'string'
                return this.ReadQuote(TinyhandConstants.SingleQuote);

            case TinyhandConstants.EqualsSign: // =
                this.AtomType = TinyhandAtomType.Assignment;
                this.ValueSpan = localBuffer.Slice(position, 1);
                this.AddPosition(1);
                return true;

            case TinyhandConstants.Slash: // // or /*
                this.AtomType = TinyhandAtomType.Comment;
                this.ReadComment();
                return true;

            case TinyhandConstants.NumberSign: // #
                this.AtomType = TinyhandAtomType.Comment;
                this.ReadSingleLineComment(position);
                return true;

            default: // Number, Binary, Modifier/Value, Identifier/Limited identifier
                var remaining = localBuffer.Length - position;
                if (b == (byte)'+' && remaining >= 2 && localBuffer[position + 1] == ' ')
                {// "+ "
                    this.groupStack.AddIndent();
                    this.AtomType = this.groupStack.GetGroup();
                    this.ValueSpan = localBuffer.Slice(position, 2);
                    this.AddPosition(2);
                    return true;
                }
                else if (TinyhandHelper.IsDigit(b) || b == (byte)'+' || b == (byte)'-')
                { // Number
                    if (this.ReadNumber())
                    {
                        return true;
                    }
                }

                if (b == (byte)'b' && remaining >= 2 &&
                    (localBuffer[position + 1] == TinyhandConstants.Quote || localBuffer[position + 1] == TinyhandConstants.SingleQuote))
                { // Binary: b"Base64" or b'Base64'
                    return this.ReadBinary(localBuffer[position + 1]);
                }

                var raw = ReadRawString(localBuffer.Slice(position));
                if (raw.Length == 0)
                {
                    goto Unexpected_Symbol;
                }

                if (this.ProcessValue(raw))
                {
                    this.ValueSpan = raw;
                    this.AddPosition(raw.Length);
                    return true;
                }

                if (raw[0] == TinyhandConstants.ModifierPrefix)
                {// Modifier
                    this.ValueSpan = raw.Slice(1);
                    if (this.ProcessModifier())
                    {
                        this.AddPosition(raw.Length);
                        return true;
                    }
                }
                else
                {// Other
                    this.ValueSpan = raw;
                    if (this.ProcessIdentifier())
                    {
                        this.AddPosition(this.ValueSpan.Length);
                        return true;
                    }
                }

Unexpected_Symbol:
                this.ThrowUnexpectedCharacterException(b);
                break;
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ProcessIdentifier()
    {
        var type = TinyhandAtomType.Identifier;

        if (this.ValueSpan[0] == TinyhandConstants.IdentifierPrefix)
        { // @ Special Identifier
            type = TinyhandAtomType.SpecialIdentifier;
            this.ValueSpan = this.ValueSpan.Slice(1);
            if (this.ValueSpan.Length == 0)
            {
                return false;
            }

            this.AddPosition(1);
            var b = this.ValueSpan[0];
            if (TinyhandHelper.IsDigit(b) || b == (byte)'+' || b == (byte)'-')
            { // Number
                this.ThrowException("An identifier can not begin with a digit.");
            }
        }

        this.AtomType = type;

        return true;
    }

    /// <summary>
    /// Recognizes null, true, false, double.NaN and double.(Positive|Negative)Infinity.
    /// </summary>
    /// <param name="raw">The raw token.</param>
    /// <returns><see langword="true"/> if the token is one of the values (AtomType is set).</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool ProcessValue(ReadOnlySpan<byte> raw)
    { // null, true, false
        if (raw.Length == 4)
        {
            var v = BinaryPrimitives.ReadUInt32LittleEndian(raw);
            if (v == 0x6C6C756E)
            { // "null"
                this.AtomType = TinyhandAtomType.Null;
                return true;
            }
            else if (v == 0x65757274)
            { // "true"
                this.AtomType = TinyhandAtomType.True;
                return true;
            }
        }
        else if (raw.Length == 5)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(raw) == 0x736C6166 && raw[4] == (byte)'e')
            { // "false"
                this.AtomType = TinyhandAtomType.False;
                return true;
            }
        }
        else if (raw.Length >= TinyhandConstants.DoubleNaNSpan.Length && raw[0] == (byte)'d')
        {
            return this.ProcessDoubleValue(raw);
        }

        return false;
    }

    private bool ProcessDoubleValue(ReadOnlySpan<byte> raw)
    {
        if (raw.SequenceEqual(TinyhandConstants.DoubleNaNSpan))
        {// double.NaN
            this.AtomType = TinyhandAtomType.Double;
            this.ValueDouble = double.NaN;
            return true;
        }
        else if (raw.SequenceEqual(TinyhandConstants.DoublePositiveInfinitySpan))
        {// double.PositiveInfinity
            this.AtomType = TinyhandAtomType.Double;
            this.ValueDouble = double.PositiveInfinity;
            return true;
        }
        else if (raw.SequenceEqual(TinyhandConstants.DoubleNegativeInfinitySpan))
        {// double.NegativeInfinity
            this.AtomType = TinyhandAtomType.Double;
            this.ValueDouble = double.NegativeInfinity;
            return true;
        }

        return false;
    }

    private bool ProcessModifier()
    {
        // Mofidier/Value
        if (TinyhandHelper.ModifierTable.TryGetValue(this.ValueSpan, out var modifier))
        {
            this.AtomType = TinyhandAtomType.Modifier;
            this.ValueModifierType = modifier;
            return true;
        }

        return false;
    }

    private void ReadComment()
    {
        var startPosition = this.Position;
        if (startPosition + 1 == this.Length)
        { // A single slash is not a comment.
            this.ThrowUnexpectedCharacterException(TinyhandConstants.Slash);
        }

        this.AddPosition(1); // Skip slash.
        var b = this.buffer[this.Position];
        if (b == TinyhandConstants.Slash)
        { // Single line comment.
            this.ReadSingleLineComment(startPosition);
        }
        else if (b == TinyhandConstants.Asterisk)
        { // Multi line comment.
            this.AddPosition(1); // Skip asterisk, so that "/*/" does not close the comment.
            var length = this.buffer.Slice(this.Position).IndexOf("*/"u8);
            this.AdvanceLines(length < 0 ? this.Remaining : length + 2); // The comment may be terminated by the end of the data.
            this.ValueSpan = this.buffer.Slice(startPosition, this.Position - startPosition);
        }
        else
        { // Unexpected character.
            this.ThrowUnexpectedCharacterException(b);
        }
    }

    private void ReadSingleLineComment(int startPosition)
    {
        var comment = this.buffer.Slice(startPosition);
        var index = TinyhandTextScanner.IndexOfLineBreak(comment, out var lineBreakLength);
        if (index < 0)
        {// The comment is terminated by the end of the data.
            this.ValueSpan = comment;
            this.AddPosition(this.Remaining);
            return;
        }

        this.ValueSpan = comment.Slice(0, lineBreakLength == 1 && comment[index - 1] == TinyhandConstants.CarriageReturn ? index - 1 : index);
        this.AddPosition(startPosition + index - this.Position);
        if (!this.readContextualInformation)
        {
            this.AddPosition(lineBreakLength);
            this.IncrementLineNumber();
        }
    }

    /// <summary>
    /// Advances the position over text that can contain line breaks.
    /// </summary>
    private void AdvanceLines(int length)
    {
        while (true)
        {
            var index = TinyhandTextScanner.IndexOfLineBreak(this.buffer.Slice(this.Position, length), out var lineBreakLength);
            if (index < 0)
            {
                this.AddPosition(length);
                return;
            }

            length -= index + lineBreakLength;
            this.AddPosition(index + lineBreakLength);
            this.IncrementLineNumber();
        }
    }

    /// <summary>
    /// Advances the position over a string. Its line breaks are counted, so that the positions of the following atoms stay correct,
    /// but the string is a value within a line, so the line feed flag (the indentation of the line is already processed) is kept.
    /// </summary>
    private void AdvanceLinesInValue(int length)
    {
        var lineFeedFlag = this.bytePositionInLine & LineFeedFlag;
        this.AdvanceLines(length);
        this.bytePositionInLine |= lineFeedFlag;
    }

    /// <summary>
    /// Returns the token that starts at the beginning of <paramref name="localBuffer"/> and ends at the first white space or delimiter.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<byte> ReadRawString(ReadOnlySpan<byte> localBuffer)
    {
        ReadOnlySpan<byte> table = TinyhandConstants.FirstByteTable;
        int position = 0;

        for (var remaining = localBuffer.Length; remaining > 0; remaining--, position++)
        {
            if (IsDelimiter(table, localBuffer, position, remaining))
            {
                break;
            }
        }

        return localBuffer.Slice(0, position);
    }

    /// <summary>
    /// Gets the length of the single-line string that starts at the current position.
    /// </summary>
    /// <param name="q">The quote.</param>
    /// <param name="hasEscape">Receives whether the string contains an escape sequence.
    /// When it does not, the string is a verbatim slice of the source and needs no unescaping.</param>
    /// <returns>The length without the closing quote.</returns>
    private int GetQuotedStringLength(byte q, out bool hasEscape)
    {
        hasEscape = false;
        var end = TinyhandTextScanner.FindEndOfShortString(this.buffer, this.Position, q);
        if (end < 0)
        {
            end = TinyhandTextScanner.FindEndOfString(this.buffer, this.Position, q, out hasEscape);
            if (end >= this.buffer.Length)
            {
                this.ThrowUnexpectedEndException();
            }
            else if (this.buffer[end] != q)
            {
                this.ThrowException("\"Single-line literal\" cannot contain control characters. Use \"\"\"Multi-line literal\"\"\" instead.");
            }
        }

        return end - this.Position;
    }

    private bool ReadQuote(byte q)
    {
        this.AddPosition(1); // Skip quote.

        if (this.Remaining >= 2 && this.buffer[this.Position] == q && this.buffer[this.Position + 1] == q)
        { // """Triple quoted string""". Multi-line literal.
            this.AddPosition(2); // Skip 2 quotes.
            var end = TinyhandTextScanner.FindEndOfLiteral(this.buffer, this.Position, q);
            if (end >= this.buffer.Length)
            {
                this.ThrowUnexpectedEndException();
            }
            else if (this.buffer[end] != q)
            {
                this.ThrowException("A literal can not contain control characters except CR/LF.");
            }

            var length = end - this.Position;
            this.ValueSpan = this.buffer.Slice(this.Position, length);
            this.AdvanceLinesInValue(length + 3); // String + 3 quotes.
            this.AtomType = TinyhandAtomType.String;
            this.ValueLong = 1; // Triple quoted.
        }
        else
        { // "single line string" or 'string'
            var length = this.GetQuotedStringLength(q, out var hasEscape);

            // Without an escape sequence the string is a verbatim slice of the source,
            // so unescaping can be skipped entirely.
            var stringSpan = this.buffer.Slice(this.Position, length);
            if (hasEscape)
            {// A backslash can be followed by a line feed.
                this.ValueSpan = this.Unescape(stringSpan);
                this.AdvanceLinesInValue(length + 1); // String + quote.
            }
            else
            {
                this.ValueSpan = stringSpan;
                this.AddPosition(length + 1); // String + quote.
            }

            this.AtomType = TinyhandAtomType.String;
        }
        return true;
    }

    /// <summary>
    /// Unescapes text into a reusable buffer that grows when needed.
    /// </summary>
    /// <param name="source">The escaped string.</param>
    /// <returns>The unescaped string.</returns>
    private ReadOnlySpan<byte> Unescape(ReadOnlySpan<byte> source)
    {
        // Unescaping never grows the text, so a buffer as large as the source is always enough.
        if (this.unescapeBuffer is null || this.unescapeBuffer.Length < source.Length)
        {
            this.unescapeBuffer = new byte[Math.Max(source.Length, MinimumUnescapeBufferLength)];
        }

        var written = 0;
        try
        {
            TinyhandHelper.Unescape(source, this.unescapeBuffer, out written);
        }
        catch (TinyhandException)
        {// Report the position of the string.
            this.ThrowException("Invalid \\u escape sequence.");
        }

        return this.unescapeBuffer.AsSpan(0, written);
    }

    private bool ReadBinary(byte q)
    {
        this.AddPosition(2); // Skip b"

        // "single line string" or 'string'
        var length = this.GetQuotedStringLength(q, out _);
        this.ValueSpan = this.buffer.Slice(this.Position, length);

        // The Base64 text is decoded lazily by ValueBinary.
        this.AddPosition(length + 1); // String + quote.
        this.AtomType = TinyhandAtomType.Binary;

        return true;
    }

    /// <summary>
    /// Determines whether the byte at <paramref name="position"/> terminates a token.
    /// </summary>
    /// <param name="table">A local copy of <see cref="TinyhandConstants.FirstByteTable"/>, hoisted out of the caller's loop.</param>
    /// <param name="localBuffer">The buffer.</param>
    /// <param name="position">The position in the buffer.</param>
    /// <param name="remaining">The number of bytes left from <paramref name="position"/>.</param>
    /// <returns><see langword="true"/>; the byte is a white space or a delimiter.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsDelimiter(ReadOnlySpan<byte> table, ReadOnlySpan<byte> localBuffer, int position, int remaining)
    {
        // UTF-8 first byte table. 0:other, 1:may be white space, 2:white space, 3:delimiters
        var val = localBuffer[position];
        var tv = table[val];

        if (tv >= 2)
        { // White space or delimiters
            return true;
        }
        else if (tv == 0)
        { // Other characters.
            return false;
        }

        return IsMultiByteWhiteSpace(localBuffer, position, remaining);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsMultiByteWhiteSpace(ReadOnlySpan<byte> localBuffer, int position, int remaining)
    {
        var val = localBuffer[position];

        if (val == 0xC2 && remaining >= 2 && localBuffer[position + 1] == 0xA0)
        { // U+00A0 (C2 A0)
            return true;
        }

        if (val == 0xE2 && remaining >= 3 && localBuffer[position + 1] == 0x80)
        { // U+2000 to U+200A, E2 80 80 to E2 80 8A  U+2028- U+2029, E2 80 A8 to E2 80 A9
            if (localBuffer[position + 2] >= 0x80 && localBuffer[position + 2] <= 0x8A)
            {
                return true;
            }
            else if (localBuffer[position + 2] == 0xA8 || localBuffer[position + 2] == 0xA9)
            {
                return true;
            }
        }

        if (val == 0xE3 && remaining >= 3 && localBuffer[position + 1] == 0x80 && localBuffer[position + 2] == 0x80)
        { // U+3000, E3 80 80
            return true;
        }

        return false;
    }

    /// <summary>
    /// Determines whether text contains characters that cannot be a part of an identifier. Such text must be quoted.
    /// Other text can need quotation marks too: empty text, words such as <c>true</c>, <c>null</c>, and <c>double.NaN</c>, and text that starts with a digit, <c>+</c>, <c>-</c>, <c>@</c>, <c>&amp;</c>, <c>'</c>, or <c>b'</c>.
    /// </summary>
    /// <param name="utf8">The UTF-8 text.</param>
    /// <returns><see langword="true"/> if there is such a character; otherwise, <see langword="false"/>.</returns>
    public static bool HasDelimiter(scoped ReadOnlySpan<byte> utf8)
    {
        ReadOnlySpan<byte> table = TinyhandConstants.FirstByteTable;
        for (var n = 0; n < utf8.Length; n++)
        {
            if (IsDelimiter(table, utf8, n, utf8.Length - n))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Parses "[+|-]digits" with at most 18 digits, which always fits in a <see cref="long"/>.
    /// Anything else (more digits, other characters) is left to <see cref="Utf8Parser"/>.<br/>
    /// The specialized lexer of <see cref="TinyhandTreeConverter"/> uses it too, so that both read numbers in the same way.
    /// </summary>
    /// <param name="span">The token.</param>
    /// <param name="result">The number; 0 if the token was not parsed.</param>
    /// <returns><see langword="true"/> if the token was parsed; otherwise, <see langword="false"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool TryParseInt64Fast(ReadOnlySpan<byte> span, out long result)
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
    /// Reads a number. The token starts with a digit, '+' or '-'. A token with a character that no number has is an identifier, such as "1abc";
    /// another token that cannot be parsed as a number is an error.
    /// </summary>
    /// <returns><see langword="true"/> if the number was read; <see langword="false"/> if the token is an identifier.</returns>
    private bool ReadNumber()
    {
        ReadOnlySpan<byte> localBuffer = this.buffer.Slice(this.Position);
        ReadOnlySpan<byte> table = TinyhandConstants.FirstByteTable;
        int position = 0;
        var isDouble = false;

        // Utf8Parser.TryParse("NaN"u8, out var dd, out _); // NaN, Infinity, +/-Infinity

        for (var remaining = localBuffer.Length; remaining > 0; remaining--, position++)
        {
            var val = localBuffer[position];
            if (TinyhandHelper.IsDigit(val))
            {// Most of the bytes are digits.
                continue;
            }

            if (IsDelimiter(table, localBuffer, position, remaining))
            {
                break;
            }

            if (val == '.' || val == 'e' || val == 'E')
            {
                isDouble = true;
            }
            else if (val == '+' || val == '-')
            {
            }
            else
            {// Not a number.
                return false;
            }
        }

        var span = localBuffer.Slice(0, position);

        // The whole token must be consumed; otherwise a value like "1.2.3" would silently become 1.2.
        if (isDouble)
        {
            if (Utf8Parser.TryParse(span, out double result, out var bytesConsumed) && bytesConsumed == span.Length)
            {
                this.AtomType = TinyhandAtomType.Double;
                this.ValueDouble = result;
                this.ValueSpan = span;
                this.AddPosition(position);
                return true;
            }
        }
        else
        {
            if (TryParseInt64Fast(span, out var fastResult))
            {// long (up to 18 digits)
                this.AtomType = TinyhandAtomType.Long;
                this.ValueLong = fastResult;
                this.ValueSpan = span;
                this.AddPosition(position);
                return true;
            }

            if (Utf8Parser.TryParse(span, out long longResult, out var bytesConsumed) && bytesConsumed == span.Length)
            {// long
                this.AtomType = TinyhandAtomType.Long;
                this.ValueLong = longResult;
                this.ValueSpan = span;
                this.AddPosition(position);
                return true;
            }

            if (Utf8Parser.TryParse(span, out ulong ulongResult, out bytesConsumed) && bytesConsumed == span.Length)
            {// Maybe ulong...
                this.AtomType = TinyhandAtomType.ULong;
                this.ValueULong = ulongResult;
                this.ValueSpan = span;
                this.AddPosition(position);
                return true;
            }
        }

        this.ThrowException($"\"{Encoding.UTF8.GetString(span)}\" is not a valid number.");
        return false;
    }
}
