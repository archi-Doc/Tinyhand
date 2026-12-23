// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Unicode;
using Arc;
using Arc.Collections;

#pragma warning disable SA1202 // Elements should be ordered by access
#pragma warning disable SA1615 // Element return value should be documented

namespace Tinyhand.IO;

/// <summary>
/// Reads Tinyhand values from a contiguous byte span without allocating buffers.
/// </summary>
public ref partial struct TinyhandReader
{
    private ref byte b;
    private int remaining;
    private int length;
    private ref DeserializationBudget budget; // A null reference if the reader is unrestricted.
    private bool validateStringValues;

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandReader"/> struct over a span.
    /// </summary>
    /// <param name="span">The input buffer; it must remain valid while reading.</param>
    public TinyhandReader(ReadOnlySpan<byte> span)
    {
        // Initialize fields directly to avoid whole-struct clearing on the hot read path.
        this.b = ref MemoryMarshal.GetReference(span);
        this.remaining = span.Length;
        this.length = span.Length;
        this.budget = ref Unsafe.NullRef<DeserializationBudget>();
        this.validateStringValues = false;
        this.Depth = 0;
    }

    /// <summary>Initializes a new instance of the <see cref="TinyhandReader"/> struct with size limits.</summary>
    /// <param name="span">The input buffer.</param>
    /// <param name="security">The security policy.</param>
    public TinyhandReader(ReadOnlySpan<byte> span, TinyhandSecurity security)
        : this(span)
    {
        this.ApplySecurity(security);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandReader"/> struct over a writer's buffer.
    /// </summary>
    /// <param name="writer">The writer whose buffer remains valid while reading.</param>
    public TinyhandReader(TinyhandWriter writer)
    {
        // The writer is a copy: committing its pending bytes here would make the caller's writer commit them again.
        var span = writer.PeekWrittenSpan();
        this.b = ref MemoryMarshal.GetReference(span);
        this.remaining = span.Length;
        this.length = span.Length;
        this.budget = ref Unsafe.NullRef<DeserializationBudget>();
        this.validateStringValues = false;
        this.Depth = 0;
    }

    /// <summary>
    /// Gets or sets the present depth of the object graph being deserialized.
    /// </summary>
    public int Depth { get; set; }

    /// <summary>
    /// Gets a value indicating whether the reader position is pointing at a nil value.
    /// </summary>
    /// <exception cref="EndOfStreamException">Thrown if the end of the sequence provided to the constructor is reached before the expected end of the data.</exception>
    public bool IsNil => this.NextCode == MessagePackCode.Nil;

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandReader"/> struct,
    /// with the same settings as this one, but with its own buffer to read from.
    /// </summary>
    /// <param name="span">Span.</param>
    /// <returns>The new reader.</returns>
    public TinyhandReader CreateSubReader(ReadOnlySpan<byte> span) => new TinyhandReader(span)
    {
        Depth = this.Depth,
        budget = ref this.budget,
        validateStringValues = this.validateStringValues,
    };

    /// <summary>
    /// Creates a new <see cref="TinyhandReader"/> at this reader's current position.
    /// </summary>
    /// <returns>A new <see cref="TinyhandReader"/>.</returns>
    public TinyhandReader Fork() => this;

    /// <summary>
    /// Gets the next message pack type to be read.
    /// </summary>
    public MessagePackType NextMessagePackType => MessagePackCode.ToMessagePackType(this.NextCode);

    /// <summary>
    /// Gets the type of the next MessagePack block.
    /// </summary>
    /// <exception cref="EndOfStreamException">Thrown if the end of the sequence provided to the constructor is reached before the expected end of the data.</exception>
    /// <remarks>
    /// See <see cref="MessagePackCode"/> for valid message pack codes and ranges.
    /// </remarks>
    public byte NextCode
    {
        get
        {
            ThrowInsufficientBufferUnless(this.remaining > 0);
            return this.b;
        }
    }

    /// <summary>
    /// Gets the number of bytes remaining.
    /// </summary>
    public int Remaining => this.remaining;

    /// <summary>
    /// Gets the number of bytes consumed by the reader.
    /// </summary>
    public int Consumed => this.length - this.remaining;

    /// <summary>
    /// Gets a value indicating whether the reader is at the end of the sequence.
    /// </summary>
    public bool End => this.remaining == 0;

    internal bool ValidateStringValues => this.validateStringValues;

    /// <summary>
    /// Tries to advance without reading bytes.
    /// </summary>
    /// <param name="count">The nonnegative byte count.</param>
    /// <returns>Whether the reader advanced; failure leaves its position unchanged.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryAdvance(int count)
    {
        // The unsigned comparison also rejects a negative count (e.g. a corrupted length read from the data).
        if ((uint)count <= (uint)this.remaining)
        {
            this.remaining -= count;
            this.b = ref Unsafe.Add(ref this.b, count);
            return true;
        }
        else
        {
            return false;
        }
    }

    /// <summary>
    /// Advances by the specified number of bytes.
    /// </summary>
    /// <param name="count">The nonnegative byte count within the remaining input.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(int count)
    {
        ThrowInsufficientBufferUnless((uint)count <= (uint)this.remaining);
        this.remaining -= count;
        this.b = ref Unsafe.Add(ref this.b, count);
    }

    /// <summary>
    /// Moves backward within the consumed input.
    /// </summary>
    /// <param name="count">The nonnegative number of bytes to rewind.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Rewind(int count)
    {
        ThrowInsufficientBufferUnless((uint)count <= (uint)this.Consumed);
        this.remaining += count;
        this.b = ref Unsafe.Subtract(ref this.b, count);
    }

    /// <summary>
    /// Advances the reader to the next MessagePack primitive to be read.
    /// </summary>
    /// <remarks>
    /// The entire primitive is skipped, including content of maps or arrays, or any other type with payloads.
    /// To get the raw MessagePack sequence that was skipped, use <see cref="ReadRaw()"/> instead.
    /// </remarks>
    public void Skip() => ThrowInsufficientBufferUnless(this.TrySkip());

    /// <summary>
    /// Advances the reader to the next MessagePack primitive to be read.
    /// </summary>
    /// <returns><c>true</c> if the entire structure beginning at the current position is found in the span; <c>false</c> otherwise.</returns>
    /// <remarks>
    /// The entire primitive is skipped, including content of maps or arrays, or any other type with payloads.
    /// To get the raw MessagePack sequence that was skipped, use <see cref="ReadRaw()"/> instead.
    /// WARNING: when false is returned, the position of the reader is undefined.
    /// </remarks>
    public bool TrySkip()
    {
        // Flatten nested containers into a count of pending values. No recursion or stack buffer is needed.
        long pending = 1;
        while (pending > 0)
        {
            if (pending > this.remaining)
            {
                return false;
            }

            pending--;
            var code = this.b;
            if (unchecked((sbyte)code) >= MessagePackRange.MinFixNegativeInt)
            {
                this.Advance(1);
                continue;
            }

            if ((code & 0xf0) == MessagePackCode.MinFixArray)
            {
                this.Advance(1);
                this.ReserveCollection(code & 0x0f, false);
                pending += code & 0x0f;
                continue;
            }

            if ((code & 0xf0) == MessagePackCode.MinFixMap)
            {
                this.Advance(1);
                this.ReserveCollection(code & 0x0f, true);
                pending += (code & 0x0f) * 2;
                continue;
            }

            if ((code & 0xe0) == MessagePackCode.MinFixStr)
            {
                this.Advance(1);
                this.ReservePayload(code & 0x1f, true);
                if (!this.TrySkipPayload(code & 0x1f, true))
                {
                    return false;
                }

                continue;
            }

            bool success;
            switch (code)
            {
                case MessagePackCode.Nil:
                case MessagePackCode.True:
                case MessagePackCode.False:
                    success = this.TryAdvance(1);
                    break;
                case MessagePackCode.Int8:
                case MessagePackCode.UInt8:
                    success = this.TryAdvance(2);
                    break;
                case MessagePackCode.Int16:
                case MessagePackCode.UInt16:
                    success = this.TryAdvance(3);
                    break;
                case MessagePackCode.Int32:
                case MessagePackCode.UInt32:
                case MessagePackCode.Float32:
                    success = this.TryAdvance(5);
                    break;
                case MessagePackCode.Int64:
                case MessagePackCode.UInt64:
                case MessagePackCode.Float64:
                    success = this.TryAdvance(9);
                    break;
                case MessagePackCode.Map16:
                case MessagePackCode.Map32:
                    success = this.TryReadMapHeader(out int pairs);
                    pending += (long)pairs * 2;
                    break;
                case MessagePackCode.Array16:
                case MessagePackCode.Array32:
                    success = this.TryReadArrayHeader(out int items);
                    pending += items;
                    break;
                case MessagePackCode.Str8:
                case MessagePackCode.Str16:
                case MessagePackCode.Str32:
                    success = this.TryGetStringLengthInBytes(out int length) && this.TrySkipPayload(length, true);
                    break;
                case MessagePackCode.Bin8:
                case MessagePackCode.Bin16:
                case MessagePackCode.Bin32:
                    success = this.TryReadBinHeader(out length) && this.TryAdvance(length);
                    break;
                case MessagePackCode.FixExt1:
                case MessagePackCode.FixExt2:
                case MessagePackCode.FixExt4:
                case MessagePackCode.FixExt8:
                case MessagePackCode.FixExt16:
                case MessagePackCode.Ext8:
                case MessagePackCode.Ext16:
                case MessagePackCode.Ext32:
                    success = this.TryReadExtensionFormatHeader(out var header) &&
                        header.Length <= int.MaxValue && this.TrySkipPayload((int)header.Length, header.TypeCode == MessagePackExtensionCodes.Identifier);
                    break;
                default:
                    throw ThrowInvalidCode(code, MessagePackType.Unknown);
            }

            if (!success)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Reads a <see cref="MessagePackCode.Nil"/> value.
    /// </summary>
    /// <returns>A nil value.</returns>
    public Nil ReadNil()
    {
        ThrowInsufficientBufferUnless(this.TryRead(out byte code));

        return code == MessagePackCode.Nil
            ? Nil.Default
            : throw ThrowInvalidCode(code, MessagePackType.Nil);
    }

    /// <summary>
    /// Reads nil if it is the next token.
    /// </summary>
    /// <returns><c>true</c> if the next token was nil; <c>false</c> otherwise.</returns>
    /// <exception cref="EndOfStreamException">Thrown if the end of the sequence provided to the constructor is reached before the expected end of the data.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadNil()
    {
        if (this.NextCode == MessagePackCode.Nil)
        {
            this.Advance(1);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Reads a sequence of bytes without any decoding.
    /// </summary>
    /// <param name="length">The number of bytes to read.</param>
    /// <returns>The sequence of bytes read.</returns>
    public ReadOnlySpan<byte> ReadRaw(int length)
    {
        if ((uint)length > (uint)this.remaining)
        {
            throw ThrowNotEnoughBytesException();
        }

        var span = MemoryMarshal.CreateReadOnlySpan(ref this.b, length);
        this.Advance(length);
        return span;
    }

    /// <summary>
    /// Reads the next MessagePack primitive.
    /// </summary>
    /// <returns>The raw MessagePack sequence.</returns>
    /// <remarks>
    /// The entire primitive is read, including content of maps or arrays, or any other type with payloads.
    /// </remarks>
    public ReadOnlySpan<byte> ReadRaw()
    {
        ref byte b = ref this.b;
        var r = this.remaining;
        this.Skip();
        return MemoryMarshal.CreateReadOnlySpan(ref b, r - this.remaining);
    }

    /// <summary>
    /// Read an array header from
    /// <see cref="MessagePackCode.Array16"/>,
    /// <see cref="MessagePackCode.Array32"/>, or
    /// some built-in code between <see cref="MessagePackCode.MinFixArray"/> and <see cref="MessagePackCode.MaxFixArray"/>.
    /// </summary>
    /// <exception cref="EndOfStreamException">
    /// Thrown if the header cannot be read in the bytes left in the span
    /// or if it is clear that there are insufficient bytes remaining after the header to include all the elements the header claims to be there.
    /// </exception>
    /// <exception cref="TinyhandException">Thrown if a code other than an array header is encountered.</exception>
    public int ReadArrayHeader()
    {
        ThrowInsufficientBufferUnless(this.TryReadArrayHeader(out int count));

        // Protect against corrupted or mischievious data that may lead to allocating way too much memory.
        // We allow for each primitive to be the minimal 1 byte in size.
        // Formatters that know each element is larger can optionally add a stronger check.
        ThrowInsufficientBufferUnless((uint)count <= (uint)this.Remaining);

        return count;
    }

    /// <summary>
    /// Reads an array header from
    /// <see cref="MessagePackCode.Array16"/>,
    /// <see cref="MessagePackCode.Array32"/>, or
    /// some built-in code between <see cref="MessagePackCode.MinFixArray"/> and <see cref="MessagePackCode.MaxFixArray"/>
    /// if there is sufficient buffer to read it.
    /// </summary>
    /// <param name="count">Receives the number of elements in the array if the entire array header could be read.</param>
    /// <returns><c>true</c> if there was sufficient buffer and an array header was found; <c>false</c> if the buffer incompletely describes an array header.</returns>
    /// <exception cref="TinyhandException">Thrown if a code other than an array header is encountered.</exception>
    /// <remarks>
    /// When this method returns <c>false</c> the position of the reader is left in an undefined position.
    /// The caller is expected to recreate the reader (presumably with a longer sequence to read from) before continuing.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadArrayHeader(out int count)
    {
        if (!this.TryReadArrayHeaderCore(out count))
        {
            return false;
        }

        this.ReserveCollection(count, false);
        return true;
    }

    /// <summary>
    /// Read a map header from
    /// <see cref="MessagePackCode.Map16"/>,
    /// <see cref="MessagePackCode.Map32"/>, or
    /// some built-in code between <see cref="MessagePackCode.MinFixMap"/> and <see cref="MessagePackCode.MaxFixMap"/>.
    /// </summary>
    /// <returns>The number of key=value pairs in the map.</returns>
    /// <exception cref="EndOfStreamException">
    /// Thrown if the header cannot be read in the bytes left in the span
    /// or if it is clear that there are insufficient bytes remaining after the header to include all the elements the header claims to be there.
    /// </exception>
    /// <exception cref="TinyhandException">Thrown if a code other than a map header is encountered.</exception>
    public int ReadMapHeader()
    {
        ThrowInsufficientBufferUnless(this.TryReadMapHeader(out int count));

        // Protect against corrupted or mischievious data that may lead to allocating way too much memory.
        // We allow for each primitive to be the minimal 1 byte in size, and we have a key=value map, so that's 2 bytes.
        // Formatters that know each element is larger can optionally add a stronger check.
        ThrowInsufficientBufferUnless((uint)count <= (uint)this.remaining / 2);

        return count;
    }

    /// <summary>
    /// Read a map header from
    /// <see cref="MessagePackCode.Map16"/>,
    /// <see cref="MessagePackCode.Map32"/>, or
    /// some built-in code between <see cref="MessagePackCode.MinFixMap"/> and <see cref="MessagePackCode.MaxFixMap"/>.
    /// </summary>
    /// <returns>The number of key=value pairs in the map.</returns>
    /// <exception cref="EndOfStreamException">
    /// Thrown if the header cannot be read in the bytes left in the span
    /// or if it is clear that there are insufficient bytes remaining after the header to include all the elements the header claims to be there.
    /// </exception>
    /// <exception cref="TinyhandException">Thrown if a code other than a map header is encountered.</exception>
    /// <remarks>Returns 0 if the next code is an empty array.</remarks>
    public int ReadMapHeaderOrEmptyArray()
    {
        ThrowInsufficientBufferUnless(this.TryReadMapHeaderOrEmptyArray(out int count));

        // Protect against corrupted or mischievious data that may lead to allocating way too much memory.
        // We allow for each primitive to be the minimal 1 byte in size, and we have a key=value map, so that's 2 bytes.
        // Formatters that know each element is larger can optionally add a stronger check.
        ThrowInsufficientBufferUnless((uint)count <= (uint)this.remaining / 2);

        return count;
    }

    /// <summary>
    /// Reads a map header from
    /// <see cref="MessagePackCode.Map16"/>,
    /// <see cref="MessagePackCode.Map32"/>, or
    /// some built-in code between <see cref="MessagePackCode.MinFixMap"/> and <see cref="MessagePackCode.MaxFixMap"/>
    /// if there is sufficient buffer to read it.
    /// </summary>
    /// <param name="count">Receives the number of key=value pairs in the map if the entire map header can be read.</param>
    /// <returns><c>true</c> if there was sufficient buffer and a map header was found; <c>false</c> if the buffer incompletely describes a map header.</returns>
    /// <exception cref="TinyhandException">Thrown if a code other than a map header is encountered.</exception>
    /// <remarks>
    /// When this method returns <c>false</c> the position of the reader is left in an undefined position.
    /// The caller is expected to recreate the reader (presumably with a longer sequence to read from) before continuing.
    /// </remarks>
    public bool TryReadMapHeader(out int count)
    {
        if (!this.TryReadMapHeaderCore(out count))
        {
            return false;
        }

        this.ReserveCollection(count, true);
        return true;
    }

    /// <summary>
    /// Reads a map header from
    /// <see cref="MessagePackCode.Map16"/>,
    /// <see cref="MessagePackCode.Map32"/>, or
    /// some built-in code between <see cref="MessagePackCode.MinFixMap"/> and <see cref="MessagePackCode.MaxFixMap"/>
    /// if there is sufficient buffer to read it. This method can read an array with zero element.
    /// </summary>
    /// <param name="count">Receives the number of key=value pairs in the map if the entire map header can be read.</param>
    /// <returns><c>true</c> if there was sufficient buffer and a map header was found; <c>false</c> if the buffer incompletely describes a map header.</returns>
    /// <exception cref="TinyhandException">Thrown if a code other than a map header is encountered.</exception>
    /// <remarks>
    /// When this method returns <c>false</c> the position of the reader is left in an undefined position.
    /// The caller is expected to recreate the reader (presumably with a longer sequence to read from) before continuing.
    /// </remarks>
    public bool TryReadMapHeaderOrEmptyArray(out int count)
    {
        if (!this.TryReadMapHeaderOrEmptyArrayCore(out count))
        {
            return false;
        }

        this.ReserveCollection(count, true);
        return true;
    }

    /// <summary>
    /// Reads a boolean value from either a <see cref="MessagePackCode.False"/> or <see cref="MessagePackCode.True"/>.
    /// </summary>
    /// <returns>The value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ReadBoolean()
    {
        var code = this.ReadUnsafe<byte>();
        if ((uint)(code - MessagePackCode.False) > 1)
        {
            throw ThrowInvalidCode(code, MessagePackType.Boolean);
        }

        return code == MessagePackCode.True;
    }

    /// <summary>
    /// Reads a <see cref="char"/> from any of:
    /// <see cref="MessagePackCode.UInt8"/>,
    /// <see cref="MessagePackCode.UInt16"/>,
    /// or anything between <see cref="MessagePackCode.MinFixInt"/> and <see cref="MessagePackCode.MaxFixInt"/>.
    /// </summary>
    /// <returns>A character.</returns>
    public char ReadChar() => (char)this.ReadUInt16();

    /// <summary>
    /// Reads an <see cref="float"/> value from any value encoded with:
    /// <see cref="MessagePackCode.Float32"/>,
    /// <see cref="MessagePackCode.Int8"/>,
    /// <see cref="MessagePackCode.Int16"/>,
    /// <see cref="MessagePackCode.Int32"/>,
    /// <see cref="MessagePackCode.Int64"/>,
    /// <see cref="MessagePackCode.UInt8"/>,
    /// <see cref="MessagePackCode.UInt16"/>,
    /// <see cref="MessagePackCode.UInt32"/>,
    /// <see cref="MessagePackCode.UInt64"/>,
    /// or some value between <see cref="MessagePackCode.MinNegativeFixInt"/> and <see cref="MessagePackCode.MaxNegativeFixInt"/>,
    /// or some value between <see cref="MessagePackCode.MinFixInt"/> and <see cref="MessagePackCode.MaxFixInt"/>.
    /// </summary>
    /// <returns>The value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float ReadSingle()
    {
        if (this.remaining >= 5 && this.b == MessagePackCode.Float32)
        {
            var bits = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref this.b, 1));
            this.remaining -= 5;
            this.b = ref Unsafe.Add(ref this.b, 5);
            return BitConverter.UInt32BitsToSingle(BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(bits) : bits);
        }

        return this.ReadSingleSlow();
    }

    private unsafe float ReadSingleSlow()
    {
        ThrowInsufficientBufferUnless(this.TryRead(out byte code));

        switch (code)
        {
            case MessagePackCode.Float32:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out float floatValue));
                return floatValue;
            case MessagePackCode.Float64:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out double doubleValue));
                return (float)doubleValue;
            case MessagePackCode.Int8:
                ThrowInsufficientBufferUnless(this.TryRead(out sbyte sbyteValue));
                return sbyteValue;
            case MessagePackCode.Int16:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out short shortValue));
                return shortValue;
            case MessagePackCode.Int32:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out int intValue));
                return intValue;
            case MessagePackCode.Int64:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out long longValue));
                return longValue;
            case MessagePackCode.UInt8:
                ThrowInsufficientBufferUnless(this.TryRead(out byte byteValue));
                return byteValue;
            case MessagePackCode.UInt16:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out ushort ushortValue));
                return ushortValue;
            case MessagePackCode.UInt32:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out uint uintValue));
                return uintValue;
            case MessagePackCode.UInt64:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out ulong ulongValue));
                return ulongValue;
            default:
                if (code >= MessagePackCode.MinNegativeFixInt && code <= MessagePackCode.MaxNegativeFixInt)
                {
                    return unchecked((sbyte)code);
                }
                else if (code >= MessagePackCode.MinFixInt && code <= MessagePackCode.MaxFixInt)
                {
                    return code;
                }

                throw ThrowInvalidCode(code, MessagePackType.Float);
        }
    }

    /// <summary>
    /// Reads an <see cref="double"/> value from any value encoded with:
    /// <see cref="MessagePackCode.Float64"/>,
    /// <see cref="MessagePackCode.Float32"/>,
    /// <see cref="MessagePackCode.Int8"/>,
    /// <see cref="MessagePackCode.Int16"/>,
    /// <see cref="MessagePackCode.Int32"/>,
    /// <see cref="MessagePackCode.Int64"/>,
    /// <see cref="MessagePackCode.UInt8"/>,
    /// <see cref="MessagePackCode.UInt16"/>,
    /// <see cref="MessagePackCode.UInt32"/>,
    /// <see cref="MessagePackCode.UInt64"/>,
    /// or some value between <see cref="MessagePackCode.MinNegativeFixInt"/> and <see cref="MessagePackCode.MaxNegativeFixInt"/>,
    /// or some value between <see cref="MessagePackCode.MinFixInt"/> and <see cref="MessagePackCode.MaxFixInt"/>.
    /// </summary>
    /// <returns>The value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double ReadDouble()
    {
        if (this.remaining >= 9 && this.b == MessagePackCode.Float64)
        {
            var bits = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref this.b, 1));
            this.remaining -= 9;
            this.b = ref Unsafe.Add(ref this.b, 9);
            return BitConverter.UInt64BitsToDouble(BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(bits) : bits);
        }

        return this.ReadDoubleSlow();
    }

    private unsafe double ReadDoubleSlow()
    {
        ThrowInsufficientBufferUnless(this.TryRead(out byte code));

        switch (code)
        {
            case MessagePackCode.Float64:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out double doubleValue));
                return doubleValue;
            case MessagePackCode.Float32:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out float floatValue));
                return floatValue;
            case MessagePackCode.Int8:
                ThrowInsufficientBufferUnless(this.TryRead(out byte byteValue));
                return unchecked((sbyte)byteValue);
            case MessagePackCode.Int16:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out short shortValue));
                return shortValue;
            case MessagePackCode.Int32:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out int intValue));
                return intValue;
            case MessagePackCode.Int64:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out long longValue));
                return longValue;
            case MessagePackCode.UInt8:
                ThrowInsufficientBufferUnless(this.TryRead(out byteValue));
                return byteValue;
            case MessagePackCode.UInt16:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out shortValue));
                return unchecked((ushort)shortValue);
            case MessagePackCode.UInt32:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out intValue));
                return unchecked((uint)intValue);
            case MessagePackCode.UInt64:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out longValue));
                return unchecked((ulong)longValue);
            default:
                if (code >= MessagePackCode.MinNegativeFixInt && code <= MessagePackCode.MaxNegativeFixInt)
                {
                    return unchecked((sbyte)code);
                }
                else if (code >= MessagePackCode.MinFixInt && code <= MessagePackCode.MaxFixInt)
                {
                    return code;
                }

                /*this.Rewind(1);
                var span = this.ReadStringSpan();
                if (span.Length == 3)
                {// 3: NaN
                    if ((span[0] == (byte)'N' || span[0] == (byte)'n') && span[1] == (byte)'a' && span[2] == (byte)'N')
                    {
                        return double.NaN;
                    }
                }
                else if (span.Length == 8)
                {// 8: Infinity
                    if ((span[0] == (byte)'I' || span[0] == (byte)'i') && span[1] == (byte)'n' && span[2] == (byte)'f' && span[3] == (byte)'i' &&
                        span[4] == (byte)'n' && span[5] == (byte)'i' && span[6] == (byte)'t' && span[7] == (byte)'y')
                    {
                        return double.PositiveInfinity;
                    }
                }
                else if (span.Length == 9)
                {// 9: +Infinity, -Infinity
                    if (span[0] == (byte)'+' && (span[1] == (byte)'I' || span[1] == (byte)'i') && span[2] == (byte)'n' && span[3] == (byte)'f' &&
                        span[4] == (byte)'i' && span[5] == (byte)'n' && span[6] == (byte)'i' && span[7] == (byte)'t' && span[8] == (byte)'y')
                    {
                        return double.PositiveInfinity;
                    }
                    else if (span[0] == (byte)'-' && (span[1] == (byte)'I' || span[1] == (byte)'i') && span[2] == (byte)'n' && span[3] == (byte)'f' &&
                        span[4] == (byte)'i' && span[5] == (byte)'n' && span[6] == (byte)'i' && span[7] == (byte)'t' && span[8] == (byte)'y')
                    {
                        return double.NegativeInfinity;
                    }
                }*/

                throw ThrowInvalidCode(code, MessagePackType.Float);
        }
    }

    /// <summary>
    /// Reads a Tinyhand DateTime extension or parses an invariant date-time string as UTC.
    /// </summary>
    /// <returns>The value.</returns>
    public DateTime ReadDateTime()
    {
        if (this.remaining >= 10 && this.b == MessagePackCode.FixExt8 && Unsafe.Add(ref this.b, 1) == MessagePackExtensionCodes.DateTime)
        {
            this.ReservePayload(sizeof(long), false);
            var bits = Unsafe.ReadUnaligned<long>(ref Unsafe.Add(ref this.b, 2));
            this.remaining -= 10;
            this.b = ref Unsafe.Add(ref this.b, 10);
            return DateTime.FromBinary(BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(bits) : bits);
        }

        if (this.NextMessagePackType == MessagePackType.String)
        {// A string without an offset is UTC, so the result does not depend on the local time zone.
            return DateTime.Parse(this.ReadString() ?? string.Empty, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        }

        return this.ReadDateTime(this.ReadExtensionFormatHeader());
    }

    /// <summary>
    /// Reads an eight-byte DateTime binary value after validating its extension header.
    /// </summary>
    /// <param name="header">The extension header that was already read.</param>
    /// <returns>The value.</returns>
    public DateTime ReadDateTime(ExtensionHeader header)
    {
        if (header.TypeCode != MessagePackExtensionCodes.DateTime)
        {
            throw new TinyhandException(string.Format("Extension TypeCode is invalid. typeCode: {0}", header.TypeCode));
        }

        if (header.Length == 8)
        {
            ThrowInsufficientBufferUnless(this.TryReadBigEndian(out long longValue));
            // return Unsafe.As<long, DateTime>(ref longValue);
            return DateTime.FromBinary(longValue);
        }
        else
        {
            throw new TinyhandException($"The length of the extended header is defined as 8 bytes, but it was {header.Length} bytes.");
        }
    }

    /*public DateTime ReadDateTime(ExtensionHeader header)
    {
        if (header.TypeCode != ReservedMessagePackExtensionTypeCode.DateTime)
        {
            throw new TinyhandException(string.Format("Extension TypeCode is invalid. typeCode: {0}", header.TypeCode));
        }

        switch (header.Length)
        {
            case 4:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out int intValue));
                return DateTimeConstants.UnixEpoch.AddSeconds(unchecked((uint)intValue));
            case 8:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out long longValue));
                ulong ulongValue = unchecked((ulong)longValue);
                long nanoseconds = (long)(ulongValue >> 34);
                ulong seconds = ulongValue & 0x00000003ffffffffL;
                return DateTimeConstants.UnixEpoch.AddSeconds(seconds).AddTicks(nanoseconds / DateTimeConstants.NanosecondsPerTick);
            case 12:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out intValue));
                nanoseconds = unchecked((uint)intValue);
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out longValue));
                return DateTimeConstants.UnixEpoch.AddSeconds(longValue).AddTicks(nanoseconds / DateTimeConstants.NanosecondsPerTick);
            default:
                throw new TinyhandException($"Length of extension was {header.Length}. Either 4 or 8 were expected.");
        }
    }*/

    /// <summary>
    /// Reads a span of bytes, whose length is determined by a header of one of these types:
    /// <see cref="MessagePackCode.Bin8"/>,
    /// <see cref="MessagePackCode.Bin16"/>,
    /// <see cref="MessagePackCode.Bin32"/>,
    /// or to support OldSpec compatibility:
    /// <see cref="MessagePackCode.Str16"/>,
    /// <see cref="MessagePackCode.Str32"/>,
    /// or something between <see cref="MessagePackCode.MinFixStr"/> and <see cref="MessagePackCode.MaxFixStr"/>.
    /// </summary>
    /// <param name="span">The payload span, which borrows the input buffer.</param>
    /// <returns>False for nil; true for binary or compatible string data. Invalid or truncated input throws.</returns>
    public bool TryReadBytes(out ReadOnlySpan<byte> span)
    {
        if (this.TryReadNil())
        {
            span = default;
            return false;
        }

        var length = this.ReadBinHeader();
        ThrowInsufficientBufferUnless((uint)length <= (uint)this.remaining);
        span = this.ReadRaw(length);
        return true;
    }

    /// <summary>
    /// Reads binary data into an array.
    /// </summary>
    /// <returns>The bytes, or an empty array for nil.</returns>
    public byte[] ReadBytesToArray()
    {
        if (this.TryReadNil())
        {
            return Array.Empty<byte>();
        }

        var length = this.ReadBinHeader();
        ThrowInsufficientBufferUnless((uint)length <= (uint)this.remaining);
        var span = this.ReadRaw(length);
        return span.ToArray();
    }

    /// <summary>
    /// Reads binary data into a nullable array.
    /// </summary>
    /// <returns>The bytes, or null for nil.</returns>
    public byte[]? ReadBytesToNullableArray()
    {
        if (this.TryReadNil())
        {
            return null;
        }

        var length = this.ReadBinHeader();
        ThrowInsufficientBufferUnless((uint)length <= (uint)this.remaining);
        var span = this.ReadRaw(length);
        return span.ToArray();
    }

    /// <summary>
    /// Reads binary data into pooled memory of the exact payload length.
    /// </summary>
    /// <returns>The rented memory, which the caller must return, or empty memory for nil or empty data.</returns>
    public BytePool.RentedMemory ReadBytesToRentMemory()
    {
        if (this.TryReadNil())
        {
            return default;
        }

        var length = this.ReadBinHeader();
        ThrowInsufficientBufferUnless((uint)length <= (uint)this.remaining);
        var span = this.ReadRaw(length);

        if (length == 0)
        {
            return default;
        }

        var rentMemory = BytePool.Default.Rent(length).AsMemory(0, length);
        span.CopyTo(rentMemory.Span);
        return rentMemory;
    }

    /// <summary>
    /// Reads a string of bytes, whose length is determined by a header of one of these types:
    /// <see cref="MessagePackCode.Str8"/>,
    /// <see cref="MessagePackCode.Str16"/>,
    /// <see cref="MessagePackCode.Str32"/>,
    /// or a code between <see cref="MessagePackCode.MinFixStr"/> and <see cref="MessagePackCode.MaxFixStr"/>.
    /// </summary>
    /// <param name="span">Receives the span to the string.</param>
    /// <returns>
    /// True if string bytes were read; false for nil, which is not consumed.
    /// Truncated input throws an exception.
    /// </returns>
    public bool TryReadStringSpan(out ReadOnlySpan<byte> span)
    {
        if (this.IsNil)
        {
            span = default;
            return false;
        }

        int length = this.GetStringLengthInBytes();
        ThrowInsufficientBufferUnless((uint)length <= (uint)this.remaining);

        span = this.ReadRaw(length);
        this.ValidateStringPayload(span);
        return true;
    }

    /// <summary>
    /// Reads a string, whose length is determined by a header of one of these types:
    /// <see cref="MessagePackCode.Str8"/>,
    /// <see cref="MessagePackCode.Str16"/>,
    /// <see cref="MessagePackCode.Str32"/>,
    /// or a code between <see cref="MessagePackCode.MinFixStr"/> and <see cref="MessagePackCode.MaxFixStr"/>.
    /// </summary>
    /// <returns>A string, or <c>null</c> if the current msgpack token is <see cref="MessagePackCode.Nil"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public unsafe string? ReadString()
    {
        if (this.TryReadNil())
        {
            return null;
        }
        else if (this.NextCode == MessagePackCode.Ext32)
        {
            return this.ReadIdentifierUtf16();
        }

        var byteLength = this.GetStringLengthInBytes();
        var span = this.ReadRaw(byteLength);
        this.ValidateStringPayload(span);
        var value = Encoding.UTF8.GetString(span);
        return value;
    }

    /// <summary>
    /// Reads a string or identifier if its format code is present.
    /// </summary>
    /// <returns>The decoded string, or null without advancing for other codes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public unsafe string? ReadStringIfPresent()
    {
        var code = this.NextCode;
        if (code == MessagePackCode.Ext32 ||
            ((code & 0xe0) == MessagePackCode.MinFixStr) ||
            code == MessagePackCode.Str8 ||
            code == MessagePackCode.Str16 ||
            code == MessagePackCode.Str32)
        {
            return this.ReadString();
        }

        return default;
    }

    /// <summary>
    /// Reads an extension format header, based on one of these codes:
    /// <see cref="MessagePackCode.FixExt1"/>,
    /// <see cref="MessagePackCode.FixExt2"/>,
    /// <see cref="MessagePackCode.FixExt4"/>,
    /// <see cref="MessagePackCode.FixExt8"/>,
    /// <see cref="MessagePackCode.FixExt16"/>,
    /// <see cref="MessagePackCode.Ext8"/>,
    /// <see cref="MessagePackCode.Ext16"/>, or
    /// <see cref="MessagePackCode.Ext32"/>.
    /// </summary>
    /// <returns>The extension header.</returns>
    /// <exception cref="TinyhandException">Thrown if a code other than an extension format header is encountered.</exception>
    public ExtensionHeader ReadExtensionFormatHeader()
    {
        ThrowInsufficientBufferUnless(this.TryReadExtensionFormatHeader(out ExtensionHeader header));

        // Protect against corrupted or mischievious data that may lead to allocating way too much memory.
        ThrowInsufficientBufferUnless(this.remaining >= header.Length);

        if (header.TypeCode == MessagePackExtensionCodes.Identifier)
        {
            this.ValidateStringPayload(MemoryMarshal.CreateReadOnlySpan(ref this.b, (int)header.Length));
        }

        return header;
    }

    /// <summary>
    /// Reads an extension format header, based on one of these codes:
    /// <see cref="MessagePackCode.FixExt1"/>,
    /// <see cref="MessagePackCode.FixExt2"/>,
    /// <see cref="MessagePackCode.FixExt4"/>,
    /// <see cref="MessagePackCode.FixExt8"/>,
    /// <see cref="MessagePackCode.FixExt16"/>,
    /// <see cref="MessagePackCode.Ext8"/>,
    /// <see cref="MessagePackCode.Ext16"/>, or
    /// <see cref="MessagePackCode.Ext32"/>
    /// if there is sufficient buffer to read it.
    /// </summary>
    /// <param name="extensionHeader">Receives the extension header if the remaining bytes in the span fully describe the header.</param>
    /// <returns>Whether the complete header was read.</returns>
    /// <exception cref="TinyhandException">Thrown if a code other than an extension format header is encountered.</exception>
    /// <remarks>
    /// When this method returns <c>false</c> the position of the reader is left in an undefined position.
    /// The caller is expected to recreate the reader (presumably with a longer sequence to read from) before continuing.
    /// </remarks>
    public bool TryReadExtensionFormatHeader(out ExtensionHeader extensionHeader)
    {
        extensionHeader = default;
        if (!this.TryRead(out byte code))
        {
            return false;
        }

        uint length;
        switch (code)
        {
            case MessagePackCode.FixExt1:
                length = 1;
                break;
            case MessagePackCode.FixExt2:
                length = 2;
                break;
            case MessagePackCode.FixExt4:
                length = 4;
                break;
            case MessagePackCode.FixExt8:
                length = 8;
                break;
            case MessagePackCode.FixExt16:
                length = 16;
                break;
            case MessagePackCode.Ext8:
                if (!this.TryRead(out byte byteLength))
                {
                    return false;
                }

                length = byteLength;
                break;
            case MessagePackCode.Ext16:
                if (!this.TryReadBigEndian(out short shortLength))
                {
                    return false;
                }

                length = unchecked((ushort)shortLength);
                break;
            case MessagePackCode.Ext32:
                if (!this.TryReadBigEndian(out int intLength))
                {
                    return false;
                }

                length = unchecked((uint)intLength);
                break;
            default:
                throw ThrowInvalidCode(code, MessagePackType.Extension);
        }

        if (!this.TryRead(out byte typeCode))
        {
            return false;
        }

        extensionHeader = new ExtensionHeader(typeCode, length);
        this.ReservePayload(length, typeCode == MessagePackExtensionCodes.Identifier);
        return true;
    }

    /// <summary>
    /// Reads UTF-8 string bytes without allocating.
    /// </summary>
    /// <returns>The payload, or an empty span for nil.</returns>
    /// <remarks>Nil is consumed like any other string, so a caller that skips the value of an empty or nil map key stays aligned.</remarks>
    public ReadOnlySpan<byte> ReadStringSpan()
    {
        if (this.TryReadNil())
        {
            return default;
        }

        int length = this.GetStringLengthInBytes();
        ThrowInsufficientBufferUnless((uint)length <= (uint)this.remaining);
        var span = this.ReadRaw(length);
        this.ValidateStringPayload(span);
        return span;
    }

    /// <summary>
    /// Reads UTF-8 identifier or string bytes without allocating.
    /// </summary>
    /// <returns>The payload; nil returns an empty span without advancing.</returns>
    public ReadOnlySpan<byte> ReadIdentifierUtf8()
    {
        if (this.NextCode == MessagePackCode.Ext32)
        {// code[1], length[4], extcode[1], utf8
            this.Advance(1);
            ThrowInsufficientBufferUnless(this.TryReadBigEndian(out int length));
            ThrowInsufficientBufferUnless(this.TryRead(out byte code));
            if (code != MessagePackExtensionCodes.Identifier)
            {
                throw ThrowInvalidCode(code, MessagePackType.Extension);
            }

            this.ReservePayload(length, true);
            var span = this.ReadRaw(length);
            this.ValidateStringPayload(span);
            return span;
        }

        this.TryReadStringSpan(out var result);
        return result;
    }

    /// <summary>
    /// Reads an identifier or string as UTF-16.
    /// </summary>
    /// <returns>The decoded value, or null for nil.</returns>
    public string? ReadIdentifierUtf16()
    {
        if (this.NextCode == MessagePackCode.Ext32)
        {// code[1], length[4], extcode[1], utf8
            this.Advance(1);
            ThrowInsufficientBufferUnless(this.TryReadBigEndian(out int length));
            ThrowInsufficientBufferUnless(this.TryRead(out byte code));
            if (code != MessagePackExtensionCodes.Identifier)
            {
                throw ThrowInvalidCode(code, MessagePackType.Extension);
            }

            this.ReservePayload(length, true);
            var span = this.ReadRaw(length);
            this.ValidateStringPayload(span);
            return Encoding.UTF8.GetString(span);
        }

        return this.ReadString();
    }

    /// <summary>
    /// Decodes and parses a string using temporary character storage.
    /// </summary>
    /// <typeparam name="T">The string-convertible type.</typeparam>
    /// <param name="instance">Receives the parsed value; nil leaves the instance unchanged.</param>
    [SkipLocalsInit]
    public void ReadStringConvertible<T>(ref T? instance)
        where T : IStringConvertible<T>
    {
        if (this.TryReadNil())
        {
            return;
        }

        var utf8 = this.ReadIdentifierUtf8();
        char[]? rented = null;
        // Each UTF-8 byte produces at most one UTF-16 code unit, including replacement fallback.
        Span<char> buffer = utf8.Length <= TinyhandConstants.StackallocThreshold
            ? stackalloc char[utf8.Length]
            : (rented = ArrayPool<char>.Shared.Rent(Encoding.UTF8.GetCharCount(utf8)));
        try
        {
            var written = Encoding.UTF8.GetChars(utf8, buffer);
            var success = T.TryParse(buffer.Slice(0, written), out var parsed, out var consumed);
            if (this.validateStringValues && (!success || consumed != written))
            {
                throw new TinyhandException("The string-convertible value is invalid or contains trailing characters.");
            }

            instance = parsed;
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<char>.Shared.Return(rented);
            }
        }
    }

    /// <summary>
    /// Reads the binary header and returns its payload length in bytes.
    /// </summary>
    /// <returns>The length of the next binary payload.</returns>
    /// <exception cref="EndOfStreamException">
    /// Thrown when there are not enough bytes remaining to read the binary length.
    /// </exception>
    /// <exception cref="TinyhandUnexpectedCodeException">
    /// Thrown when the next MessagePack code does not represent a binary value.
    /// </exception>
    public int ReadBinHeader()
    {
        ThrowInsufficientBufferUnless(this.TryReadBinHeader(out int length));
        return length;
    }

    /*public T? ReadStringConvertible<T>()
        where T : IStringConvertible<T>
    {
        var st = this.ReadString();
        if (st is null)
        {
            return default;
        }

        T.TryParse(st, out var instance, out _);
        return instance;
    }*/

    /// <summary>
    /// Throws an exception indicating that there aren't enough bytes remaining in the buffer to store
    /// the promised data.
    /// </summary>
    private static EndOfStreamException ThrowNotEnoughBytesException() => throw new EndOfStreamException();

    private static void ThrowInsufficientBufferUnless(bool condition)
    {
        if (!condition)
        {
            throw new EndOfStreamException();
        }
    }

    /// <summary>
    /// Throws an <see cref="TinyhandException"/> explaining an unexpected code was encountered.
    /// </summary>
    /// <param name="code">The code that was encountered.</param>
    /// <returns>Nothing. This method always throws.</returns>
    private static Exception ThrowInvalidCode(byte code, MessagePackType expected)
    {
        throw new TinyhandUnexpectedCodeException(
            string.Format("Unexpected msgpack code {0} ({1}) encountered.", code, MessagePackCode.ToFormatName(code)),
            MessagePackCode.ToMessagePackType(code),
            expected);
    }

    private readonly void ValidateStringPayload(scoped ReadOnlySpan<byte> span)
    {
        if (this.validateStringValues && !Utf8.IsValid(span))
        {
            throw new TinyhandException("The string or identifier contains invalid UTF-8.");
        }
    }

    private bool TrySkipPayload(int length, bool text)
    {
        if ((uint)length > (uint)this.remaining)
        {
            return false;
        }

        if (text)
        {
            this.ValidateStringPayload(MemoryMarshal.CreateReadOnlySpan(ref this.b, length));
        }

        this.Advance(length);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryReadArrayHeaderCore(out int count)
    {
        count = -1;
        if (!this.TryRead(out byte code))
        {
            return false;
        }

        switch (code)
        {
            case MessagePackCode.Array16:
                if (!this.TryReadBigEndian(out short shortValue))
                {
                    return false;
                }

                count = unchecked((ushort)shortValue);
                break;
            case MessagePackCode.Array32:
                if (!this.TryReadBigEndian(out int intValue))
                {
                    return false;
                }

                count = intValue;
                return count >= 0;
            default:
                if (code >= MessagePackCode.MinFixArray && code <= MessagePackCode.MaxFixArray)
                {
                    count = code & 0xF;
                    break;
                }

                throw ThrowInvalidCode(code, MessagePackType.Array);
        }

        return true;
    }

    private bool TryReadMapHeaderCore(out int count)
    {
        count = -1;
        if (!this.TryRead(out byte code))
        {
            return false;
        }

        switch (code)
        {
            case MessagePackCode.Map16:
                if (!this.TryReadBigEndian(out short shortValue))
                {
                    return false;
                }

                count = unchecked((ushort)shortValue);
                break;
            case MessagePackCode.Map32:
                if (!this.TryReadBigEndian(out int intValue))
                {
                    return false;
                }

                count = intValue;
                return count >= 0;
            default:
                if (code >= MessagePackCode.MinFixMap && code <= MessagePackCode.MaxFixMap)
                {
                    count = (byte)(code & 0xF);
                    break;
                }

                throw ThrowInvalidCode(code, MessagePackType.Map);
        }

        return true;
    }

    private bool TryReadMapHeaderOrEmptyArrayCore(out int count)
    {
        count = -1;
        if (!this.TryRead(out byte code))
        {
            return false;
        }

        short shortValue;
        int intValue;
        switch (code)
        {
            case MessagePackCode.Map16:
                if (!this.TryReadBigEndian(out shortValue))
                {
                    return false;
                }

                count = unchecked((ushort)shortValue);
                break;

            case MessagePackCode.Map32:
                if (!this.TryReadBigEndian(out intValue))
                {
                    return false;
                }

                count = intValue;
                return count >= 0;

            case MessagePackCode.Array16:
                if (!this.TryReadBigEndian(out shortValue))
                {
                    return false;
                }

                count = unchecked((ushort)shortValue);
                if (count != 0)
                {// Map expected
                    throw ThrowInvalidCode(code, MessagePackType.Map);
                }

                break;

            case MessagePackCode.Array32:
                if (!this.TryReadBigEndian(out intValue))
                {
                    return false;
                }

                count = intValue;
                if (count != 0)
                {// Map expected
                    throw ThrowInvalidCode(code, MessagePackType.Map);
                }

                break;

            default:
                if (code >= MessagePackCode.MinFixMap && code <= MessagePackCode.MaxFixMap)
                {
                    count = code & 0xF;
                    break;
                }
                else if (code == MessagePackCode.MinFixArray)
                {
                    count = 0;
                    break;
                }

                throw ThrowInvalidCode(code, MessagePackType.Map);
        }

        return true;
    }

    private bool TryReadBinHeader(out int length)
    {
        if (!this.TryReadBinHeaderCore(out length))
        {
            return false;
        }

        this.ReservePayload(length, false);
        return true;
    }

    private bool TryReadBinHeaderCore(out int length)
    {
        if (!this.TryRead(out byte code))
        {
            length = 0;
            return false;
        }

        // In OldSpec mode, Bin didn't exist, so Str was used. Str8 didn't exist either.
        // Binary APIs preserve these raw bytes; exact-input preflight may separately validate String wire tokens.
        switch (code)
        {
            case MessagePackCode.Bin8:
                if (this.TryRead(out byte byteLength))
                {
                    length = byteLength;
                    return true;
                }

                break;
            case MessagePackCode.Bin16:
            case MessagePackCode.Str16: // OldSpec compatibility
                if (this.TryReadBigEndian(out short shortLength))
                {
                    length = unchecked((ushort)shortLength);
                    return true;
                }

                break;
            case MessagePackCode.Bin32:
            case MessagePackCode.Str32: // OldSpec compatibility
                if (this.TryReadBigEndian(out length))
                {
                    return length >= 0;
                }

                break;
            default:
                // OldSpec compatibility
                if ((code & 0xe0) == MessagePackCode.MinFixStr)
                {
                    length = code & 0x1F;
                    return true;
                }

                throw ThrowInvalidCode(code, MessagePackType.Binary);
        }

        length = 0;
        return false;
    }

    /// <summary>
    /// Gets the length of the next string.
    /// </summary>
    /// <param name="length">Receives the length of the next string, if there were enough bytes to read it.</param>
    /// <returns><c>true</c> if there were enough bytes to read the length of the next string; <c>false</c> otherwise.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetStringLengthInBytes(out int length)
    {
        if (!this.TryGetStringLengthInBytesCore(out length))
        {
            return false;
        }

        this.ReservePayload(length, true);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetStringLengthInBytesCore(out int length)
    {
        if (!this.TryRead(out byte code))
        {
            length = 0;
            return false;
        }

        if ((code & 0xe0) == MessagePackCode.MinFixStr)
        {
            length = code & 0x1F;
            return true;
        }

        return this.TryGetStringLengthInBytesSlow(code, out length);
    }

    /// <summary>
    /// Gets the length of the next string.
    /// </summary>
    /// <returns>The length of the next string.</returns>
    private int GetStringLengthInBytes()
    {
        ThrowInsufficientBufferUnless(this.TryGetStringLengthInBytes(out int length));
        return length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetStringLengthInBytesSlow(byte code, out int length)
    {
        switch (code)
        {
            case MessagePackCode.Str8:
                if (this.TryRead(out byte byteValue))
                {
                    length = byteValue;
                    return true;
                }
                else
                {
                    length = 0;
                    return false;
                }

            case MessagePackCode.Str16:
                if (this.TryReadBigEndian(out short shortValue))
                {
                    length = unchecked((ushort)shortValue);
                    return true;
                }
                else
                {
                    length = 0;
                    return false;
                }

            case MessagePackCode.Str32:
                if (this.TryReadBigEndian(out int intValue))
                {
                    length = intValue;
                    return length >= 0;
                }
                else
                {
                    length = 0;
                    return false;
                }

            default: // A fixed-length string was handled by the caller.
                throw ThrowInvalidCode(code, MessagePackType.String);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private unsafe bool TryRead<T>(out T value)
        where T : unmanaged
    {
        if (this.remaining >= sizeof(T))
        {
            value = Unsafe.ReadUnaligned<T>(ref this.b);
            this.remaining -= sizeof(T);
            this.b = ref Unsafe.Add(ref this.b, sizeof(T));
            return true;
        }
        else
        {
            value = default;
            return false;
        }
    }

#pragma warning disable SA1202 // Elements should be ordered by access

    /// <summary>
    /// Reads an unmanaged value in native byte order with a bounds check.
    /// </summary>
    /// <typeparam name="T">The unmanaged value type.</typeparam>
    /// <returns>The raw value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public unsafe T ReadUnsafe<T>()
        where T : unmanaged
    {
        if (this.remaining < sizeof(T))
        {
            throw ThrowNotEnoughBytesException();
        }

        var value = Unsafe.ReadUnaligned<T>(ref this.b);
        this.remaining -= sizeof(T);
        this.b = ref Unsafe.Add(ref this.b, sizeof(T));
        return value;
    }

    /// <summary>
    /// Tries to read an unmanaged value in native byte order.
    /// </summary>
    /// <typeparam name="T">The unmanaged value type.</typeparam>
    /// <param name="value">The raw value, or default on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadUnsafe<T>(out T value)
        where T : unmanaged
        => this.TryRead<T>(out value);

    /// <summary>
    /// Tries to read a raw byte.
    /// </summary>
    /// <param name="code">The byte, or zero on failure.</param>
    /// <returns>Whether the byte was read; failure does not advance.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryRead(out byte code)
    {
        if (this.remaining > 0)
        {
            code = this.b;
            this.remaining--;
            this.b = ref Unsafe.Add(ref this.b, 1);
            return true;
        }
        else
        {
            code = 0;
            return false;
        }
    }

    /// <summary>
    /// Tries to read a raw signed byte.
    /// </summary>
    /// <param name="value">The byte, or zero on failure.</param>
    /// <returns>Whether the byte was read; failure does not advance.</returns>
    public bool TryRead(out sbyte value)
    {
        if (this.TryRead(out byte byteValue))
        {
            value = unchecked((sbyte)byteValue);
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Tries to read a raw <see cref="short"/> in big-endian byte order.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadBigEndian(out short value)
    {
        if (!BitConverter.IsLittleEndian)
        {
            return this.TryRead(out value);
        }

        return this.TryReadReverseEndianness(out value);
    }

    /// <summary>
    /// Tries to read a raw integer with its native byte order reversed.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadReverseEndianness(out short value)
    {
        if (this.TryRead(out value))
        {
            value = BinaryPrimitives.ReverseEndianness(value);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Tries to read a raw <see cref="ushort"/> in big-endian byte order.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadBigEndian(out ushort value)
    {
        if (this.TryReadBigEndian(out short intValue))
        {
            value = unchecked((ushort)intValue);
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Tries to read a raw <see cref="int"/> in big-endian byte order.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadBigEndian(out int value)
    {
        if (!BitConverter.IsLittleEndian)
        {
            return this.TryRead(out value);
        }

        return this.TryReadReverseEndianness(out value);
    }

    /// <summary>
    /// Tries to read a raw integer with its native byte order reversed.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadReverseEndianness(out int value)
    {
        if (this.TryRead(out value))
        {
            value = BinaryPrimitives.ReverseEndianness(value);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Tries to read a raw <see cref="uint"/> in big-endian byte order.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadBigEndian(out uint value)
    {
        if (this.TryReadBigEndian(out int intValue))
        {
            value = unchecked((uint)intValue);
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Tries to read a raw <see cref="long"/> in big-endian byte order.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadBigEndian(out long value)
    {
        if (!BitConverter.IsLittleEndian)
        {
            return this.TryRead(out value);
        }

        return this.TryReadReverseEndianness(out value);
    }

    /// <summary>
    /// Tries to read a raw integer with its native byte order reversed.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadReverseEndianness(out long value)
    {
        if (this.TryRead(out value))
        {
            value = BinaryPrimitives.ReverseEndianness(value);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Tries to read a raw <see cref="ulong"/> in big-endian byte order.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadBigEndian(out ulong value)
    {
        if (this.TryReadBigEndian(out long longValue))
        {
            value = unchecked((ulong)longValue);
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Tries to read a raw <see cref="Int128"/> in big-endian byte order.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadBigEndian(out Int128 value)
    {
        if (!BitConverter.IsLittleEndian)
        {
            return this.TryRead(out value);
        }

        return this.TryReadReverseEndianness(out value);
    }

    /// <summary>
    /// Tries to read a raw integer with its native byte order reversed.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadReverseEndianness(out Int128 value)
    {
        if (this.TryRead(out value))
        {
            value = BinaryPrimitives.ReverseEndianness(value);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Tries to read a raw <see cref="UInt128"/> in big-endian byte order.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public bool TryReadBigEndian(out UInt128 value)
    {
        if (this.TryReadBigEndian(out Int128 v))
        {
            value = unchecked((UInt128)v);
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Tries to read a raw <see cref="float"/> in big-endian byte order.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public unsafe bool TryReadBigEndian(out float value)
    {
        if (this.TryReadBigEndian(out int intValue))
        {
            value = *(float*)&intValue;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Tries to read a raw <see cref="double"/> in big-endian byte order.
    /// </summary>
    /// <param name="value">The value, or zero on failure.</param>
    /// <returns>Whether the value was read; failure does not advance.</returns>
    public unsafe bool TryReadBigEndian(out double value)
    {
        if (this.TryReadBigEndian(out long longValue))
        {
            value = *(double*)&longValue;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Reads an integer, a 128-bit integer extension, or its decimal string (the text representation) as a <see cref="Int128"/>.
    /// </summary>
    /// <returns>The decoded value; out-of-range values throw an overflow exception.</returns>
    public Int128 ReadInt128()
    {
        ThrowInsufficientBufferUnless(this.TryRead(out byte code));

        switch (code)
        {
            case MessagePackCode.UInt8:
                ThrowInsufficientBufferUnless(this.TryRead(out byte byteResult));
                return checked((Int128)byteResult);
            case MessagePackCode.Int8:
                ThrowInsufficientBufferUnless(this.TryRead(out sbyte sbyteResult));
                return checked((Int128)sbyteResult);
            case MessagePackCode.UInt16:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out ushort ushortResult));
                return checked((Int128)ushortResult);
            case MessagePackCode.Int16:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out short shortResult));
                return checked((Int128)shortResult);
            case MessagePackCode.UInt32:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out uint uintResult));
                return checked((Int128)uintResult);
            case MessagePackCode.Int32:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out int intResult));
                return checked((Int128)intResult);
            case MessagePackCode.UInt64:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out ulong ulongResult));
                return checked((Int128)ulongResult);
            case MessagePackCode.Int64:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out long longResult));
                return checked((Int128)longResult);
            default:
                if (code >= MessagePackCode.MinNegativeFixInt && code <= MessagePackCode.MaxNegativeFixInt)
                {
                    return checked((Int128)unchecked((sbyte)code));
                }

                if (code >= MessagePackCode.MinFixInt && code <= MessagePackCode.MaxFixInt)
                {
                    return (Int128)code;
                }

                if (code == MessagePackCode.FixExt16)
                {
                    ThrowInsufficientBufferUnless(this.TryRead(out byte extCode));
                    this.ReservePayload(16, false);
                    if (extCode == MessagePackExtensionCodes.Int128)
                    {
                        ThrowInsufficientBufferUnless(this.TryReadBigEndian(out Int128 int128Result));
                        return int128Result;
                    }
                    else if (extCode == MessagePackExtensionCodes.UInt128)
                    {
                        ThrowInsufficientBufferUnless(this.TryReadBigEndian(out UInt128 uint128Result));
                        return checked((Int128)uint128Result);
                    }
                }

                return this.ReadIntegerString<Int128>(code);
        }
    }

    /// <summary>
    /// Reads an integer, a 128-bit integer extension, or its decimal string (the text representation) as a <see cref="UInt128"/>.
    /// </summary>
    /// <returns>The decoded value; out-of-range values throw an overflow exception.</returns>
    public UInt128 ReadUInt128()
    {
        ThrowInsufficientBufferUnless(this.TryRead(out byte code));

        switch (code)
        {
            case MessagePackCode.UInt8:
                ThrowInsufficientBufferUnless(this.TryRead(out byte byteResult));
                return checked((UInt128)byteResult);
            case MessagePackCode.Int8:
                ThrowInsufficientBufferUnless(this.TryRead(out sbyte sbyteResult));
                return checked((UInt128)sbyteResult);
            case MessagePackCode.UInt16:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out ushort ushortResult));
                return checked((UInt128)ushortResult);
            case MessagePackCode.Int16:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out short shortResult));
                return checked((UInt128)shortResult);
            case MessagePackCode.UInt32:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out uint uintResult));
                return checked((UInt128)uintResult);
            case MessagePackCode.Int32:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out int intResult));
                return checked((UInt128)intResult);
            case MessagePackCode.UInt64:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out ulong ulongResult));
                return checked((UInt128)ulongResult);
            case MessagePackCode.Int64:
                ThrowInsufficientBufferUnless(this.TryReadBigEndian(out long longResult));
                return checked((UInt128)longResult);
            default:
                if (code >= MessagePackCode.MinNegativeFixInt && code <= MessagePackCode.MaxNegativeFixInt)
                {
                    return checked((UInt128)unchecked((sbyte)code));
                }

                if (code >= MessagePackCode.MinFixInt && code <= MessagePackCode.MaxFixInt)
                {
                    return (UInt128)code;
                }

                if (code == MessagePackCode.FixExt16)
                {
                    ThrowInsufficientBufferUnless(this.TryRead(out byte extCode));
                    this.ReservePayload(16, false);
                    if (extCode == MessagePackExtensionCodes.Int128)
                    {
                        ThrowInsufficientBufferUnless(this.TryReadBigEndian(out Int128 int128Result));
                        return checked((UInt128)int128Result);
                    }
                    else if (extCode == MessagePackExtensionCodes.UInt128)
                    {
                        ThrowInsufficientBufferUnless(this.TryReadBigEndian(out UInt128 uint128Result));
                        return uint128Result;
                    }
                }

                return this.ReadIntegerString<UInt128>(code);
        }
    }

    /// <summary>
    /// Parses the string whose code has just been read as an integer.
    /// </summary>
    private T ReadIntegerString<T>(byte code)
        where T : struct, IUtf8SpanParsable<T>
    {
        if (MessagePackCode.ToMessagePackType(code) == MessagePackType.String)
        {
            var reader = this;
            reader.Rewind(1);
            if (T.TryParse(reader.ReadStringSpan(), CultureInfo.InvariantCulture, out var value))
            {
                this = reader;
                return value;
            }
        }

        throw ThrowInvalidCode(code, MessagePackType.Integer);
    }
}
