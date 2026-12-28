// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arc.IO;
using Tinyhand.IO;
using Tinyhand.Tree;

#pragma warning disable SA1011 // Closing square brackets should be spaced correctly
#pragma warning disable SA1201 // Elements should appear in the correct order
#pragma warning disable SA1202
#pragma warning disable SA1401 // Fields should be private
#pragma warning disable SA1611 // Element parameters should be documented
#pragma warning disable SA1615 // Element return value should be documented

namespace Tinyhand;

/// <summary>
/// Converts between binary data, UTF-8 text, and syntax trees without a model type.
/// </summary>
/// <remarks>
/// To convert between text and binary data of a known type, <see cref="TinyhandSerializer"/> is easier to use.<br/>
/// Exceptions are not wrapped: invalid binary data causes a <see cref="TinyhandException"/>, an <see cref="System.IO.EndOfStreamException"/>, an <see cref="MessagePack.LZ4.LZ4Exception"/>,
/// an <see cref="ArgumentException"/> (invalid date), or an <see cref="InsufficientExecutionStackException"/> (too many nested values).
/// </remarks>
public static partial class TinyhandTreeConverter
{
    private const int InitialBufferSize = 32 * 1024;
    private const int InitialStackDepth = 64;
    private const int OutputSpanHint = 256;
    private const int MaxFormattedNumberLength = 32;

    [InlineArray(InitialStackDepth)]
    private struct InitialStack
    {
        private long entry;
    }

    /// <summary>
    /// A thread-local, recyclable array that may be used for short bursts of code.
    /// </summary>
    [ThreadStatic]
    private static byte[]? initialBuffer;

    /// <summary>
    /// The bytes that must be escaped inside a quoted string.
    /// </summary>
#pragma warning disable SA1214 // Readonly fields should appear before non-readonly fields
    private static readonly SearchValues<byte> EscapeSearchValues = SearchValues.Create("\"\\\u0000\u0001\u0002\u0003\u0004\u0005\u0006\u0007\b\t\n\u000b\f\r\u000e\u000f\u0010\u0011\u0012\u0013\u0014\u0015\u0016\u0017\u0018\u0019\u001a\u001b\u001c\u001d\u001e\u001f"u8);
#pragma warning restore SA1214 // Readonly fields should appear before non-readonly fields

    /// <summary>
    /// Maps a byte to the character that follows the backslash in its escape sequence, or 0 when the byte needs no escaping.
    /// </summary>
    private static readonly byte[] EscapeTable = CreateEscapeTable();

    private static byte[] CreateEscapeTable()
    {
        var table = new byte[256];
        table[TinyhandConstants.Quote] = TinyhandConstants.Quote;
        table[TinyhandConstants.BackSlash] = TinyhandConstants.BackSlash;
        table[TinyhandConstants.Backspace] = (byte)'b';
        table[TinyhandConstants.FormFeed] = (byte)'f';
        table[TinyhandConstants.LineFeed] = (byte)'n';
        table[TinyhandConstants.CarriageReturn] = (byte)'r';
        table[TinyhandConstants.Tab] = (byte)'t';
        return table;
    }

    #region BinaryToUtf8

    /// <summary>
    /// Converts binary data to UTF-8 text. LZ4-compressed data is decompressed automatically.
    /// </summary>
    /// <param name="span">The binary data.</param>
    /// <param name="writer">The writer that receives the text.</param>
    /// <param name="options">The options, or null to use <see cref="TinyhandSerializerOptions.ConvertToString"/>. The layout and the security limits are used.</param>
    /// <param name="omitTopLevelBracket"><see langword="true"/> to omit the braces around the whole text. <see cref="TinyhandSerializer"/> does this for types with a <see cref="TinyhandObjectAttribute"/>, except in the <see cref="TinyhandComposeOption.Strict"/> layout.</param>
    /// <remarks>
    /// Only the limits for the size of the input and of the decompressed data are applied. For compressed data, the limit for collections also applies to the number of blocks, and the limit for binary values to each block.
    /// To apply also the limits for nested values, collections, and strings, use <see cref="FromBinaryToElement"/>.<br/>
    /// All values of the data are converted, one after another. If the first value is compressed, only this value is converted; a compressed value at another position is not decompressed.<br/>
    /// A layout with indentation does not write braces around a top-level array or map: unless <paramref name="omitTopLevelBracket"/> is <see langword="true"/>, it is an indented block that starts with a line break.
    /// Such a layout throws a <see cref="TinyhandException"/> for more than 48 nested groups. A layout on one line writes them, but that text cannot be read.
    /// </remarks>
    public static void FromBinaryToUtf8(ReadOnlySpan<byte> span, ref TinyhandRawWriter writer, TinyhandSerializerOptions? options, bool omitTopLevelBracket = false)
    {
        options ??= TinyhandSerializerOptions.ConvertToString;
        if (!options.Security.Limits.IsUnrestricted)
        {
            options.Security.Limits.CheckInputLength(span.Length);
        }

        // The decompression buffer is only created when the data can actually be an LZ4 block array.
        if (MayBeCompressed(span))
        {
            TinyhandReader.DeserializationBudget budget = default;
            scoped TinyhandReader reader = new(span);
            reader.ApplySecurity(options.Security, ref budget);
            var decompressed = default(ContiguousBuffer);
            try
            {
                if (TinyhandSerializer.TryDecompress(ref reader, ref decompressed))
                {
                    ConvertAllToUtf8(decompressed.WrittenSpan, ref writer, options.Compose, omitTopLevelBracket);
                    return;
                }
            }
            finally
            {
                decompressed.Dispose();
            }
        }

        ConvertAllToUtf8(span, ref writer, options.Compose, omitTopLevelBracket);
    }

    /// <summary>
    /// Reads one value from a reader, and writes it as UTF-8 text.
    /// </summary>
    /// <param name="reader">The reader at the start of the value.</param>
    /// <param name="writer">The writer that receives the text.</param>
    /// <param name="groupWriter">The writer for braces and indentation. Use the same instance for all values of the text, and call <see cref="TinyhandGroupWriter.Flush(ref TinyhandRawWriter)"/> before you write text yourself.</param>
    /// <param name="omitTopLevelBracket"><see langword="true"/> to omit the braces around the value.</param>
    /// <param name="convertToIdentifier"><see langword="true"/> to write a string without quotation marks if possible, as for the keys of a map.</param>
    /// <returns><see langword="true"/> if the value is a single value; <see langword="false"/> if it is an array or a map.</returns>
    public static bool FromReaderToUtf8(scoped ref TinyhandReader reader, ref TinyhandRawWriter writer, scoped ref TinyhandGroupWriter groupWriter, bool omitTopLevelBracket = false, bool convertToIdentifier = false)
    {
        var fork = reader.Fork();
        var source = fork.ReadRaw(reader.Remaining);
        var destination = writer.GetSpan(OutputSpanHint);
        var destinationPosition = 0;
        var sourcePosition = 0;
        var isPrimitive = ConvertElementToUtf8(source, ref sourcePosition, ref writer, ref destination, ref destinationPosition, ref groupWriter, omitTopLevelBracket, convertToIdentifier);
        writer.Advance(destinationPosition);
        reader.Advance(sourcePosition);
        return isPrimitive;
    }

    /// <summary>
    /// Checks whether the data starts with the header of an LZ4 block array ([Ext(98), bin, bin...]) without allocating anything.
    /// </summary>
    private static bool MayBeCompressed(ReadOnlySpan<byte> span)
    {
        if (span.Length < 2)
        {
            return false;
        }

        int headerLength;
        var code = span[0];
        if (code >= MessagePackCode.MinFixArray && code <= MessagePackCode.MaxFixArray)
        {
            headerLength = 1;
        }
        else if (code == MessagePackCode.Array16)
        {
            headerLength = 3;
        }
        else if (code == MessagePackCode.Array32)
        {
            headerLength = 5;
        }
        else
        {
            return false;
        }

        if (span.Length <= headerLength)
        {
            return false;
        }

        // Only the header of an LZ4 block array may reach TryDecompress, which reads the headers with the limits of the reader.
        code = span[headerLength];
        int typeCodeOffset;
        if (code >= MessagePackCode.FixExt1 && code <= MessagePackCode.FixExt16)
        {
            typeCodeOffset = 1;
        }
        else if (code == MessagePackCode.Ext8)
        {
            typeCodeOffset = 2;
        }
        else if (code == MessagePackCode.Ext16)
        {
            typeCodeOffset = 3;
        }
        else if (code == MessagePackCode.Ext32)
        {
            typeCodeOffset = 5;
        }
        else
        {
            return false;
        }

        var index = headerLength + typeCodeOffset;
        return index < span.Length && span[index] == MessagePackExtensionCodes.Lz4BlockArray;
    }

