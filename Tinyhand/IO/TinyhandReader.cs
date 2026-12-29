// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Text.Unicode;
using Arc;
using Arc.Collections;

#pragma warning disable SA1202 // Elements should be ordered by access
#pragma warning disable SA1615 // Element return value should be documented

namespace Tinyhand.IO;

/// <summary>
/// Reads values from binary data. Use it in custom serialization code, or to read data without a model type.
/// </summary>
/// <remarks>
/// Each method reads one value and moves to the next one. It throws a <see cref="TinyhandUnexpectedCodeException"/> if the next value has a different type,
/// and an <see cref="EndOfStreamException"/> if the data ends too early. Use <see cref="TryReadNil"/> to handle nil, and <see cref="Skip"/> for values that you do not need.<br/>
/// The reader refers to the data without copying it, so the data must not change while the reader is used.
/// Pass the reader by reference. A copy has its own position, but shares the limits.<br/>
/// A new reader has no limits. For untrusted data, use the constructor with a <see cref="TinyhandSecurity"/>, or call <see cref="ApplySecurity(TinyhandSecurity)"/>.
/// The limits apply to the total of all values that the reader reads, so create a new reader for each message.<br/>
/// The reader does not check the nesting depth or the memory of collections by itself. Custom code that reads nested values calls <see cref="TinyhandSecurity.IncrementDepth(ref TinyhandReader)"/>,
/// and it calls <see cref="ReserveCollectionStorage{T}(int)"/> before it allocates a collection.
/// </remarks>
/// <example>
/// <code>
/// var reader = new TinyhandReader(bytes);
/// var count = reader.ReadArrayHeader();
/// for (var i = 0; i &lt; count; i++)
/// {
///     var name = reader.ReadString();
/// }
/// </code>
/// </example>
public ref partial struct TinyhandReader
{
    private const int MaxAsciiLoopLength = 192; // The number of bytes up to which ASCII text is converted with the loop of this type. The runtime is faster for longer text.

    private ref byte b;
    private int remaining;
    private int length;
    private ref DeserializationBudget budget; // A null reference if the reader is unrestricted.
    private bool validateStringValues;

    // Index: the code. The size of a value whose size depends only on its code, or zero for the other values.
    private static ReadOnlySpan<byte> FixedSizes =>
    [
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x00
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x10
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x20
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x30
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x40
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x50
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x60
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0x70
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // 0x80
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // 0x90
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // 0xA0
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // 0xB0
        1, 0, 1, 1, 0, 0, 0, 0, 0, 0, 5, 9, 2, 3, 5, 9, // 0xC0
        2, 3, 5, 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, // 0xD0
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0xE0
        1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, // 0xF0
    ];

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandReader"/> struct without limits.
    /// </summary>
    /// <param name="span">The data to read.</param>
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

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandReader"/> struct with the limits of a security policy.
    /// </summary>
    /// <param name="span">The data to read.</param>
    /// <param name="security">The security policy.</param>
    /// <exception cref="TinyhandException">The data is larger than <see cref="TinyhandDeserializationLimits.MaximumInputBytes"/>.</exception>
    public TinyhandReader(ReadOnlySpan<byte> span, TinyhandSecurity security)
        : this(span)
    {
        this.ApplySecurity(security);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TinyhandReader"/> struct that reads the data of a writer.
    /// </summary>
    /// <param name="writer">The writer. Do not write to it, and do not dispose it, while the reader is used.</param>
    /// <exception cref="InvalidOperationException">The writer was created with an <see cref="IBufferWriter{T}"/>.</exception>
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
    /// Gets or sets the nesting depth of the value that is being read. <see cref="TinyhandSecurity.IncrementDepth(ref TinyhandReader)"/> increments it, and the caller decrements it.
    /// </summary>
    public int Depth { get; set; }

    /// <summary>
    /// Gets a value indicating whether the next value is nil. The reader does not move.
    /// </summary>
    /// <exception cref="EndOfStreamException">There is no more data.</exception>
    public bool IsNil => this.NextCode == MessagePackCode.Nil;

    /// <summary>
    /// Creates a reader for other data, such as decompressed data, that has the depth of this reader and shares its limits.
    /// </summary>
    /// <param name="span">The data to read.</param>
    /// <returns>The new reader.</returns>
    public TinyhandReader CreateSubReader(ReadOnlySpan<byte> span) => new TinyhandReader(span)
    {
        Depth = this.Depth,
        budget = ref this.budget,
        validateStringValues = this.validateStringValues,
    };

    /// <summary>
    /// Creates a copy of the reader. Use it to read ahead without moving this reader. The copy shares the limits, so data that is read twice counts twice.
    /// </summary>
    /// <returns>The copy.</returns>
    public TinyhandReader Fork() => this;

    /// <summary>
    /// Gets the type of the next value. The reader does not move.
    /// </summary>
    /// <exception cref="EndOfStreamException">There is no more data.</exception>
    public MessagePackType NextMessagePackType => MessagePackCode.ToMessagePackType(this.NextCode);

    /// <summary>
    /// Gets the first byte of the next value, which is a code of <see cref="MessagePackCode"/>. The reader does not move.
    /// </summary>
    /// <exception cref="EndOfStreamException">There is no more data.</exception>
    public byte NextCode
    {
        get
        {
            ThrowInsufficientBufferUnless(this.remaining > 0);
            return this.b;
        }
    }

    /// <summary>
    /// Gets the number of bytes that have not been read.
    /// </summary>
    public int Remaining => this.remaining;

    /// <summary>
    /// Gets the data that has not been read. The reader does not move.
    /// </summary>
    internal ReadOnlySpan<byte> UnreadSpan => MemoryMarshal.CreateReadOnlySpan(ref this.b, this.remaining);

    /// <summary>
    /// Gets the number of bytes that have been read.
    /// </summary>
    public int Consumed => this.length - this.remaining;

    /// <summary>
    /// Gets a value indicating whether all data has been read.
    /// </summary>
    public bool End => this.remaining == 0;

    /// <summary>
    /// Attempts to skip bytes. To skip a value, use <see cref="Skip"/>.
    /// </summary>
    /// <param name="count">The number of bytes.</param>
    /// <returns><see langword="true"/> if the reader moved; <see langword="false"/> if the number is negative, or larger than <see cref="Remaining"/>.</returns>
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
    /// Skips bytes. To skip a value, use <see cref="Skip"/>.
    /// </summary>
    /// <param name="count">The number of bytes.</param>
    /// <exception cref="EndOfStreamException">The number is negative, or larger than <see cref="Remaining"/>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(int count)
    {
        ThrowInsufficientBufferUnless((uint)count <= (uint)this.remaining);
        this.remaining -= count;
        this.b = ref Unsafe.Add(ref this.b, count);
    }

    /// <summary>
    /// Moves back.
    /// </summary>
    /// <param name="count">The number of bytes.</param>
    /// <exception cref="EndOfStreamException">The number is negative, or larger than <see cref="Consumed"/>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Rewind(int count)
    {
        ThrowInsufficientBufferUnless((uint)count <= (uint)this.Consumed);
        this.remaining += count;
        this.b = ref Unsafe.Subtract(ref this.b, count);
    }

    /// <summary>
    /// Skips the next value, including all elements of an array or a map.
    /// </summary>
    /// <exception cref="EndOfStreamException">The data ends too early.</exception>
    /// <exception cref="TinyhandUnexpectedCodeException">The data contains an unknown code.</exception>
    public void Skip() => ThrowInsufficientBufferUnless(this.TrySkip());

    /// <summary>
    /// Attempts to skip the next value, including all elements of an array or a map.
    /// </summary>
    /// <returns><see langword="true"/> if the value was skipped; <see langword="false"/> if the data ends too early. The position is then undefined.</returns>
    /// <exception cref="TinyhandUnexpectedCodeException">The data contains an unknown code.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TrySkip()
    {
        if (this.remaining == 0)
        {
            return false;
        }

        var size = FixedSizes[this.b];
        return size != 0 ? this.TryAdvance(size) : this.TrySkipVariable();
    }

    private bool TrySkipVariable()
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
            var size = FixedSizes[code];
            if (size != 0)
            {// Nil, a boolean, or a number
                if (!this.TryAdvance(size))
                {
                    return false;
                }

                continue;
            }

            if ((code & 0xf0) == MessagePackCode.MinFixArray)
            {
                this.AdvanceUnchecked(1);
                this.ReserveCollection(code & 0x0f, false);
                pending += code & 0x0f;
                continue;
            }

            if ((code & 0xf0) == MessagePackCode.MinFixMap)
            {
                this.AdvanceUnchecked(1);
                this.ReserveCollection(code & 0x0f, true);
                pending += (code & 0x0f) * 2;
                continue;
            }

            if ((code & 0xe0) == MessagePackCode.MinFixStr)
            {
                this.AdvanceUnchecked(1);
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
    /// Reads nil.
    /// </summary>
    /// <returns>The nil value.</returns>
    public Nil ReadNil()
    {
        ThrowInsufficientBufferUnless(this.TryRead(out byte code));

        return code == MessagePackCode.Nil
            ? Nil.Default
            : throw ThrowInvalidCode(code, MessagePackType.Nil);
    }

    /// <summary>
    /// Reads the next value if it is nil.
    /// </summary>
    /// <returns><see langword="true"/> if nil was read; <see langword="false"/> if the next value is not nil. The reader does not move in this case.</returns>
    /// <exception cref="EndOfStreamException">There is no more data.</exception>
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
    /// Reads bytes without decoding them. Use it after <see cref="ReadBinHeader"/> or <see cref="ReadExtensionFormatHeader"/>.
    /// </summary>
    /// <param name="length">The number of bytes.</param>
    /// <returns>The bytes. They refer to the data of the reader.</returns>
    public ReadOnlySpan<byte> ReadRaw(int length)
    {
        if ((uint)length > (uint)this.remaining)
        {
            throw ThrowNotEnoughBytesException();
        }

        var span = MemoryMarshal.CreateReadOnlySpan(ref this.b, length);
        this.AdvanceUnchecked(length);
        return span;
    }

    /// <summary>
    /// Reads the next value, including all elements of an array or a map, without decoding it.
    /// </summary>
    /// <returns>The encoded value. It refers to the data of the reader, and can be written with <see cref="TinyhandWriter.WriteRaw(ReadOnlySpan{byte})"/>.</returns>
    public ReadOnlySpan<byte> ReadRaw()
    {
        ref byte b = ref this.b;
        var r = this.remaining;
        this.Skip();
        return MemoryMarshal.CreateReadOnlySpan(ref b, r - this.remaining);
    }

    /// <summary>
    /// Reads the header of an array. The elements follow, and must be read or skipped.
    /// </summary>
    /// <returns>The number of elements.</returns>
    /// <exception cref="TinyhandUnexpectedCodeException">The next value is not an array.</exception>
    /// <exception cref="EndOfStreamException">The remaining data is too small for the elements.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadArrayHeader()
    {
        if (this.TryReadFixArrayHeader(out var count))
        {
            return count;
        }

        return this.ReadArrayHeaderSlow();
    }

    /// <summary>
    /// Attempts to read the header of an array. The number is not compared with the remaining data.
    /// </summary>
    /// <param name="count">The number of elements.</param>
    /// <returns><see langword="true"/> if the header was read; <see langword="false"/> if the data ends too early. The position is then undefined.</returns>
    /// <exception cref="TinyhandUnexpectedCodeException">The next value is not an array.</exception>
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
    /// Reads the header of a map. The keys and values follow alternately, and must be read or skipped.
    /// </summary>
    /// <returns>The number of pairs.</returns>
    /// <exception cref="TinyhandUnexpectedCodeException">The next value is not a map.</exception>
    /// <exception cref="EndOfStreamException">The remaining data is too small for the pairs.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadMapHeader()
    {
        if (this.TryReadFixMapHeader(out var count))
        {
            return count;
        }

        return this.ReadMapHeaderSlow();
    }

    /// <summary>
    /// Reads the header of a map. An empty array is read as an empty map, because an empty group in text can be either of them.
    /// </summary>
    /// <returns>The number of pairs.</returns>
    /// <exception cref="TinyhandUnexpectedCodeException">The next value is neither a map nor an empty array.</exception>
    /// <exception cref="EndOfStreamException">The remaining data is too small for the pairs.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadMapHeaderOrEmptyArray()
    {
        if (this.TryReadFixMapHeader(out var count))
        {
            return count;
        }

        return this.ReadMapHeaderOrEmptyArraySlow();
    }

    /// <summary>
    /// Attempts to read the header of a map. The number is not compared with the remaining data.
    /// </summary>
    /// <param name="count">The number of pairs.</param>
    /// <returns><see langword="true"/> if the header was read; <see langword="false"/> if the data ends too early. The position is then undefined.</returns>
    /// <exception cref="TinyhandUnexpectedCodeException">The next value is not a map.</exception>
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
    /// Attempts to read the header of a map or an empty array. The number is not compared with the remaining data.
    /// </summary>
    /// <param name="count">The number of pairs.</param>
    /// <returns><see langword="true"/> if the header was read; <see langword="false"/> if the data ends too early. The position is then undefined.</returns>
    /// <exception cref="TinyhandUnexpectedCodeException">The next value is neither a map nor an empty array.</exception>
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
    /// Reads a boolean.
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
    /// Reads a character, which is stored as an integer.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The integer is outside the range of <see cref="char"/>.</exception>
    public char ReadChar() => (char)this.ReadUInt16();

    /// <summary>
    /// Reads a floating-point number or an integer as a <see cref="float"/>.
    /// </summary>
    /// <returns>The value, which can be rounded.</returns>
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
            case MessagePackCode.Float32: // ReadSingle() reads every complete value itself, so the data ends too early.
                throw new EndOfStreamException();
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
    /// Reads a floating-point number or an integer as a <see cref="double"/>.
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
            case MessagePackCode.Float64: // ReadDouble() reads every complete value itself, so the data ends too early.
                throw new EndOfStreamException();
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
    /// Reads a date and time. A string is accepted too. If it has no offset, it is read as UTC.
    /// </summary>
    /// <returns>The value. If it is read from a string, it is converted to UTC.</returns>
    /// <exception cref="FormatException">The string is not a date and time.</exception>
    /// <exception cref="ArgumentException">The binary value is out of the range of <see cref="DateTime"/>.</exception>
    /// <exception cref="TinyhandException">The next value is an extension value of another type.</exception>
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
        {
            return this.ReadDateTimeFromString();
        }

        return this.ReadDateTime(this.ReadExtensionFormatHeader());
    }

    /// <summary>
    /// Reads the content of a <see cref="DateTime"/> extension whose header has already been read.
    /// </summary>
    /// <param name="header">The header.</param>
    /// <returns>The value.</returns>
    /// <exception cref="TinyhandException">The header is not the header of a <see cref="DateTime"/>.</exception>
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
    /// Reads binary data without copying it. Strings of old MessagePack data (fixstr, str 16, and str 32, but not str 8) are accepted too.
    /// </summary>
    /// <param name="span">The bytes. They refer to the data of the reader. The span is empty for nil.</param>
    /// <returns><see langword="true"/> if binary data was read; <see langword="false"/> if nil was read.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadBytes(out ReadOnlySpan<byte> span)
    {
        if (this.TryReadNil())
        {
            span = default;
            return false;
        }

        var length = this.ReadBinHeader();
        span = this.ReadRaw(length);
        return true;
    }

    /// <summary>
    /// Reads binary data into a new array.
    /// </summary>
    /// <returns>The bytes, or an empty array for nil.</returns>
    public byte[] ReadBytesToArray()
    {
        if (this.TryReadNil())
        {
            return Array.Empty<byte>();
        }

        var length = this.ReadBinHeader();
        var span = this.ReadRaw(length);
        return span.ToArray();
    }

    /// <summary>
    /// Reads binary data into a new array.
    /// </summary>
    /// <returns>The bytes, or null for nil.</returns>
    public byte[]? ReadBytesToNullableArray()
    {
        if (this.TryReadNil())
        {
            return null;
        }

        var length = this.ReadBinHeader();
        var span = this.ReadRaw(length);
        return span.ToArray();
    }

    /// <summary>
    /// Reads binary data into pooled memory.
    /// </summary>
    /// <returns>The bytes. The memory is empty for nil. Call <c>Return()</c> after use, and do not use the memory after that.</returns>
    public BytePool.RentedMemory ReadBytesToRentMemory()
    {
        if (this.TryReadNil())
        {
            return default;
        }

        var length = this.ReadBinHeader();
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
    /// Reads the UTF-8 bytes of a string without copying them.
    /// </summary>
    /// <param name="span">The bytes. They refer to the data of the reader.</param>
    /// <returns><see langword="true"/> if a string was read; <see langword="false"/> if the next value is nil. The reader does not move in this case, so call <see cref="TryReadNil"/> next.</returns>
    public bool TryReadStringSpan(out ReadOnlySpan<byte> span)
    {
        if (this.IsNil)
        {
            span = default;
            return false;
        }

        int length = this.GetStringLengthInBytes();
        span = this.ReadRaw(length);
        this.ValidateStringPayload(span);
        return true;
    }

    /// <summary>
    /// Reads a string or an identifier.
    /// </summary>
    /// <returns>The string, or null for nil.</returns>
    public string? ReadString()
    {
        if (this.TryReadFixStringSpan(out var span))
        {
            return CreateShortString(span);
        }

        return this.ReadStringSlow();
    }

    /// <summary>
    /// Reads the next value if it is a string or an identifier.
    /// </summary>
    /// <returns>The string, or null if the next value has a different type. The reader does not move in this case.</returns>
    public string? ReadStringIfPresent()
    {
        var code = this.NextCode;
        if ((code & 0xe0) == MessagePackCode.MinFixStr ||
            code == MessagePackCode.Str8 ||
            code == MessagePackCode.Str16 ||
            code == MessagePackCode.Str32)
        {
            return this.ReadString();
        }
        else if (code == MessagePackCode.Ext32 &&
            (this.remaining < 6 || Unsafe.Add(ref this.b, 5) == MessagePackExtensionCodes.Identifier))
        {// code[1], length[4], extcode[1]. ReadString() throws an exception if the header is incomplete.
            return this.ReadString();
        }

        return default;
    }

    /// <summary>
    /// Gets a value indicating whether the next value is a string or an identifier, as <see cref="ReadStringIfPresent"/> tests it. The reader does not move.
    /// </summary>
    internal bool IsNextStringOrIdentifier
    {
        get
        {
            var code = this.NextCode;
            return (code & 0xe0) == MessagePackCode.MinFixStr ||
                code == MessagePackCode.Str8 ||
                code == MessagePackCode.Str16 ||
                code == MessagePackCode.Str32 ||
                (code == MessagePackCode.Ext32 && (this.remaining < 6 || Unsafe.Add(ref this.b, 5) == MessagePackExtensionCodes.Identifier)); // The read reports an incomplete header.
        }
    }

    /// <summary>
    /// Reads the header of an extension value. The content follows, and must be read with <see cref="ReadRaw(int)"/>.
    /// </summary>
    /// <returns>The type code and the length of the content.</returns>
    /// <exception cref="TinyhandUnexpectedCodeException">The next value is not an extension value.</exception>
    /// <exception cref="EndOfStreamException">The remaining data is too small for the content.</exception>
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
    /// Attempts to read the header of an extension value. The length is not compared with the remaining data.
    /// </summary>
    /// <param name="extensionHeader">The type code and the length of the content.</param>
    /// <returns><see langword="true"/> if the header was read; <see langword="false"/> if the data ends too early. The position is then undefined.</returns>
    /// <exception cref="TinyhandUnexpectedCodeException">The next value is not an extension value.</exception>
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
    /// Reads the UTF-8 bytes of a string without copying them. Nil is read as an empty string.
    /// </summary>
    /// <returns>The bytes. They refer to the data of the reader.</returns>
    public ReadOnlySpan<byte> ReadStringSpan()
    {
        if (this.TryReadFixStringSpan(out var fixSpan))
        {
            return fixSpan;
        }

        if (this.TryReadNil())
        {
            return default;
        }

        int length = this.GetStringLengthInBytes();
        var span = this.ReadRaw(length);
        this.ValidateStringPayload(span);
        return span;
    }

    /// <summary>
    /// Reads the next value if it is the specified string. This method is called by generated code.
    /// </summary>
    /// <param name="encodedKey">The string with its header, as it is written by <see cref="TinyhandWriter.WriteString(ReadOnlySpan{byte})"/>. It must be valid UTF-8 text.</param>
    /// <returns><see langword="true"/> if the string was read; <see langword="false"/> if the next value is different, or has a longer header than necessary. The reader does not move in this case.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadKey(ReadOnlySpan<byte> encodedKey)
    {
        if (this.remaining < encodedKey.Length ||
            !MemoryMarshal.CreateReadOnlySpan(ref this.b, encodedKey.Length).SequenceEqual(encodedKey))
        {
            return false;
        }

        this.remaining -= encodedKey.Length;
        this.b = ref Unsafe.Add(ref this.b, encodedKey.Length);
        this.ReservePayload(encodedKey.Length <= MessagePackRange.MaxFixStringLength + 1 ? encodedKey.Length - 1 : GetPayloadLength(encodedKey.Length), true);
        return true;

        static int GetPayloadLength(int length) // The header has 2, 3, or 5 bytes.
            => length <= byte.MaxValue + 2 ? length - 2 : (length <= ushort.MaxValue + 3 ? length - 3 : length - 5);
    }

    /// <summary>
    /// Reads the UTF-8 bytes of an identifier or a string without copying them.
    /// </summary>
    /// <returns>The bytes. They refer to the data of the reader. If the next value is nil, the span is empty, and the reader does not move.</returns>
    public ReadOnlySpan<byte> ReadIdentifierUtf8()
    {
        if (this.NextCode == MessagePackCode.Ext32)
        {// code[1], length[4], extcode[1], utf8
            this.Advance(1);
            ThrowInsufficientBufferUnless(this.TryReadBigEndian(out int length));
            ThrowInsufficientBufferUnless(this.TryRead(out byte code));
            if (code != MessagePackExtensionCodes.Identifier)
            {// 'code' is the type of the extension, not a MessagePack code: report the value itself.
                throw ThrowInvalidCode(MessagePackCode.Ext32, MessagePackType.String);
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
    /// Reads an identifier or a string.
    /// </summary>
    /// <returns>The string, or null for nil.</returns>
    public string? ReadIdentifierUtf16()
    {
        if (this.NextCode == MessagePackCode.Ext32)
        {// code[1], length[4], extcode[1], utf8
            this.Advance(1);
            ThrowInsufficientBufferUnless(this.TryReadBigEndian(out int length));
            ThrowInsufficientBufferUnless(this.TryRead(out byte code));
            if (code != MessagePackExtensionCodes.Identifier)
            {// 'code' is the type of the extension, not a MessagePack code: report the value itself.
                throw ThrowInvalidCode(MessagePackCode.Ext32, MessagePackType.String);
            }

            this.ReservePayload(length, true);
            var span = this.ReadRaw(length);
            this.ValidateStringPayload(span);
            return CreateString(span);
        }

        return this.ReadString();
    }

    /// <summary>
    /// Reads a string and converts it with <c>T.TryParse</c>. It is the counterpart of <see cref="TinyhandWriter.WriteStringConvertible{T}(T)"/>.
    /// </summary>
    /// <typeparam name="T">The type to convert to.</typeparam>
    /// <param name="instance">The new value. Nil does not change it. If the string is not valid and no exception is thrown, it is the result of the failed <c>T.TryParse</c>, which is usually null.</param>
    /// <exception cref="TinyhandException">The string is not valid, or has extra characters at the end, and <see cref="TinyhandSecurity.ValidateStringValues"/> is set.</exception>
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
    /// Reads the header of binary data. The content follows, and must be read with <see cref="ReadRaw(int)"/>.
    /// </summary>
    /// <returns>The number of bytes. It is not compared with the remaining data.</returns>
    /// <exception cref="TinyhandUnexpectedCodeException">The next value is neither binary data nor one of the strings that <see cref="TryReadBytes"/> accepts.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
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

    /// <summary>
    /// Creates a string from less than 32 bytes. ASCII text is converted here, because the general decoder costs more than the conversion of a short string.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string CreateShortString(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length == 0)
        {
            return string.Empty;
        }

        if (Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && IsShortAscii(utf8))
        {
            return string.Create(utf8.Length, utf8, static (destination, source) => WidenShortAscii(source, destination));
        }

        return DecodeString(utf8);
    }

    /// <summary>
    /// Creates a string from UTF-8 text of any length.
    /// </summary>
    private static string CreateString(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length <= MessagePackRange.MaxFixStringLength)
        {
            return CreateShortString(utf8);
        }

        // Text is mostly ASCII. Testing it and widening the bytes takes less time than the general decoder, which counts the characters first.
        if (utf8.Length <= MaxAsciiLoopLength && Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian)
        {
            // 16 bytes at a time. The last part overlaps the previous one unless the length is a multiple of 16.
            ref var source = ref MemoryMarshal.GetReference(utf8);
            var last = (nuint)(utf8.Length - 16);
            var bits = Vector128.LoadUnsafe(ref source, last);
            for (nuint i = 0; i < last; i += 16)
            {
                bits |= Vector128.LoadUnsafe(ref source, i);
            }

            if ((bits & Vector128.Create((byte)0x80)) == Vector128<byte>.Zero)
            {
                return string.Create(utf8.Length, utf8, static (characters, ascii) =>
                {
                    ref var source = ref MemoryMarshal.GetReference(ascii);
                    ref var destination = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(characters));
                    var last = (nuint)(ascii.Length - 16);
                    for (nuint i = 0; i < last; i += 16)
                    {
                        var (lower, upper) = Vector128.Widen(Vector128.LoadUnsafe(ref source, i));
                        lower.StoreUnsafe(ref destination, i);
                        upper.StoreUnsafe(ref destination, i + 8);
                    }

                    var (lowerLast, upperLast) = Vector128.Widen(Vector128.LoadUnsafe(ref source, last));
                    lowerLast.StoreUnsafe(ref destination, last);
                    upperLast.StoreUnsafe(ref destination, last + 8);
                });
            }
        }
        else if (Ascii.IsValid(utf8))
        {
            return Encoding.Latin1.GetString(utf8);
        }

        return DecodeString(utf8);
    }

    /// <summary>
    /// Decodes UTF-8 text that contains other characters than ASCII. Invalid bytes are replaced as <see cref="Encoding.UTF8"/> does it.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [SkipLocalsInit]
    private static string DecodeString(ReadOnlySpan<byte> utf8)
    {
        const int MaxStackLength = TinyhandConstants.StackallocThreshold;
        const int MaxPooledLength = 64 * 1024;

        if (utf8.Length > MaxPooledLength)
        {
            return Encoding.UTF8.GetString(utf8);
        }

        // The text is decoded in one pass on the stack, or in a pooled array, and then copied; the decoder of the runtime reads the text twice to count the characters first.
        // Each UTF-8 byte produces at most one UTF-16 code unit, including the replacement of invalid bytes. The vector loop below stores 8 characters for 5.
        char[]? pooled = null;
        Span<char> characters = utf8.Length <= MaxStackLength ? stackalloc char[MaxStackLength + 8] : (pooled = ArrayPool<char>.Shared.Rent(utf8.Length + 8));
        ref var source = ref MemoryMarshal.GetReference(utf8);
        ref var destination = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(characters));
        var position = 0;
        var count = 0;
        if (utf8.Length != 0 && (uint)(source - 0xC2) <= 0xEF - 0xC2)
        {
            // Text that starts with a character of 2 or 3 bytes, such as Russian or Japanese text, usually consists of such characters and a few ASCII characters.
            // A character of 4 bytes, or one that is not valid, is left to the decoder of the runtime together with the rest of the text.
            while (true)
            {
                if (Ssse3.IsSupported)
                {
                    // 5 characters of 3 bytes, or 8 characters of 2 bytes, at a time.
                    // The first bytes 0xE0 and 0xED are not decoded here, because not every second byte is valid after them.
                    const byte X = 0xFF;
                    while (position + Vector128<byte>.Count <= utf8.Length)
                    {
                        var bytes = Vector128.LoadUnsafe(ref source, (nuint)position);
                        var kinds = bytes & Vector128.Create(0xF0, 0xC0, 0xC0, 0xF0, 0xC0, 0xC0, 0xF0, 0xC0, 0xC0, 0xF0, 0xC0, 0xC0, 0xF0, 0xC0, 0xC0, 0x00);
                        var first = bytes | Vector128.Create(0x00, X, X, 0x00, X, X, 0x00, X, X, 0x00, X, X, 0x00, X, X, X);
                        if (kinds == Vector128.Create(0xE0, 0x80, 0x80, 0xE0, 0x80, 0x80, 0xE0, 0x80, 0x80, 0xE0, 0x80, 0x80, 0xE0, 0x80, 0x80, 0x00) &&
                            (Vector128.Equals(first, Vector128.Create((byte)0xE0)) | Vector128.Equals(first, Vector128.Create((byte)0xED))) == Vector128<byte>.Zero)
                        {
                            // 1110aaaa 10bbbbbb 10cccccc -> aaaabbbb bbcccccc
                            var upper = Ssse3.Shuffle(bytes, Vector128.Create(X, 0, X, 3, X, 6, X, 9, X, 12, X, X, X, X, X, X)).AsUInt16(); // aaaa in bits 8 to 11
                            var lower = Ssse3.Shuffle(bytes, Vector128.Create(2, 1, 5, 4, 8, 7, 11, 10, 14, 13, X, X, X, X, X, X)).AsUInt16(); // bbbbbb in bits 8 to 13, cccccc in bits 0 to 5
                            var decoded = (upper << 4) | ((lower >> 2) & Vector128.Create((ushort)0x0FC0)) | (lower & Vector128.Create((ushort)0x003F));
                            decoded.StoreUnsafe(ref destination, (nuint)count);
                            position += 15;
                            count += 5;
                            continue;
                        }

                        // 110aaaaa 10bbbbbb -> 00000aaa aabbbbbb. The first byte is the lower byte of a 16-bit value, and it is 0xC2 or more (bits 1 to 4 are not zero).
                        var pairs = bytes.AsUInt16();
                        if ((pairs & Vector128.Create((ushort)0xC0E0)) != Vector128.Create((ushort)0x80C0) ||
                            Vector128.EqualsAny(pairs & Vector128.Create((ushort)0x001E), Vector128<ushort>.Zero))
                        {
                            break;
                        }

                        (((pairs & Vector128.Create((ushort)0x001F)) << 6) | ((pairs >> 8) & Vector128.Create((ushort)0x003F))).StoreUnsafe(ref destination, (nuint)count);
                        position += 16;
                        count += 8;
                    }
                }

                if (source < 0xE0 && position + Vector128<byte>.Count <= utf8.Length)
                {// Text of 2 bytes per character has a space after every few characters. The decoder of the runtime is faster for such a mixture.
                    goto Runtime;
                }

                // Up to 8 characters one by one: the end of the text, or characters of different kinds. Then the loop above is tried again.
                var limit = count + 8;
                while (true)
                {
                    if (position >= utf8.Length)
                    {
                        goto Done;
                    }

                    if (count >= limit)
                    {
                        break;
                    }

                    uint b0 = Unsafe.Add(ref source, position);
                    if (b0 < 0x80)
                    {
                        if (BitConverter.IsLittleEndian && position + sizeof(ulong) <= utf8.Length)
                        {// 8 ASCII characters at once, such as a word or a number between Japanese characters.
                            var block = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, position));
                            if ((block & 0x8080_8080_8080_8080) == 0)
                            {
                                Vector128.WidenLower(Vector128.CreateScalarUnsafe(block).AsByte()).StoreUnsafe(ref destination, (nuint)count);
                                count += sizeof(ulong);
                                position += sizeof(ulong);
                                continue;
                            }
                        }

                        Unsafe.Add(ref destination, count++) = (ushort)b0;
                        position++;
                        continue;
                    }

                    uint b1;
                    if (b0 < 0xE0)
                    {// 2 bytes. 0x80 to 0xC1 are not valid as the first byte.
                        if (b0 < 0xC2 || position + 2 > utf8.Length)
                        {
                            goto Runtime;
                        }

                        b1 = Unsafe.Add(ref source, position + 1);
                        if ((b1 & 0xC0) != 0x80)
                        {
                            goto Runtime;
                        }

                        Unsafe.Add(ref destination, count++) = (ushort)(((b0 & 0x1F) << 6) | (b1 & 0x3F));
                        position += 2;
                        continue;
                    }

                    if (position + 3 > utf8.Length)
                    {
                        goto Runtime;
                    }

                    b1 = Unsafe.Add(ref source, position + 1);
                    uint b2 = Unsafe.Add(ref source, position + 2);
                    var c = ((b0 & 0x0F) << 12) | ((b1 & 0x3F) << 6) | (b2 & 0x3F);
                    if ((b0 & 0xF0) != 0xE0 || (b1 & 0xC0) != 0x80 || (b2 & 0xC0) != 0x80 || c < 0x800 || c - 0xD800 < 0x800)
                    {// Another kind of character, an overlong form, or a surrogate.
                        goto Runtime;
                    }

                    Unsafe.Add(ref destination, count++) = (ushort)c;
                    position += 3;
                }
            }
        }

    Runtime:
        Utf8.ToUtf16(utf8.Slice(position), characters.Slice(count), out _, out var written);
        count += written;

    Done:
        var text = new string(characters.Slice(0, count));
        if (pooled is not null)
        {
            ArrayPool<char>.Shared.Return(pooled);
        }

        return text;
    }

    /// <summary>
    /// Determines whether 1 to 32 bytes are ASCII text. The first and the last part overlap unless they cover the text exactly.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsShortAscii(ReadOnlySpan<byte> utf8)
    {
        ref var source = ref MemoryMarshal.GetReference(utf8);
        var length = utf8.Length;
        if (length >= 16)
        {
            var bytes = Vector128.LoadUnsafe(ref source) | Vector128.LoadUnsafe(ref source, (nuint)(length - 16));
            return (bytes & Vector128.Create((byte)0x80)) == Vector128<byte>.Zero;
        }
        else if (length >= 8)
        {
            var bytes = Unsafe.ReadUnaligned<ulong>(ref source) | Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, length - 8));
            return (bytes & 0x8080_8080_8080_8080) == 0;
        }
        else if (length >= 4)
        {
            var bytes = Unsafe.ReadUnaligned<uint>(ref source) | Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, length - 4));
            return (bytes & 0x8080_8080) == 0;
        }
        else
        {// 1 to 3 bytes: the first, the middle and the last one.
            return ((source | Unsafe.Add(ref source, length >> 1) | Unsafe.Add(ref source, length - 1)) & 0x80) == 0;
        }
    }

    /// <summary>
    /// Converts 1 to 32 bytes of ASCII text to characters. The first and the last part overlap unless they cover the text exactly.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WidenShortAscii(ReadOnlySpan<byte> ascii, Span<char> characters)
    {
        ref var source = ref MemoryMarshal.GetReference(ascii);
        ref var destination = ref Unsafe.As<char, ushort>(ref MemoryMarshal.GetReference(characters));
        var length = ascii.Length;
        if (length >= 16)
        {
            var (first8, second8) = Vector128.Widen(Vector128.LoadUnsafe(ref source));
            var (third8, last8) = Vector128.Widen(Vector128.LoadUnsafe(ref source, (nuint)(length - 16)));
            first8.StoreUnsafe(ref destination);
            second8.StoreUnsafe(ref destination, 8);
            third8.StoreUnsafe(ref destination, (nuint)(length - 16));
            last8.StoreUnsafe(ref destination, (nuint)(length - 8));
        }
        else if (length >= 8)
        {
            var first = Unsafe.ReadUnaligned<ulong>(ref source);
            var last = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, length - 8));
            var (first8, last8) = Vector128.Widen(Vector128.Create(first, last).AsByte());
            first8.StoreUnsafe(ref destination);
            last8.StoreUnsafe(ref destination, (nuint)(length - 8));
        }
        else if (length >= 4)
        {
            var first = Unsafe.ReadUnaligned<uint>(ref source);
            var last = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, length - 4));
            var wide = Vector128.WidenLower(Vector128.CreateScalarUnsafe(first | ((ulong)last << 32)).AsByte()).AsUInt64();
            Unsafe.WriteUnaligned(ref Unsafe.As<ushort, byte>(ref destination), wide.ToScalar());
            Unsafe.WriteUnaligned(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref destination, length - 4)), wide.GetElement(1));
        }
        else
        {// 1 to 3 bytes: the first, the middle and the last one.
            destination = source;
            Unsafe.Add(ref destination, length >> 1) = Unsafe.Add(ref source, length >> 1);
            Unsafe.Add(ref destination, length - 1) = Unsafe.Add(ref source, length - 1);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AdvanceUnchecked(int count)
    {// The caller checks that the bytes are available.
        this.remaining -= count;
        this.b = ref Unsafe.Add(ref this.b, count);
    }

    private readonly void ValidateStringPayload(scoped ReadOnlySpan<byte> span)
    {
        if (this.validateStringValues && !Utf8.IsValid(span))
        {
            throw new TinyhandException("The string or identifier contains invalid UTF-8.");
        }
    }

    private string? ReadStringSlow()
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
        var value = CreateString(span);
        return value;
    }

    /// <summary>
    /// Parses the next value, which must be a string, as a date and time. A date is short, so the text is converted on the stack.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    [SkipLocalsInit]
    private DateTime ReadDateTimeFromString()
    {// A string without an offset is UTC, so the result does not depend on the local time zone.
        const DateTimeStyles Styles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
        const int MaxStackLength = 64;

        var utf8 = this.ReadStringSpan();
        if (utf8.Length > MaxStackLength)
        {
            return DateTime.Parse(Encoding.UTF8.GetString(utf8), CultureInfo.InvariantCulture, Styles);
        }

        // Each UTF-8 byte produces at most one UTF-16 code unit, including the replacement of invalid bytes.
        Span<char> chars = stackalloc char[MaxStackLength];
        var written = Encoding.UTF8.GetChars(utf8, chars);
        return DateTime.Parse(chars.Slice(0, written), CultureInfo.InvariantCulture, Styles);
    }

    /// <summary>
    /// Reads the next value if it is a complete string of less than 32 bytes, which is the most frequent case.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryReadFixStringSpan(out ReadOnlySpan<byte> span)
    {
        if (this.remaining > 0)
        {
            var code = this.b;
            var length = code & 0x1f;
            if ((code & 0xe0) == MessagePackCode.MinFixStr && length < this.remaining)
            {
                this.ReservePayload(length, true);
                span = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.Add(ref this.b, 1), length);
                this.remaining -= length + 1;
                this.b = ref Unsafe.Add(ref this.b, length + 1);
                this.ValidateStringPayload(span);
                return true;
            }
        }

        span = default;
        return false;
    }

    /// <summary>
    /// Reads the header of an array with less than 16 elements, which is the most frequent case, if the remaining data can contain the elements.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryReadFixArrayHeader(out int count)
    {
        if (this.remaining > 0)
        {
            count = this.b - MessagePackCode.MinFixArray;
            if ((uint)count <= 0xF && count < this.remaining)
            {
                this.AdvanceUnchecked(1);
                this.ReserveCollection(count, false);
                return true;
            }
        }

        count = 0;
        return false;
    }

    /// <summary>
    /// Reads the header of a map with less than 16 pairs, which is the most frequent case, if the remaining data can contain the pairs.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryReadFixMapHeader(out int count)
    {
        if (this.remaining > 0)
        {
            count = this.b - MessagePackCode.MinFixMap;
            if ((uint)count <= 0xF && (count * 2) < this.remaining)
            {
                this.AdvanceUnchecked(1);
                this.ReserveCollection(count, true);
                return true;
            }
        }

        count = 0;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ReadArrayHeaderSlow()
    {
        ThrowInsufficientBufferUnless(this.TryReadArrayHeader(out int count));

        // Protect against corrupted or mischievious data that may lead to allocating way too much memory.
        // We allow for each primitive to be the minimal 1 byte in size.
        // Formatters that know each element is larger can optionally add a stronger check.
        ThrowInsufficientBufferUnless((uint)count <= (uint)this.Remaining);

        return count;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ReadMapHeaderSlow()
    {
        ThrowInsufficientBufferUnless(this.TryReadMapHeader(out int count));

        // Protect against corrupted or mischievious data that may lead to allocating way too much memory.
        // We allow for each primitive to be the minimal 1 byte in size, and we have a key=value map, so that's 2 bytes.
        // Formatters that know each element is larger can optionally add a stronger check.
        ThrowInsufficientBufferUnless((uint)count <= (uint)this.remaining / 2);

        return count;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ReadMapHeaderOrEmptyArraySlow()
    {
        ThrowInsufficientBufferUnless(this.TryReadMapHeaderOrEmptyArray(out int count));

        // Protect against corrupted or mischievious data that may lead to allocating way too much memory.
        // We allow for each primitive to be the minimal 1 byte in size, and we have a key=value map, so that's 2 bytes.
        // Formatters that know each element is larger can optionally add a stronger check.
        ThrowInsufficientBufferUnless((uint)count <= (uint)this.remaining / 2);

        return count;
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

        this.AdvanceUnchecked(length);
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryReadBinHeader(out int length)
    {
        if (!this.TryReadBinHeaderCore(out length))
        {
            return false;
        }

        this.ReservePayload(length, false);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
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
    /// Reads the memory of an unmanaged value without a header, in the byte order of the computer. It is the counterpart of <see cref="TinyhandWriter.WriteUnsafe{T}(T)"/>.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <returns>The value.</returns>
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
    /// Attempts to read the memory of an unmanaged value without a header, in the byte order of the computer.
    /// </summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
    public bool TryReadUnsafe<T>(out T value)
        where T : unmanaged
        => this.TryRead<T>(out value);

    /// <summary>
    /// Attempts to read one byte without decoding it.
    /// </summary>
    /// <param name="code">The byte.</param>
    /// <returns><see langword="true"/> if the byte was read; <see langword="false"/> if there is no more data.</returns>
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
    /// Attempts to read one byte without decoding it.
    /// </summary>
    /// <param name="value">The byte.</param>
    /// <returns><see langword="true"/> if the byte was read; <see langword="false"/> if there is no more data.</returns>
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
    /// Attempts to read a <see cref="short"/> without a header, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
    public bool TryReadBigEndian(out short value)
    {
        if (!BitConverter.IsLittleEndian)
        {
            return this.TryRead(out value);
        }

        return this.TryReadReverseEndianness(out value);
    }

    /// <summary>
    /// Attempts to read <see cref="short"/> data without a header, and reverses the byte order. To read big-endian data on every computer, use <see cref="TryReadBigEndian(out short)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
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
    /// Attempts to read a <see cref="ushort"/> without a header, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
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
    /// Attempts to read a <see cref="int"/> without a header, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
    public bool TryReadBigEndian(out int value)
    {
        if (!BitConverter.IsLittleEndian)
        {
            return this.TryRead(out value);
        }

        return this.TryReadReverseEndianness(out value);
    }

    /// <summary>
    /// Attempts to read <see cref="int"/> data without a header, and reverses the byte order. To read big-endian data on every computer, use <see cref="TryReadBigEndian(out int)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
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
    /// Attempts to read a <see cref="uint"/> without a header, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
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
    /// Attempts to read a <see cref="long"/> without a header, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
    public bool TryReadBigEndian(out long value)
    {
        if (!BitConverter.IsLittleEndian)
        {
            return this.TryRead(out value);
        }

        return this.TryReadReverseEndianness(out value);
    }

    /// <summary>
    /// Attempts to read <see cref="long"/> data without a header, and reverses the byte order. To read big-endian data on every computer, use <see cref="TryReadBigEndian(out long)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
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
    /// Attempts to read a <see cref="ulong"/> without a header, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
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
    /// Attempts to read a <see cref="Int128"/> without a header, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
    public bool TryReadBigEndian(out Int128 value)
    {
        if (!BitConverter.IsLittleEndian)
        {
            return this.TryRead(out value);
        }

        return this.TryReadReverseEndianness(out value);
    }

    /// <summary>
    /// Attempts to read <see cref="Int128"/> data without a header, and reverses the byte order. To read big-endian data on every computer, use <see cref="TryReadBigEndian(out Int128)"/>.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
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
    /// Attempts to read a <see cref="UInt128"/> without a header, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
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
    /// Attempts to read a <see cref="float"/> without a header, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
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
    /// Attempts to read a <see cref="double"/> without a header, in big-endian byte order.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if there is not enough data. The reader does not move in this case.</returns>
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
    /// Reads an integer of any size as an <see cref="Int128"/>. A string that contains a decimal integer is accepted too.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The value is outside the range of the type. If it is a string, a <see cref="TinyhandUnexpectedCodeException"/> is thrown instead.</exception>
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
    /// Reads an integer of any size as a <see cref="UInt128"/>. A string that contains a decimal integer is accepted too.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The value is outside the range of the type. If it is a string, a <see cref="TinyhandUnexpectedCodeException"/> is thrown instead.</exception>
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