    internal static void ConvertAllToUtf8(ReadOnlySpan<byte> source, ref TinyhandRawWriter writer, TinyhandComposeOption compose, bool omitTopLevelBracket)
    {
        var groupWriter = new TinyhandGroupWriter(compose);
        var destination = writer.GetSpan(OutputSpanHint);
        var destinationPosition = 0;
        var sourcePosition = 0;
        while (sourcePosition < source.Length)
        {
            if (sourcePosition != 0)
            {// Separate the top level values like the items of an array.
                if (groupWriter.IsIndentEnabled)
                {
                    groupWriter.AddLineFeed();
                }
                else
                {
                    Ensure(ref writer, ref destination, ref destinationPosition, 2);
                    destination[destinationPosition++] = TinyhandConstants.Separator;
                    destination[destinationPosition++] = TinyhandConstants.Space;
                }
            }

            ConvertElementToUtf8(source, ref sourcePosition, ref writer, ref destination, ref destinationPosition, ref groupWriter, omitTopLevelBracket, false);
        }

        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
        writer.Advance(destinationPosition);
    }

    /// <summary>
    /// Converts one MessagePack element (including the content of arrays and maps) to text.<br/>
    /// The output is written to <paramref name="destination"/> from <paramref name="destinationPosition"/>; when the span is full,
    /// the written part is committed to <paramref name="writer"/> and a new span is acquired.<br/>
    /// Nested containers are tracked with an explicit stack instead of recursion.
    /// </summary>
    /// <returns><see langword="true"/> if the element is a primitive; otherwise, <see langword="false"/>.</returns>
    private static bool ConvertElementToUtf8(ReadOnlySpan<byte> source, ref int sourcePosition, ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, scoped ref TinyhandGroupWriter groupWriter, bool omitTopLevelBracket, bool convertToIdentifier)
    {
        ref byte src = ref MemoryMarshal.GetReference(source);
        var length = source.Length;
        var p = sourcePosition;

        var compose = groupWriter.ComposeOption;
        var indent = groupWriter.IsIndentEnabled;
        var keyToIdentifier = compose != TinyhandComposeOption.Simple;
        var commaBetweenPairs = compose == TinyhandComposeOption.Simple || compose == TinyhandComposeOption.Strict;

        // Stack entry: (remaining items << 2) | (is map ? 2 : 0) | (bracket omitted ? 1 : 0).
        Unsafe.SkipInit(out InitialStack initialStack); // Unlike stackalloc, it does not prevent the tiered compilation.
        Span<long> stack = initialStack;
        long[]? rentedStack = null;
        var depth = 0;
        var toIdentifier = convertToIdentifier;
        var isPrimitive = false;
        long count;
        int n;

        try
        {
Next:
            if (p >= length)
            {
                ThrowEndOfStream();
            }

            var code = Unsafe.Add(ref src, p++);
            if (code <= MessagePackCode.MaxFixInt)
            {// Positive fixint
                FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                Ensure(ref writer, ref destination, ref destinationPosition, 3);
                WriteSmallNumber(destination, ref destinationPosition, code);
                isPrimitive = true;
                goto AfterElement;
            }
            else if (code >= MessagePackCode.MinNegativeFixInt)
            {// Negative fixint (-32 to -1)
                FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                Ensure(ref writer, ref destination, ref destinationPosition, 3);
                destination[destinationPosition++] = TinyhandConstants.Hyphen;
                WriteSmallNumber(destination, ref destinationPosition, (uint)(-(int)(sbyte)code));
                isPrimitive = true;
                goto AfterElement;
            }
            else if (code < MessagePackCode.Nil)
            {// 0x80 - 0xbf
                if (code <= MessagePackCode.MaxFixMap)
                {
                    count = code & 0x0F;
                    goto Map;
                }
                else if (code <= MessagePackCode.MaxFixArray)
                {
                    count = code & 0x0F;
                    goto Array;
                }
                else
                {
                    n = code & 0x1F;
                    goto Str;
                }
            }
            else
            {// 0xc0 - 0xdf: dense switch -> jump table.
                switch (code)
                {
                    case MessagePackCode.Nil:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        Ensure(ref writer, ref destination, ref destinationPosition, 4);
                        TinyhandConstants.NullSpan.CopyTo(destination.Slice(destinationPosition));
                        destinationPosition += 4;
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.False:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        Ensure(ref writer, ref destination, ref destinationPosition, 5);
                        TinyhandConstants.FalseSpan.CopyTo(destination.Slice(destinationPosition));
                        destinationPosition += 5;
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.True:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        Ensure(ref writer, ref destination, ref destinationPosition, 4);
                        TinyhandConstants.TrueSpan.CopyTo(destination.Slice(destinationPosition));
                        destinationPosition += 4;
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.Bin8:
                        n = ReadUInt8(ref src, ref p, length);
                        goto Bin;

                    case MessagePackCode.Bin16:
                        n = ReadUInt16(ref src, ref p, length);
                        goto Bin;

                    case MessagePackCode.Bin32:
                        n = ReadLength32(ref src, ref p, length);
                        goto Bin;

                    case MessagePackCode.Ext8:
                    case MessagePackCode.Ext16:
                    case MessagePackCode.Ext32:
                    case MessagePackCode.FixExt1:
                    case MessagePackCode.FixExt2:
                    case MessagePackCode.FixExt4:
                    case MessagePackCode.FixExt8:
                    case MessagePackCode.FixExt16:
                        goto Ext;

                    case MessagePackCode.Float32:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        WriteSingle(ref writer, ref destination, ref destinationPosition, BitConverter.UInt32BitsToSingle(ReadUInt32(ref src, ref p, length)));
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.Float64:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        WriteDouble(ref writer, ref destination, ref destinationPosition, BitConverter.UInt64BitsToDouble(ReadUInt64(ref src, ref p, length)));
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.UInt8:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        Ensure(ref writer, ref destination, ref destinationPosition, 3);
                        WriteSmallNumber(destination, ref destinationPosition, ReadUInt8(ref src, ref p, length));
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.UInt16:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        WriteUInt64(ref writer, ref destination, ref destinationPosition, ReadUInt16(ref src, ref p, length));
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.UInt32:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        WriteUInt64(ref writer, ref destination, ref destinationPosition, ReadUInt32(ref src, ref p, length));
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.UInt64:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        WriteUInt64(ref writer, ref destination, ref destinationPosition, ReadUInt64(ref src, ref p, length));
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.Int8:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        WriteInt64(ref writer, ref destination, ref destinationPosition, (sbyte)ReadUInt8(ref src, ref p, length));
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.Int16:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        WriteInt64(ref writer, ref destination, ref destinationPosition, (short)ReadUInt16(ref src, ref p, length));
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.Int32:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        WriteInt64(ref writer, ref destination, ref destinationPosition, (int)ReadUInt32(ref src, ref p, length));
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.Int64:
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        WriteInt64(ref writer, ref destination, ref destinationPosition, (long)ReadUInt64(ref src, ref p, length));
                        isPrimitive = true;
                        goto AfterElement;

                    case MessagePackCode.Str8:
                        n = ReadUInt8(ref src, ref p, length);
                        goto Str;

                    case MessagePackCode.Str16:
                        n = ReadUInt16(ref src, ref p, length);
                        goto Str;

                    case MessagePackCode.Str32:
                        n = ReadLength32(ref src, ref p, length);
                        goto Str;

                    case MessagePackCode.Array16:
                        count = ReadUInt16(ref src, ref p, length);
                        goto Array;

                    case MessagePackCode.Array32:
                        count = ReadUInt32(ref src, ref p, length);
                        goto Array;

                    case MessagePackCode.Map16:
                        count = ReadUInt16(ref src, ref p, length);
                        goto Map;

                    case MessagePackCode.Map32:
                        count = ReadUInt32(ref src, ref p, length);
                        goto Map;

                    default: // MessagePackCode.NeverUsed
                        throw new TinyhandException($"code is invalid. code: {code} format: {MessagePackCode.ToFormatName(code)}");
                }
            }

Str:
            {
                if (length - p < n)
                {
                    ThrowEndOfStream();
                }

                var utf8 = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref src, p), n);
                p += n;
                FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                if (toIdentifier && IsValidIdentifier(utf8))
                {
                    Ensure(ref writer, ref destination, ref destinationPosition, n);
                    utf8.CopyTo(destination.Slice(destinationPosition));
                    destinationPosition += n;
                }
                else
                {
                    WriteQuotedString(ref writer, ref destination, ref destinationPosition, utf8);
                }

                isPrimitive = true;
                goto AfterElement;
            }

Bin:
            {
                if (length - p < n)
                {
                    ThrowEndOfStream();
                }

                var binary = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref src, p), n);
                p += n;
                FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);

                var encodedLength = Arc.Crypto.FastBase64Url.GetEncodedLength(n);
                Ensure(ref writer, ref destination, ref destinationPosition, encodedLength + 3);
                destination[destinationPosition] = (byte)'b';
                destination[destinationPosition + 1] = TinyhandConstants.Quote;
                Arc.Crypto.FastBase64Url.Encode(binary, destination.Slice(destinationPosition + 2, encodedLength));
                destinationPosition += encodedLength + 2;
                destination[destinationPosition++] = TinyhandConstants.Quote;

                isPrimitive = true;
                goto AfterElement;
            }

Ext:
            {
                FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);

                // Extensions are rare; TinyhandReader is used for the header and the timestamp decoding.
                var extReader = new TinyhandReader(source.Slice(p - 1));
                var extHeader = extReader.ReadExtensionFormatHeader();
                if (extHeader.TypeCode == MessagePackExtensionCodes.DateTime)
                {// DateTime
                    var dt = extReader.ReadDateTime(extHeader);
                    if (dt.Kind != DateTimeKind.Utc)
                    {
                        dt = dt.ToUniversalTime();
                    }

                    // Do not use stackalloc here: this code runs once per element without returning, so the stack would overflow.
                    WriteQuotedValue(ref writer, ref destination, ref destinationPosition, dt, "o");
                }
                else if (extHeader.TypeCode == MessagePackExtensionCodes.Identifier)
                {// Identifier
                    var identifier = extReader.ReadRaw((int)extHeader.Length);
                    if (IsValidIdentifier(identifier))
                    {
                        Ensure(ref writer, ref destination, ref destinationPosition, identifier.Length);
                        identifier.CopyTo(destination.Slice(destinationPosition));
                        destinationPosition += identifier.Length;
                    }
                    else
                    {// An enum name can be "A, B" ([Flags]) or "8" (undefined value).
                        WriteQuotedString(ref writer, ref destination, ref destinationPosition, identifier);
                    }
                }
                else if (extHeader is { TypeCode: MessagePackExtensionCodes.Int128, Length: 16 })
                {// An integer literal is limited to 64 bits. TinyhandReader reads the value from the string.
                    WriteQuotedValue(ref writer, ref destination, ref destinationPosition, BinaryPrimitives.ReadInt128BigEndian(extReader.ReadRaw(16)), default);
                }
                else if (extHeader is { TypeCode: MessagePackExtensionCodes.UInt128, Length: 16 })
                {
                    WriteQuotedValue(ref writer, ref destination, ref destinationPosition, BinaryPrimitives.ReadUInt128BigEndian(extReader.ReadRaw(16)), default);
                }
                else
                {// "[TypeCode,\"Base64\"]"
                    var data = extReader.ReadRaw((int)extHeader.Length);
                    WriteExtensionAsString(ref writer, ref destination, ref destinationPosition, extHeader.TypeCode, data);
                }

                p = p - 1 + extReader.Consumed;
                isPrimitive = true;
                goto AfterElement;
            }

Array:
            {
                // Each element needs at least one byte.
                if ((ulong)count > (ulong)(length - p))
                {
                    ThrowEndOfStream();
                }

                long entry = count << 2;
                if (depth == 0 && omitTopLevelBracket)
                {
                    if (count == 0)
                    {
                        isPrimitive = false;
                        goto AfterElement;
                    }

                    entry |= 1;
                }
                else
                {
                    if (count == 0)
                    {// {}
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        if (groupWriter.IndentLevel >= TinyhandGroupStack.MaxDepth)
                        {// It cannot be read back, like any other group at this depth.
                            TinyhandGroupStack.ThrowIndentationDepthException();
                        }

                        Ensure(ref writer, ref destination, ref destinationPosition, 2);
                        destination[destinationPosition] = TinyhandConstants.OpenBrace;
                        destination[destinationPosition + 1] = TinyhandConstants.CloseBrace;
                        destinationPosition += 2;
                        isPrimitive = false;
                        goto AfterElement;
                    }

                    if (indent)
                    {
                        groupWriter.AddOpen();
                    }
                    else
                    {
                        Ensure(ref writer, ref destination, ref destinationPosition, 1);
                        destination[destinationPosition++] = TinyhandConstants.OpenBrace;
                    }
                }

                if (depth == stack.Length)
                {
                    GrowStack(ref stack, ref rentedStack);
                }

                stack[depth++] = entry;
                toIdentifier = false;
                goto Next;
            }

Map:
            {
                // Each key/value pair needs at least two bytes.
                if ((ulong)count * 2 > (ulong)(length - p))
                {
                    ThrowEndOfStream();
                }

                long entry = (count << 3) | 2; // (count * 2) << 2 | IsMap
                if (depth == 0 && omitTopLevelBracket)
                {
                    if (count == 0)
                    {
                        isPrimitive = false;
                        goto AfterElement;
                    }

                    entry |= 1;
                }
                else
                {
                    if (count == 0)
                    {// {}
                        FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                        if (groupWriter.IndentLevel >= TinyhandGroupStack.MaxDepth)
                        {// It cannot be read back, like any other group at this depth.
                            TinyhandGroupStack.ThrowIndentationDepthException();
                        }

                        Ensure(ref writer, ref destination, ref destinationPosition, 2);
                        destination[destinationPosition] = TinyhandConstants.OpenBrace;
                        destination[destinationPosition + 1] = TinyhandConstants.CloseBrace;
                        destinationPosition += 2;
                        isPrimitive = false;
                        goto AfterElement;
                    }

                    if (indent)
                    {
                        groupWriter.AddOpen();
                    }
                    else
                    {
                        Ensure(ref writer, ref destination, ref destinationPosition, 1);
                        destination[destinationPosition++] = TinyhandConstants.OpenBrace;
                    }
                }

                if (depth == stack.Length)
                {
                    GrowStack(ref stack, ref rentedStack);
                }

                stack[depth++] = entry;
                toIdentifier = keyToIdentifier;
                goto Next;
            }

AfterElement:
            while (true)
            {
                if (depth == 0)
                {
                    sourcePosition = p;
                    return isPrimitive;
                }

                ref var top = ref stack[depth - 1];
                var entry = top - 4; // One item consumed.
                top = entry;
                var remaining = entry >> 2;
                if (remaining > 0)
                {
                    if ((entry & 2) != 0)
                    {// Map
                        if ((remaining & 1) != 0)
                        {// A key has been written -> "="
                            if (!isPrimitive)
                            {// Close the indented group first.
                                FlushGroup(ref writer, ref destination, ref destinationPosition, ref groupWriter);
                            }

                            Ensure(ref writer, ref destination, ref destinationPosition, 1);
                            destination[destinationPosition++] = TinyhandConstants.EqualsSign;
                            toIdentifier = false;
                        }
                        else
                        {// A value has been written -> ", " or next line
                            if (commaBetweenPairs)
                            {
                                Ensure(ref writer, ref destination, ref destinationPosition, 2);
                                destination[destinationPosition] = TinyhandConstants.Separator;
                                destination[destinationPosition + 1] = TinyhandConstants.Space;
                                destinationPosition += 2;
                            }
                            else
                            {
                                groupWriter.AddLineFeed();
                            }

                            toIdentifier = keyToIdentifier;
                        }
                    }
                    else
                    {// Array
                        if (!indent || isPrimitive)
                        {
                            Ensure(ref writer, ref destination, ref destinationPosition, 2);
                            destination[destinationPosition] = TinyhandConstants.Separator;
                            destination[destinationPosition + 1] = TinyhandConstants.Space;
                            destinationPosition += 2;
                        }
                        else
                        {
                            groupWriter.AddLineFeed();
                        }

                        toIdentifier = false;
                    }

                    goto Next;
                }

                // The container is complete.
                depth--;
                if ((entry & 1) == 0)
                {
                    if (indent)
                    {
                        groupWriter.AddClose();
                    }
                    else
                    {
                        Ensure(ref writer, ref destination, ref destinationPosition, 1);
                        destination[destinationPosition++] = TinyhandConstants.CloseBrace;
                    }
                }

                isPrimitive = false;
            }
        }
        finally
        {
            if (rentedStack is not null)
            {
                ArrayPool<long>.Shared.Return(rentedStack);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void FlushGroup(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, scoped ref TinyhandGroupWriter groupWriter)
    {
        if (groupWriter.HasPending)
        {
            Ensure(ref writer, ref destination, ref destinationPosition, TinyhandGroupWriter.MaxFlushLength);
            destinationPosition += groupWriter.FlushCore(destination.Slice(destinationPosition));
        }
    }

    /// <summary>
    /// Makes sure that <paramref name="size"/> bytes can be written to <paramref name="destination"/> at <paramref name="destinationPosition"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Ensure(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, int size)
    {
        if (destination.Length - destinationPosition < size)
        {
            Refill(ref writer, ref destination, ref destinationPosition, size);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Refill(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, int size)
    {
        writer.Advance(destinationPosition);
        destination = writer.GetSpan(Math.Max(size, OutputSpanHint));
        destinationPosition = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte ReadUInt8(ref byte src, ref int p, int length)
    {
        if (length - p < 1)
        {
            ThrowEndOfStream();
        }

        var value = Unsafe.Add(ref src, p);
        p += 1;
        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ushort ReadUInt16(ref byte src, ref int p, int length)
    {
        if (length - p < 2)
        {
            ThrowEndOfStream();
        }

        var value = BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref src, p)));
        p += 2;
        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ReadUInt32(ref byte src, ref int p, int length)
    {
        if (length - p < 4)
        {
            ThrowEndOfStream();
        }

        var value = BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref src, p)));
        p += 4;
        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ReadUInt64(ref byte src, ref int p, int length)
    {
        if (length - p < 8)
        {
            ThrowEndOfStream();
        }

        var value = BinaryPrimitives.ReverseEndianness(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref src, p)));
        p += 8;
        return value;
    }

    /// <summary>
    /// Reads a 32-bit length that must fit in the remaining data.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ReadLength32(ref byte src, ref int p, int length)
    {
        var value = ReadUInt32(ref src, ref p, length);
        if (value > (uint)(length - p))
        {
            ThrowEndOfStream();
        }

        return (int)value;
    }

    /// <summary>
    /// Writes a number from 0 to 999 (3 bytes must be available).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteSmallNumber(Span<byte> destination, ref int destinationPosition, uint value)
    {
        if (value < 10)
        {
            destination[destinationPosition] = (byte)('0' + value);
            destinationPosition += 1;
        }
        else if (value < 100)
        {
            var tens = value / 10;
            destination[destinationPosition] = (byte)('0' + tens);
            destination[destinationPosition + 1] = (byte)('0' + (value - (tens * 10)));
            destinationPosition += 2;
        }
        else
        {
            var hundreds = value / 100;
            var rest = value - (hundreds * 100);
            var tens = rest / 10;
            destination[destinationPosition] = (byte)('0' + hundreds);
            destination[destinationPosition + 1] = (byte)('0' + tens);
            destination[destinationPosition + 2] = (byte)('0' + (rest - (tens * 10)));
            destinationPosition += 3;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteUInt64(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, ulong value)
    {
        Ensure(ref writer, ref destination, ref destinationPosition, TinyhandConstants.MaximumFormatUInt64Length);
        Utf8Formatter.TryFormat(value, destination.Slice(destinationPosition), out var written);
        destinationPosition += written;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteInt64(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, long value)
    {
        Ensure(ref writer, ref destination, ref destinationPosition, TinyhandConstants.MaximumFormatInt64Length);
        Utf8Formatter.TryFormat(value, destination.Slice(destinationPosition), out var written);
        destinationPosition += written;
    }

    private static void WriteSingle(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, float value)
    {
        Ensure(ref writer, ref destination, ref destinationPosition, MaxFormattedNumberLength);
        if (float.IsFinite(value))
        {
            if (value == 0 && float.IsNegative(value))
            {// "-0" would be read back as the integer 0.
                TinyhandConstants.NegativeZeroSpan.CopyTo(destination.Slice(destinationPosition));
                destinationPosition += TinyhandConstants.NegativeZeroSpan.Length;
                return;
            }

            Utf8Formatter.TryFormat(value, destination.Slice(destinationPosition), out var written);
            destinationPosition += written;
        }
        else
        {
            WriteNonFinite(destination, ref destinationPosition, float.IsNaN(value), float.IsPositiveInfinity(value));
        }
    }

    private static void WriteDouble(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, double value)
    {
        Ensure(ref writer, ref destination, ref destinationPosition, MaxFormattedNumberLength);
        if (double.IsFinite(value))
        {
            if (value == 0 && double.IsNegative(value))
            {// "-0" would be read back as the integer 0.
                TinyhandConstants.NegativeZeroSpan.CopyTo(destination.Slice(destinationPosition));
                destinationPosition += TinyhandConstants.NegativeZeroSpan.Length;
                return;
            }

            Utf8Formatter.TryFormat(value, destination.Slice(destinationPosition), out var written);
            destinationPosition += written;
        }
        else
        {
            WriteNonFinite(destination, ref destinationPosition, double.IsNaN(value), double.IsPositiveInfinity(value));
        }
    }

    private static void WriteNonFinite(Span<byte> destination, ref int destinationPosition, bool isNaN, bool isPositiveInfinity)
    {
        var span = isNaN
            ? TinyhandConstants.DoubleNaNSpan
            : isPositiveInfinity ? TinyhandConstants.DoublePositiveInfinitySpan : TinyhandConstants.DoubleNegativeInfinitySpan;
        span.CopyTo(destination.Slice(destinationPosition));
        destinationPosition += span.Length;
    }

    /// <summary>
    /// Writes a string surrounded by quotes, escaping the characters that need it.
    /// </summary>
    private static void WriteQuotedString(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, scoped ReadOnlySpan<byte> utf8)
    {
        var index = utf8.IndexOfAny(EscapeSearchValues);
        if (index < 0)
        {// Nothing to escape: a single copy.
            Ensure(ref writer, ref destination, ref destinationPosition, utf8.Length + 2);
            destination[destinationPosition++] = TinyhandConstants.Quote;
            utf8.CopyTo(destination.Slice(destinationPosition));
            destinationPosition += utf8.Length;
            destination[destinationPosition++] = TinyhandConstants.Quote;
            return;
        }

        WriteEscapedString(ref writer, ref destination, ref destinationPosition, utf8, index);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteEscapedString(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, scoped ReadOnlySpan<byte> utf8, int firstEscape)
    {
        ReadOnlySpan<byte> table = EscapeTable;

        // Count the escapes so that the whole string fits in one span.
        var extra = 0;
        for (var i = firstEscape; i < utf8.Length; i++)
        {
            if (table[utf8[i]] != 0)
            {
                extra = checked(extra + 1);
            }
            else if (utf8[i] < 0x20)
            {
                extra = checked(extra + 5);
            }
        }

        Ensure(ref writer, ref destination, ref destinationPosition, checked(utf8.Length + extra + 2));
        var span = destination;
        var position = destinationPosition;
        span[position++] = TinyhandConstants.Quote;

        var from = 0;
        var index = firstEscape;
        while (true)
        {
            utf8.Slice(from, index - from).CopyTo(span.Slice(position));
            position += index - from;
            var escaped = table[utf8[index]];
            if (escaped != 0)
            {
                span[position] = TinyhandConstants.BackSlash;
                span[position + 1] = escaped;
                position += 2;
            }
            else
            {
                "\\u00"u8.CopyTo(span.Slice(position));
                span[position + 4] = "0123456789abcdef"u8[utf8[index] >> 4];
                span[position + 5] = "0123456789abcdef"u8[utf8[index] & 0xf];
                position += 6;
            }

            from = index + 1;

            var next = utf8.Slice(from).IndexOfAny(EscapeSearchValues);
            if (next < 0)
            {
                break;
            }

            index = from + next;
        }

        utf8.Slice(from).CopyTo(span.Slice(position));
        position += utf8.Length - from;
        span[position++] = TinyhandConstants.Quote;
        destinationPosition = position;
    }

    /// <summary>
    /// Writes the invariant text of a value, which must be short and must not need escaping, surrounded by quotes.
    /// </summary>
    private static void WriteQuotedValue<T>(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, T value, ReadOnlySpan<char> format)
        where T : IUtf8SpanFormattable
    {
        const int MaxLength = 64;
        Ensure(ref writer, ref destination, ref destinationPosition, MaxLength);
        destination[destinationPosition++] = TinyhandConstants.Quote;
        value.TryFormat(destination.Slice(destinationPosition), out var written, format, CultureInfo.InvariantCulture);
        destinationPosition += written;
        destination[destinationPosition++] = TinyhandConstants.Quote;
    }

    private static void WriteExtensionAsString(ref TinyhandRawWriter writer, ref Span<byte> destination, ref int destinationPosition, byte typeCode, scoped ReadOnlySpan<byte> data)
    {// "[TypeCode,\"Base64\"]"
        var maxLength = Base64.GetMaxEncodedToUtf8Length(data.Length) + 16;
        Ensure(ref writer, ref destination, ref destinationPosition, maxLength);
        var span = destination;
        var position = destinationPosition;
        span[position++] = TinyhandConstants.Quote;
        span[position++] = TinyhandConstants.OpenBracket;
        Utf8Formatter.TryFormat((int)typeCode, span.Slice(position), out var written);
        position += written;
        span[position] = TinyhandConstants.Separator;
        span[position + 1] = TinyhandConstants.BackSlash;
        span[position + 2] = TinyhandConstants.Quote;
        position += 3;
        Base64.EncodeToUtf8(data, span.Slice(position), out _, out written);
        position += written;
        span[position] = TinyhandConstants.BackSlash;
        span[position + 1] = TinyhandConstants.Quote;
        span[position + 2] = TinyhandConstants.CloseBracket;
        span[position + 3] = TinyhandConstants.Quote;
        destinationPosition = position + 4;
    }

    private static void GrowStack(scoped ref Span<long> stack, ref long[]? rentedStack)
    {
        var newStack = ArrayPool<long>.Shared.Rent(stack.Length * 2);
        stack.CopyTo(newStack);
        if (rentedStack is not null)
        {
            ArrayPool<long>.Shared.Return(rentedStack);
        }

        rentedStack = newStack;
        stack = newStack;
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowEndOfStream()
    {
        throw new EndOfStreamException();
    }

    private static bool IsValidIdentifier(ReadOnlySpan<byte> s)
    {
        if (s.Length == 0)
        {// Empty
            return false;
        }

        var first = s[0];
        if (TinyhandHelper.IsDigit(first) || first == (byte)'+' || first == (byte)'-' ||
            first == TinyhandConstants.ModifierPrefix || first == TinyhandConstants.IdentifierPrefix || first < 0x20)
        {// A number, a modifier, a special identifier or a control character would not be read back as the same identifier.
            return false;
        }

        if (TinyhandUtf8Reader.HasDelimiter(s) || s.IndexOf(TinyhandConstants.SingleQuote) >= 0)
        {// Has delimiter, or a quote ('string' or b'binary').
            return false;
        }

        if (first == 0xEF && s.StartsWith(TinyhandConstants.Utf8Bom))
        {// U+FEFF at the beginning of the text would be skipped as the byte order mark.
            return false;
        }

        if (s.StartsWith("double."u8))
        {// double.NaN, double.PositiveInfinity, double.NegativeInfinity
            return false;
        }

        // Every reserved word (null, true, false and the modifier names) is 3 to 8 bytes long, so other lengths skip the lookup.
        if ((uint)(s.Length - 3) <= 5 && TinyhandHelper.ReservedTable.TryGetValue(s, out _))
        {// Reserved
            return false;
        }

        return true;
    }

    #endregion

    #region Utf8ToBinary

    /// <summary>
    /// A growable buffer for the binary produced from UTF-8 text.<br/>
    /// It starts as a thread-static array (or a pooled one when the thread-static array is already in use) and moves to a larger pooled array on demand.
    /// </summary>
    internal ref struct BinaryBuffer
    {
        [ThreadStatic]
        private static byte[]? threadStaticArray;

        [ThreadStatic]
        private static bool threadStaticArrayInUse;

        private byte[] array;
        private byte[]? rentedArray;
        private bool ownsThreadStaticArray;

        public static BinaryBuffer Acquire()
        {
            var buffer = default(BinaryBuffer);
            if (!threadStaticArrayInUse)
            {
                threadStaticArrayInUse = true;
                buffer.ownsThreadStaticArray = true;
                buffer.array = threadStaticArray ??= new byte[InitialBufferSize];
            }
            else
            {
                buffer.rentedArray = ArrayPool<byte>.Shared.Rent(InitialBufferSize);
                buffer.array = buffer.rentedArray;
            }

            return buffer;
        }

        public byte[] Array => this.array;

        public int Length { get; set; }

        public ReadOnlySpan<byte> Span => this.array.AsSpan(0, this.Length);

        public void Release()
        {
            if (this.rentedArray is not null)
            {
                ArrayPool<byte>.Shared.Return(this.rentedArray);
                this.rentedArray = null;
            }

            if (this.ownsThreadStaticArray)
            {
                threadStaticArrayInUse = false;
                this.ownsThreadStaticArray = false;
            }

            this.array = System.Array.Empty<byte>();
        }

        /// <summary>
        /// Grows the buffer so that <paramref name="size"/> more bytes fit after <paramref name="length"/> bytes.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public byte[] Grow(int length, int size)
        {
            var newSize = Math.Max(this.array.Length * 2, length + size);
            var newArray = ArrayPool<byte>.Shared.Rent(newSize);
            this.array.AsSpan(0, length).CopyTo(newArray);
            if (this.rentedArray is not null)
            {
                ArrayPool<byte>.Shared.Return(this.rentedArray);
            }

            this.rentedArray = newArray;
            this.array = newArray;
            return newArray;
        }
    }

    /// <summary>
    /// A group of the text that has not been closed yet.
    /// </summary>
    private struct OpenGroup
    {
        public int HeaderPosition; // The position of its header in the binary.
        public int ItemCount; // The number of keys and values.
        public int AssignmentCount; // The number of equals signs.

        /// <summary>
        /// Gets a value indicating whether an equals sign can follow: there is exactly one item that does not belong to another assignment.
        /// </summary>
        public readonly bool HasKey => this.ItemCount == (this.AssignmentCount * 2) + 1;

        /// <summary>
        /// Gets a value indicating whether the group has no equals signs, or every item is "key = value".
        /// </summary>
        public readonly bool IsRegular => this.AssignmentCount == 0 || this.ItemCount == this.AssignmentCount * 2;
    }

    /// <summary>
    /// The binary position of an atom and its position in the text (used to report errors).
    /// </summary>
    internal struct AtomPosition
    {
        public int Position;
        public int LineNumber;
        public int BytePositionInLine;

        public AtomPosition(int position, int lineNumber, int bytePositionInLine)
        {
            this.Position = position;
            this.LineNumber = lineNumber;
            this.BytePositionInLine = bytePositionInLine;
        }
    }

    /// <summary>
    /// Finds the position in UTF-8 text that belongs to a position in the binary data that was created from the text. Use it to report the location of an error.
    /// </summary>
    /// <param name="utf8">The UTF-8 text.</param>
    /// <param name="position">The zero-based index of a byte in the binary data, such as the first byte of a value.</param>
    /// <param name="omitTopLevelBracket"><see langword="true"/> if the braces around the whole text are omitted.</param>
    /// <returns>The position of the last value that starts at or before the byte, or the default value if there is none.</returns>
    /// <exception cref="TinyhandException">The text is not valid. The message contains the line and the byte position in most cases.</exception>
    public static TinyhandUtf8LinePosition GetTextPositionFromBinaryPosition(ReadOnlySpan<byte> utf8, long position, bool omitTopLevelBracket = false)
    {
        var positions = new List<AtomPosition>();
        var buffer = BinaryBuffer.Acquire();
        try
        {
            FromUtf8ToBinaryWithReader(utf8, omitTopLevelBracket, ref buffer, positions);
        }
        finally
        {
            buffer.Release();
        }

        // The positions are sorted, so the last atom that starts at or before the position is wanted.
        var result = default(TinyhandUtf8LinePosition);
        var span = CollectionsMarshal.AsSpan(positions);
        for (var i = 0; i < span.Length; i++)
        {
            if (span[i].Position > position)
            {
                break;
            }

            result.LineNumber = span[i].LineNumber;
            result.BytePositionInLine = span[i].BytePositionInLine;
        }

        return result;
    }

    /// <summary>
    /// Converts UTF-8 text to binary data.
    /// </summary>
    /// <param name="utf8">The UTF-8 text.</param>
    /// <param name="writer">The writer that receives the binary data.</param>
    /// <param name="omitTopLevelBracket"><see langword="true"/> if the braces around the whole text are omitted: the top-level items form one array or map. Otherwise, they are written one after another, without an array or a map around them.</param>
    /// <exception cref="TinyhandException">The text is not valid. The message contains the line and the byte position in most cases.</exception>
    /// <remarks>
    /// A group with assignments becomes a map, and another group becomes an array. Identifiers and strings become strings. Modifiers and comments are ignored.
    /// </remarks>
    public static void FromUtf8ToBinary(ReadOnlySpan<byte> utf8, ref TinyhandWriter writer, bool omitTopLevelBracket = false)
    {
        var buffer = BinaryBuffer.Acquire();
        try
        {
            FromUtf8ToBinary(utf8, omitTopLevelBracket, ref buffer);
            writer.WriteRaw(buffer.Span);
        }
        finally
        {
            buffer.Release();
        }
    }

    /// <summary>
    /// Converts UTF-8 text to a sequence of byte stored in <paramref name="buffer"/> (which must be acquired and released by the caller).
    /// </summary>
    /// <param name="utf8">UTF-8 text.</param>
    /// <param name="omitTopLevelBracket"><see langword="true"/> if the input omits its outer group delimiters.</param>
    /// <param name="buffer">The buffer that receives the binary.</param>
    /// <param name="maximumDiagnosticBytes">The position of an error is not searched if the text is longer, because this can use far more memory than the text.</param>
    internal static void FromUtf8ToBinary(ReadOnlySpan<byte> utf8, bool omitTopLevelBracket, ref BinaryBuffer buffer, int maximumDiagnosticBytes = int.MaxValue)
    {
        bool isRegular;
        try
        {
            isRegular = FromUtf8ToBinaryFast(utf8, omitTopLevelBracket, ref buffer);
        }
        catch (FormatException ex) when (utf8.Length > maximumDiagnosticBytes)
        {
            throw new TinyhandException("Invalid Tinyhand syntax.", ex);
        }
        catch (Exception ex) when (ex is TinyhandException or FormatException && utf8.Length <= maximumDiagnosticBytes)
        {// The specialized lexer does not track positions,
            // so the reader, which recognizes the same syntax, reports the error with the exact position.
            // If the reader accepts the text, the lexer disagrees with it, and its own exception is rethrown.
            FromUtf8ToBinaryWithReader(utf8, omitTopLevelBracket, ref buffer, null);
            throw;
        }

        if (!isRegular)
        {
            if (utf8.Length > maximumDiagnosticBytes)
            {
                ThrowInvalidText();
            }

            ThrowIrregularGroup(utf8);
        }
    }

    /// <summary>
    /// Reports the brace that is not closed, or the first item that is not "key = value" in a group with equals signs.<br/>
    /// The text would lose values if such items were paired or skipped, as in { Host = my server, Port : 80 }.<br/>
    /// The converters count the items only. The syntax tree tells the elements apart, and it knows their positions.
    /// </summary>
    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowIrregularGroup(ReadOnlySpan<byte> utf8)
    {
        FromElementToBinary(TinyhandParser.ParseRoot(utf8), out _, TinyhandSerializerOptions.Standard);
        throw new TinyhandException("Invalid Tinyhand syntax."); // Not reached: the tree has the same groups and items.
    }

    /// <summary>
    /// The text to binary conversion built on <see cref="TinyhandUtf8Reader"/>.<br/>
    /// It produces exactly the same binary as the specialized lexer and additionally records the text position of every atom,
    /// which is what error reporting needs. The normal path uses the faster specialized lexer.<br/>
    /// A group header is reserved as a single byte when the group starts and patched when the group ends;
    /// when the group turns out to have more than 15 items, the content is shifted to make room for a larger header.
    /// This keeps the whole output in one contiguous buffer without scratch writers.
    /// </summary>
    internal static void FromUtf8ToBinaryWithReader(ReadOnlySpan<byte> utf8, bool omitTopLevelBracket, ref BinaryBuffer buffer, List<AtomPosition>? positions)
    {
        var reader = new TinyhandUtf8Reader(utf8, false, true); // Separators are not needed.
        var array = buffer.Array;
        var position = 0;

        // The first entry is the top level group, whose brackets are omitted or do not exist. The group stack of the text limits the depth.
        Span<OpenGroup> stack = stackalloc OpenGroup[TinyhandGroupStack.MaxDepth + 1];
        stack[0] = default;
        var depth = 0;

        if (omitTopLevelBracket)
        {// The header of the top level group.
            array = EnsureCapacity(ref buffer, array, position, 1);
            position = 1;
        }

        while (reader.Read())
        {
            switch (reader.AtomType)
            {
                case TinyhandAtomType.StartGroup: // {
                    positions?.Add(new(position, reader.AtomLineNumber, reader.AtomBytePositionInLine));
                    array = EnsureCapacity(ref buffer, array, position, 1);
                    stack[++depth] = new OpenGroup { HeaderPosition = position };
                    position++;
                    break;

                case TinyhandAtomType.EndGroup: // }
                    if (!stack[depth].IsRegular)
                    {
                        ThrowIrregularGroup(utf8);
                    }

                    array = FinalizeGroup(in stack[depth--], ref buffer, array, ref position, positions);
                    stack[depth].ItemCount++;
                    break;

                case TinyhandAtomType.Identifier: // objectA
                case TinyhandAtomType.String: // "text"
                    {
                        positions?.Add(new(position, reader.AtomLineNumber, reader.AtomBytePositionInLine));
                        var value = reader.ValueSpan;
                        array = EnsureCapacity(ref buffer, array, position, value.Length + 5);
                        position = WriteStringHeader(array, position, value.Length);
                        value.CopyTo(array.AsSpan(position));
                        position += value.Length;
                        stack[depth].ItemCount++;
                        break;
                    }

                case TinyhandAtomType.SpecialIdentifier: // @mode
                    {
                        positions?.Add(new(position, reader.AtomLineNumber, reader.AtomBytePositionInLine));
                        var value = reader.ValueSpan;
                        array = EnsureCapacity(ref buffer, array, position, value.Length + 6);
                        position = WriteStringHeader(array, position, value.Length + 1);
                        array[position++] = TinyhandConstants.IdentifierPrefix;
                        value.CopyTo(array.AsSpan(position));
                        position += value.Length;
                        stack[depth].ItemCount++;
                        break;
                    }

                case TinyhandAtomType.Assignment: // =
                    if (!stack[depth].HasKey)
                    {
                        ThrowIrregularGroup(utf8);
                    }

                    stack[depth].AssignmentCount++;
                    break;

                case TinyhandAtomType.Binary: // b"Base64"
                    {
                        positions?.Add(new(position, reader.AtomLineNumber, reader.AtomBytePositionInLine));
                        var base64 = reader.ValueSpan;
                        var decodedLength = reader.GetBase64DecodedLength();
                        array = EnsureCapacity(ref buffer, array, position, decodedLength + 5);
                        position = WriteBinHeader(array, position, decodedLength);
                        if (!Arc.Crypto.FastBase64Url.TryDecode(base64, array.AsSpan(position, decodedLength), out var written) ||
                            written != decodedLength)
                        {
                            reader.ThrowBase64Exception();
                        }

                        position += decodedLength;
                        stack[depth].ItemCount++;
                        break;
                    }

                case TinyhandAtomType.Long: // -123(long)
                    positions?.Add(new(position, reader.AtomLineNumber, reader.AtomBytePositionInLine));
                    array = EnsureCapacity(ref buffer, array, position, 9);
                    position = WriteInt64(array, position, reader.ValueLong);
                    stack[depth].ItemCount++;
                    break;

                case TinyhandAtomType.ULong: // 123(ulong)
                    positions?.Add(new(position, reader.AtomLineNumber, reader.AtomBytePositionInLine));
                    array = EnsureCapacity(ref buffer, array, position, 9);
                    position = WriteUInt64(array, position, reader.ValueULong);
                    stack[depth].ItemCount++;
                    break;

                case TinyhandAtomType.Double: // 1.23(double)
                    positions?.Add(new(position, reader.AtomLineNumber, reader.AtomBytePositionInLine));
                    array = EnsureCapacity(ref buffer, array, position, 9);
                    array[position] = MessagePackCode.Float64;
                    BinaryPrimitives.WriteDoubleBigEndian(array.AsSpan(position + 1), reader.ValueDouble);
                    position += 9;
                    stack[depth].ItemCount++;
                    break;

                case TinyhandAtomType.Null: // null
                    positions?.Add(new(position, reader.AtomLineNumber, reader.AtomBytePositionInLine));
                    array = EnsureCapacity(ref buffer, array, position, 1);
                    array[position++] = MessagePackCode.Nil;
                    stack[depth].ItemCount++;
                    break;

                case TinyhandAtomType.True: // true
                    positions?.Add(new(position, reader.AtomLineNumber, reader.AtomBytePositionInLine));
                    array = EnsureCapacity(ref buffer, array, position, 1);
                    array[position++] = MessagePackCode.True;
                    stack[depth].ItemCount++;
                    break;

                case TinyhandAtomType.False: // false
                    positions?.Add(new(position, reader.AtomLineNumber, reader.AtomBytePositionInLine));
                    array = EnsureCapacity(ref buffer, array, position, 1);
                    array[position++] = MessagePackCode.False;
                    stack[depth].ItemCount++;
                    break;

                default: // Separator, LineFeed, Modifier, Comment
                    break;
            }
        }

        if (depth > 0 || !stack[0].IsRegular)
        {// The groups that are opened by the indentation have been closed, so a brace is open.
            ThrowIrregularGroup(utf8);
        }

        if (omitTopLevelBracket)
        {
            array = FinalizeGroup(in stack[0], ref buffer, array, ref position, positions);
        }

        buffer.Length = position;
    }

    /// <summary>
    /// Writes the header of a completed group. The header was reserved as one byte; a larger header shifts the content of the group.
    /// </summary>
    private static byte[] FinalizeGroup(ref readonly OpenGroup group, ref BinaryBuffer buffer, byte[] array, ref int position, List<AtomPosition>? positions)
    {
        var headerPosition = group.HeaderPosition;
        var isMap = group.AssignmentCount != 0;
        var n = isMap ? group.AssignmentCount : group.ItemCount;
        if (n <= MessagePackRange.MaxFixMapCount)
        {// MaxFixMapCount == MaxFixArrayCount
            array[headerPosition] = (byte)((isMap ? MessagePackCode.MinFixMap : MessagePackCode.MinFixArray) | n);
            return array;
        }

        var shift = n <= ushort.MaxValue ? 2 : 4;
        array = EnsureCapacity(ref buffer, array, position, shift);
        var contentPosition = headerPosition + 1;
        System.Array.Copy(array, contentPosition, array, contentPosition + shift, position - contentPosition);
        position += shift;

        if (shift == 2)
        {
            array[headerPosition] = isMap ? MessagePackCode.Map16 : MessagePackCode.Array16;
            BinaryPrimitives.WriteUInt16BigEndian(array.AsSpan(headerPosition + 1), (ushort)n);
        }
        else
        {
            array[headerPosition] = isMap ? MessagePackCode.Map32 : MessagePackCode.Array32;
            BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(headerPosition + 1), (uint)n);
        }

        if (positions is not null)
        {
            var span = CollectionsMarshal.AsSpan(positions);
            for (var i = span.Length - 1; i >= 0 && span[i].Position > headerPosition; i--)
            {
                span[i].Position += shift;
            }
        }

        return array;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte[] EnsureCapacity(ref BinaryBuffer buffer, byte[] array, int position, int size)
    {
        if (array.Length - position < size)
        {
            return buffer.Grow(position, size);
        }

        return array;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteStringHeader(byte[] array, int position, int byteCount)
    {
        if (byteCount <= MessagePackRange.MaxFixStringLength)
        {
            array[position] = (byte)(MessagePackCode.MinFixStr | byteCount);
            return position + 1;
        }
        else if (byteCount <= byte.MaxValue)
        {
            array[position] = MessagePackCode.Str8;
            array[position + 1] = unchecked((byte)byteCount);
            return position + 2;
        }
        else if (byteCount <= ushort.MaxValue)
        {
            array[position] = MessagePackCode.Str16;
            BinaryPrimitives.WriteUInt16BigEndian(array.AsSpan(position + 1), (ushort)byteCount);
            return position + 3;
        }
        else
        {
            array[position] = MessagePackCode.Str32;
            BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(position + 1), (uint)byteCount);
            return position + 5;
        }
    }

    private static int WriteBinHeader(byte[] array, int position, int length)
    {
        if (length <= byte.MaxValue)
        {
            array[position] = MessagePackCode.Bin8;
            array[position + 1] = unchecked((byte)length);
            return position + 2;
        }
        else if (length <= ushort.MaxValue)
        {
            array[position] = MessagePackCode.Bin16;
            BinaryPrimitives.WriteUInt16BigEndian(array.AsSpan(position + 1), (ushort)length);
            return position + 3;
        }
        else
        {
            array[position] = MessagePackCode.Bin32;
            BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(position + 1), (uint)length);
            return position + 5;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteUInt64(byte[] array, int position, ulong value)
    {
        if (value <= MessagePackRange.MaxFixPositiveInt)
        {
            array[position] = unchecked((byte)value);
            return position + 1;
        }
        else if (value <= byte.MaxValue)
        {
            array[position] = MessagePackCode.UInt8;
            array[position + 1] = unchecked((byte)value);
            return position + 2;
        }
        else if (value <= ushort.MaxValue)
        {
            array[position] = MessagePackCode.UInt16;
            BinaryPrimitives.WriteUInt16BigEndian(array.AsSpan(position + 1), (ushort)value);
            return position + 3;
        }
        else if (value <= uint.MaxValue)
        {
            array[position] = MessagePackCode.UInt32;
            BinaryPrimitives.WriteUInt32BigEndian(array.AsSpan(position + 1), (uint)value);
            return position + 5;
        }
        else
        {
            array[position] = MessagePackCode.UInt64;
            BinaryPrimitives.WriteUInt64BigEndian(array.AsSpan(position + 1), value);
            return position + 9;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteInt64(byte[] array, int position, long value)
    {
        if (value >= 0)
        {
            return WriteUInt64(array, position, (ulong)value);
        }
        else if (value >= MessagePackRange.MinFixNegativeInt)
        {
            array[position] = unchecked((byte)value);
            return position + 1;
        }
        else if (value >= sbyte.MinValue)
        {
            array[position] = MessagePackCode.Int8;
            array[position + 1] = unchecked((byte)value);
            return position + 2;
        }
        else if (value >= short.MinValue)
        {
            array[position] = MessagePackCode.Int16;
            BinaryPrimitives.WriteInt16BigEndian(array.AsSpan(position + 1), (short)value);
            return position + 3;
        }
        else if (value >= int.MinValue)
        {
            array[position] = MessagePackCode.Int32;
            BinaryPrimitives.WriteInt32BigEndian(array.AsSpan(position + 1), (int)value);
            return position + 5;
        }
        else
        {
            array[position] = MessagePackCode.Int64;
            BinaryPrimitives.WriteInt64BigEndian(array.AsSpan(position + 1), value);
            return position + 9;
        }
    }

    #endregion

    #region Element

    /// <summary>
    /// Converts a syntax tree to binary data.
    /// </summary>
    /// <param name="element">The syntax tree.</param>
    /// <param name="byteArray">The binary data in a new array.</param>
    /// <param name="options">The options. They have no effect at present, and the data is never compressed.</param>
    /// <exception cref="TinyhandException">An assignment has no key or no value, or a group with assignments has other elements. The message contains the line and the byte position.</exception>
    public static void FromElementToBinary(Element element, out byte[] byteArray, TinyhandSerializerOptions options)
    {
        if (initialBuffer == null)
        {
            initialBuffer = new byte[InitialBufferSize];
        }

        var w = new TinyhandWriter(initialBuffer);
        try
        {
            FromElementToBinary_Core(element, ref w, null);
            byteArray = w.FlushAndGetArray();
        }
        finally
        {
            w.Dispose();
        }
    }

    /// <summary>
    /// Finds the element that belongs to a position in the binary data that was created from a syntax tree.
    /// </summary>
    /// <param name="element">The syntax tree.</param>
    /// <param name="position">The number of bytes that were read, including at least the first byte of the value. See <see cref="TinyhandReader.Consumed"/>.</param>
    /// <param name="options">The options. They have no effect at present.</param>
    /// <returns>The element, or null if there is none.</returns>
    /// <exception cref="TinyhandException">The syntax tree cannot be converted to binary data.</exception>
    public static Element? GetElementFromPosition(Element element, long position, TinyhandSerializerOptions options)
    {
        if (initialBuffer == null)
        {
            initialBuffer = new byte[InitialBufferSize];
        }

        var w = new TinyhandWriter(initialBuffer);
        try
        {
            var state = new ToBinaryCoreState(position);
            FromElementToBinary_Core(element, ref w, state);
            return state.GetResult(w.Written);
        }
        finally
        {
            w.Dispose();
        }
    }

    /// <summary>
    /// Finds the element that corresponds to a position in the binary.
    /// </summary>
    internal class ToBinaryCoreState
    {
        public ToBinaryCoreState(long positionToSearch)
        {
            this.PositionToSearch = positionToSearch;
        }

        public long PositionToSearch { get; }

        public Element? PreviousElement { get; set; }

        public Element? ElementFound { get; set; }

        /// <summary>
        /// Checks the next element before it is written.
        /// </summary>
        /// <param name="element">The next element.</param>
        /// <param name="written">The number of bytes written before the element.</param>
        /// <returns><see langword="true"/> if the element has been found, so that nothing more has to be written.</returns>
        public bool Next(Element element, long written)
        {
            if (this.ElementFound != null)
            {// Found
                return true;
            }

            if (written < this.PositionToSearch)
            {
                this.PreviousElement = element;
                return false;
            }

            this.ElementFound = this.PreviousElement;
            return true;
        }

        public Element? GetResult(long written)
        {// No element follows the last one, so it is found by the end of the data.
            return this.ElementFound ?? (this.PositionToSearch <= written ? this.PreviousElement : null);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void FromAssignmentToBinary(Assignment assignment, ref TinyhandWriter writer, ToBinaryCoreState? state)
    {
        if (assignment.LeftElement is not { Type: ElementType.Value or ElementType.Group } left ||
            assignment.RightElement is not { Type: ElementType.Value or ElementType.Group } right)
        {
            throw CreateAssignmentException(assignment);
        }

        FromElementToBinary_Core(left, ref writer, state);
        FromElementToBinary_Core(right, ref writer, state);
    }

    /// <summary>
    /// Creates the exception for an assignment without a key or a value. A modifier is neither of them, and an assignment as a key or a value has no binary representation.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static TinyhandException CreateAssignmentException(Assignment assignment)
    {
        if (assignment.LeftElement is Assignment || assignment.RightElement is Assignment)
        {// a = b = c
            while (assignment.LeftElement is Assignment { LeftElement: Assignment } left)
            {// Report the first equals sign without a key of its own.
                assignment = left;
            }

            return CreateElementException(assignment, "An assignment cannot be a key or a value. Check for a missing value in front of it.");
        }

        return CreateElementException(assignment, assignment.LeftElement is Value or Group ? "The value after the equals sign is missing." : "The key in front of the equals sign is missing.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static TinyhandException CreateElementException(Element element, string message)
        => new($"Line: {element.LineNumber}, Byte Position: {element.BytePositionInLine}, {message}");

    private static void FromElementToBinary_Core(Element element, ref TinyhandWriter writer, ToBinaryCoreState? state)
    {
        if (state is not null && state.Next(element, writer.Written))
        {
            return;
        }

        if (element.Type == ElementType.Value)
        {
            Value v = (Value)element;
            switch (v.ValueType)
            {
                case ValueElementType.Binary:
                    writer.Write(((BinaryValue)v).ValueBinary);
                    break;

                case ValueElementType.Bool:
                    writer.Write(((BoolValue)v).ValueBool);
                    break;

                case ValueElementType.Double:
                    writer.Write(((DoubleValue)v).ValueDouble);
                    break;

                case ValueElementType.Long:
                    writer.Write(((LongValue)v).ValueLong);
                    break;

                case ValueElementType.ULong:
                    writer.Write(((ULongValue)v).ValueULong);
                    break;

                case ValueElementType.Null:
                    writer.WriteNil();
                    break;

                case ValueElementType.String:
                    writer.WriteString(((StringValue)v).Utf8);
                    break;

                case ValueElementType.Identifier:
                    writer.WriteString(((IdentifierValue)v).Utf8);
                    break;

                case ValueElementType.SpecialIdentifier:
                    var utf8 = ((IdentifierValue)v).Utf8;
                    writer.WriteStringHeader(utf8.Length + 1);
                    writer.WriteRawUInt8(TinyhandConstants.IdentifierPrefix);
                    writer.WriteRaw(utf8);
                    break;
            }
        }
        else if (element.Type == ElementType.Assignment)
        {
            FromAssignmentToBinary((Assignment)element, ref writer, state);
        }
        else if (element.Type == ElementType.Group)
        {
            var elements = CollectionsMarshal.AsSpan(((Group)element).ElementList);
            var isMap = false;
            var count = elements.Length;
            foreach (var x in elements)
            {
                if (x.Type == ElementType.Assignment)
                {
                    isMap = true;
                }
                else if (x.Type is ElementType.Modifier or ElementType.LineFeed or ElementType.Comment)
                {// These elements have no binary representation.
                    count--;
                }
            }

            if (isMap)
            {
                writer.WriteMapHeader(count);
            }
            else
            {
                writer.WriteArrayHeader(count);
            }

            foreach (var x in elements)
            {
                if (x.Type == ElementType.Assignment)
                {
                    if (state is null || !state.Next(x, writer.Written))
                    {
                        FromAssignmentToBinary((Assignment)x, ref writer, state);
                    }
                }
                else if (x.Type is not (ElementType.Modifier or ElementType.LineFeed or ElementType.Comment))
                {
                    if (isMap)
                    {
                        throw CreateElementException(x, "Every item of this group must be \"key = value\". Check for missing quotation marks, equals signs, or braces, and for wrong indentation.");
                    }

                    FromElementToBinary_Core(x, ref writer, state);
                }
            }
        }
    }

    /// <summary>
    /// Converts binary data to a syntax tree. LZ4-compressed data is decompressed automatically.
    /// </summary>
    /// <param name="byteArray">The binary data.</param>
    /// <param name="element">The syntax tree: a <see cref="Group"/> for an array or a map, and a <see cref="Value"/> otherwise.</param>
    /// <param name="options">The options. The security limits are used.</param>
    /// <remarks>
    /// Only the first value is converted. Data after it is ignored, or causes a <see cref="TinyhandException"/> with <see cref="TinyhandSecurity.RequireCompleteInput"/>.<br/>
    /// A string key of a map becomes an <see cref="IdentifierValue"/> if it can be written without quotation marks; otherwise, it becomes a <see cref="StringValue"/>.
    /// </remarks>
    public static void FromBinaryToElement(byte[] byteArray, out Element element, TinyhandSerializerOptions options)
    {
        TinyhandReader.DeserializationBudget budget = default;
        scoped TinyhandReader reader = new(byteArray);
        reader.ApplySecurity(options.Security, ref budget);
        if (options.Security.RequireCompleteInput)
        {
            TinyhandSerializer.ValidateSingleValue(ref reader);
        }

        var decompressed = default(ContiguousBuffer);
        try
        {
            if (TinyhandSerializer.TryDecompress(ref reader, ref decompressed))
            {
                var r = reader.CreateSubReader(decompressed.WrittenSpan);
                if (options.Security.RequireCompleteInput)
                {
                    TinyhandSerializer.ValidateSingleValue(ref r);
                }

                FromReaderToElement(ref r, out element, options);
                if (options.Security.RequireCompleteInput)
                {
                    TinyhandSerializer.EnsureEnd(ref r);
                }
            }
            else
            {
                FromReaderToElement(ref reader, out element, options);
            }

            if (options.Security.RequireCompleteInput)
            {
                TinyhandSerializer.EnsureEnd(ref reader);
            }
        }
        finally
        {
            decompressed.Dispose();
        }
    }

    /// <summary>
    /// Reads one value from a reader, and converts it to a syntax tree.
    /// </summary>
    /// <param name="reader">The reader at the start of the value.</param>
    /// <param name="element">The syntax tree.</param>
    /// <param name="options">The options. The security limits are used.</param>
    public static void FromReaderToElement(ref TinyhandReader reader, out Element element, TinyhandSerializerOptions options)
    {
        reader.ApplySecurity(options.Security);
        element = FromReaderToElement_Core(ref reader, options);
    }

    private static Element FromReaderToElement_Core(ref TinyhandReader reader, TinyhandSerializerOptions options, bool identifierFlag = false)
    {
        var type = reader.NextMessagePackType;
        switch (type)
        {
            case MessagePackType.Integer:
                if (MessagePackCode.IsSignedInteger(reader.NextCode))
                {
                    return new LongValue(reader.ReadInt64());
                }
                else
                {// A value above long.MaxValue needs ULongValue.
                    var u = reader.ReadUInt64();
                    return u <= long.MaxValue ? new LongValue((long)u) : new ULongValue(u);
                }

            case MessagePackType.Boolean:
                return new BoolValue(reader.ReadBoolean());

            case MessagePackType.Float:
                if (reader.NextCode == MessagePackCode.Float32)
                {
                    return new DoubleValue(reader.ReadSingle());
                }
                else
                {
                    return new DoubleValue(reader.ReadDouble());
                }

            case MessagePackType.String:
                var span = reader.ReadStringSpan();
                var utf8 = span.ToArray();
                if (identifierFlag)
                {
                    if (IsValidIdentifier(utf8))
                    {
                        return new IdentifierValue(false, utf8);
                    }
                    else
                    {
                        return new StringValue(utf8);
                    }
                }
                else
                {
                    return new StringValue(utf8);
                }

            case MessagePackType.Binary:
                return new BinaryValue(reader.ReadBytesToArray());

            case MessagePackType.Array:
                {
                    Group group;
                    int length = reader.ReadArrayHeader();
                    options.Security.IncrementDepth(ref reader);
                    try
                    {
                        reader.ReserveCollectionStorage<Element>(length);
                        group = new Group(length);
                        for (int i = 0; i < length; i++)
                        {
                            group.Add(FromReaderToElement_Core(ref reader, options));
                        }
                    }
                    finally
                    {
                        reader.Depth--;
                    }

                    return group;
                }

            case MessagePackType.Map:
                {
                    Group group;
                    int length = reader.ReadMapHeader();
                    options.Security.IncrementDepth(ref reader);
                    try
                    {
                        reader.ReserveCollectionStorage<KeyValuePair<Element, Element>>(length);
                        group = new Group(length);
                        for (int i = 0; i < length; i++)
                        {
                            var left = FromReaderToElement_Core(ref reader, options, true);
                            var right = FromReaderToElement_Core(ref reader, options);
                            group.Add(new Assignment(left, right));
                        }
                    }
                    finally
                    {
                        reader.Depth--;
                    }

                    return group;
                }

            case MessagePackType.Extension:
                ExtensionHeader extHeader = reader.ReadExtensionFormatHeader();
                if (extHeader.TypeCode == MessagePackExtensionCodes.DateTime)
                {// DateTime
                    var dt = reader.ReadDateTime(extHeader);
                    if (dt.Kind != DateTimeKind.Utc)
                    {// Same as the UTF-8 path: the text is always UTC, so it reads back the same on any machine.
                        dt = dt.ToUniversalTime();
                    }

                    return new StringValue(dt.ToString("o", CultureInfo.InvariantCulture));
                }
                else if (extHeader.TypeCode == MessagePackExtensionCodes.Identifier)
                {// Identifier
                    var identifier = reader.ReadRaw((int)extHeader.Length).ToArray();
                    return IsValidIdentifier(identifier) ? new IdentifierValue(false, identifier) : new StringValue(identifier); // Same as the UTF-8 path.
                }
                else if (extHeader is { TypeCode: MessagePackExtensionCodes.Int128, Length: 16 })
                {// Same as the UTF-8 path.
                    return new StringValue(BinaryPrimitives.ReadInt128BigEndian(reader.ReadRaw(16)).ToString(CultureInfo.InvariantCulture));
                }
                else if (extHeader is { TypeCode: MessagePackExtensionCodes.UInt128, Length: 16 })
                {
                    return new StringValue(BinaryPrimitives.ReadUInt128BigEndian(reader.ReadRaw(16)).ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    var data = reader.ReadRaw((int)extHeader.Length);
                    return new StringValue("[" + extHeader.TypeCode + ",\"" + Convert.ToBase64String(data) + "\"]");
                }

            case MessagePackType.Nil:
                reader.Skip();
                return new NullValue();

            default:
                throw new TinyhandException($"code is invalid. code: {reader.NextCode} format: {MessagePackCode.ToFormatName(reader.NextCode)}");
        }
    }

    #endregion
}
