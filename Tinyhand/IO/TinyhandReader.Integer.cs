// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Tinyhand.IO;

/// <content>
/// Provides integer-reading operations for the Tinyhand binary reader.
/// </content>
public ref partial struct TinyhandReader
{
    /// <summary>
    /// Reads an integer of any size as a <see cref="byte"/>.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The value is outside the range of the type.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte ReadUInt8()
    {
        if (this.remaining > 0)
        {
            var code = this.b;
            if (code <= MessagePackCode.MaxFixInt)
            {
                this.AdvanceUnchecked(1);
                return code;
            }

            if (code == MessagePackCode.UInt8 && this.remaining >= 2)
            {
                var value = Unsafe.Add(ref this.b, 1);
                this.AdvanceUnchecked(2);
                return value;
            }
        }

        return checked((byte)this.ReadUInt64Slow());
    }

    /// <summary>
    /// Reads an integer of any size as an <see cref="sbyte"/>.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The value is outside the range of the type.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public sbyte ReadInt8()
    {
        if (this.remaining > 0)
        {
            var code = this.b;
            // A signed comparison recognizes both positive and negative fixints.
            var fixint = unchecked((sbyte)code);
            if (fixint >= MessagePackRange.MinFixNegativeInt)
            {
                this.AdvanceUnchecked(1);
                return fixint;
            }

            if (code == MessagePackCode.Int8 && this.remaining >= 2)
            {
                var value = unchecked((sbyte)Unsafe.Add(ref this.b, 1));
                this.AdvanceUnchecked(2);
                return value;
            }
        }

        return checked((sbyte)this.ReadInt64Slow());
    }

    /// <summary>
    /// Reads an integer of any size as a <see cref="ushort"/>.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The value is outside the range of the type.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort ReadUInt16()
    {
        if (this.remaining > 0)
        {
            var code = this.b;
            if (code <= MessagePackCode.MaxFixInt)
            {
                this.AdvanceUnchecked(1);
                return code;
            }

            if (code == MessagePackCode.UInt16 && this.remaining >= 3)
            {
                var value = this.PeekIntegerUInt16();
                this.AdvanceUnchecked(3);
                return value;
            }

            if (code == MessagePackCode.UInt8 && this.remaining >= 2)
            {
                var value = Unsafe.Add(ref this.b, 1);
                this.AdvanceUnchecked(2);
                return value;
            }
        }

        return checked((ushort)this.ReadUInt64Slow());
    }

    /// <summary>
    /// Reads an integer of any size as a <see cref="short"/>.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The value is outside the range of the type.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public short ReadInt16()
    {
        if (this.remaining > 0)
        {
            var code = this.b;
            // A signed comparison recognizes both positive and negative fixints.
            var fixint = unchecked((sbyte)code);
            if (fixint >= MessagePackRange.MinFixNegativeInt)
            {
                this.AdvanceUnchecked(1);
                return fixint;
            }

            if (IsIntegerCode(code, MessagePackCode.UInt16) && this.remaining >= 3)
            {
                var value = this.PeekIntegerUInt16();
                if ((value >> 15) <= code - MessagePackCode.UInt16)
                {
                    this.AdvanceUnchecked(3);
                    return unchecked((short)value);
                }
            }

            if (IsIntegerCode(code, MessagePackCode.UInt8) && this.remaining >= 2)
            {
                return this.ReadInt8Payload(code);
            }
        }

        return checked((short)this.ReadInt64Slow());
    }

    /// <summary>
    /// Reads an integer of any size as a <see cref="uint"/>.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The value is outside the range of the type.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint ReadUInt32()
    {
        if (this.remaining > 0)
        {
            var code = this.b;
            if (code <= MessagePackCode.MaxFixInt)
            {
                this.AdvanceUnchecked(1);
                return code;
            }

            if (code == MessagePackCode.UInt32 && this.remaining >= 5)
            {
                var value = this.PeekIntegerUInt32();
                this.AdvanceUnchecked(5);
                return value;
            }

            if (code == MessagePackCode.UInt16 && this.remaining >= 3)
            {
                var value = this.PeekIntegerUInt16();
                this.AdvanceUnchecked(3);
                return value;
            }

            if (code == MessagePackCode.UInt8 && this.remaining >= 2)
            {
                var value = Unsafe.Add(ref this.b, 1);
                this.AdvanceUnchecked(2);
                return value;
            }
        }

        return checked((uint)this.ReadUInt64Slow());
    }

    /// <summary>
    /// Reads an integer of any size as an <see cref="int"/>.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The value is outside the range of the type.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadInt32()
    {
        if (this.remaining > 0)
        {
            var code = this.b;
            // A signed comparison recognizes both positive and negative fixints.
            var fixint = unchecked((sbyte)code);
            if (fixint >= MessagePackRange.MinFixNegativeInt)
            {
                this.AdvanceUnchecked(1);
                return fixint;
            }

            if (IsIntegerCode(code, MessagePackCode.UInt16) && this.remaining >= 3)
            {
                return this.ReadInt16Payload(code);
            }

            if (IsIntegerCode(code, MessagePackCode.UInt32) && this.remaining >= 5)
            {
                var value = this.PeekIntegerUInt32();
                if ((value >> 31) <= (uint)(code - MessagePackCode.UInt32))
                {
                    this.AdvanceUnchecked(5);
                    return unchecked((int)value);
                }
            }

            if (IsIntegerCode(code, MessagePackCode.UInt8) && this.remaining >= 2)
            {
                return this.ReadInt8Payload(code);
            }
        }

        return checked((int)this.ReadInt64Slow());
    }

    /// <summary>
    /// Reads an integer of any size as a <see cref="ulong"/>.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The value is outside the range of the type.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong ReadUInt64()
    {
        if (this.remaining > 0)
        {
            var code = this.b;
            if (code <= MessagePackCode.MaxFixInt)
            {
                this.AdvanceUnchecked(1);
                return code;
            }

            if (this.TryReadUInt64Payload(code, out var payload))
            {
                return payload;
            }
        }

        return this.ReadUInt64Slow();
    }

    /// <summary>
    /// Reads an integer of any size as a <see cref="long"/>.
    /// </summary>
    /// <returns>The value.</returns>
    /// <exception cref="OverflowException">The value is outside the range of the type.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public long ReadInt64()
    {
        if (this.remaining > 0)
        {
            var code = this.b;
            // A signed comparison recognizes both positive and negative fixints.
            var fixint = unchecked((sbyte)code);
            if (fixint >= MessagePackRange.MinFixNegativeInt)
            {
                this.AdvanceUnchecked(1);
                return fixint;
            }

            if (IsIntegerCode(code, MessagePackCode.UInt64) && this.remaining >= 9)
            {
                var value = this.PeekIntegerUInt64();
                if ((value >> 63) <= (uint)(code - MessagePackCode.UInt64))
                {
                    this.AdvanceUnchecked(9);
                    return unchecked((long)value);
                }
            }

            if (IsIntegerCode(code, MessagePackCode.UInt16) && this.remaining >= 3)
            {
                return this.ReadInt16Payload(code);
            }

            // A single load handles both remaining widths. Shift out any following bytes
            // before widening, using an arithmetic shift for signed values.
            if (this.remaining >= 5 && code is MessagePackCode.UInt8 or MessagePackCode.Int8 or MessagePackCode.UInt32 or MessagePackCode.Int32)
            {
                var size = FixedSizes[code];
                var bits = this.PeekIntegerUInt32();
                var shift = (5 - size) * 8;
                this.AdvanceUnchecked(size);
                return code < MessagePackCode.Int8 ? bits >> shift : unchecked((int)bits) >> shift;
            }
        }

        return this.ReadInt64Slow();
    }

    /// <summary>
    /// Reads the next value if it is an integer that is not negative.
    /// </summary>
    /// <param name="value">The value, or zero if the method returns false.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if the next value is not such an integer, or the data ends too early. The reader does not move in this case.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryReadUInt64(out ulong value)
    {
        if (this.remaining == 0)
        {
            value = default;
            return false;
        }

        var code = this.b;
        if (code <= MessagePackCode.MaxFixInt)
        {
            value = code;
            this.AdvanceUnchecked(1);
            return true;
        }

        return this.TryReadUInt64Payload(code, out value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsIntegerCode(byte code, byte unsignedCode)
    {
        // Signed and unsigned codes of the same width have offsets 4 and 0.
        // When reading that width as signed, comparing the high bit (0 or 1)
        // with this offset rejects only an unsigned value with its high bit set.
        return ((code - unsignedCode) & ~4) == 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryReadUInt64Payload(byte code, out ulong value)
    {
        if (code == MessagePackCode.UInt64 && this.remaining >= 9)
        {
            value = this.PeekIntegerUInt64();
            this.AdvanceUnchecked(9);
            return true;
        }

        value = default;
        if ((uint)(code - MessagePackCode.UInt8) > MessagePackCode.Int64 - MessagePackCode.UInt8)
        {
            return false;
        }

        var size = FixedSizes[code];
        if (this.remaining < size || (code >= MessagePackCode.Int8 && Unsafe.Add(ref this.b, 1) >= 0x80))
        {
            return false;
        }

        if (this.remaining >= 9)
        {
            // Discard the following bytes after a single big-endian load.
            value = this.PeekIntegerUInt64() >> ((9 - size) * 8);
            this.AdvanceUnchecked(size);
            return true;
        }

        // Close to the end, only payloads of 1, 2 or 4 bytes can fit.
        value = size switch
        {
            2 => Unsafe.Add(ref this.b, 1),
            3 => this.PeekIntegerUInt16(),
            _ => this.PeekIntegerUInt32(),
        };
        this.AdvanceUnchecked(size);
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private short ReadInt8Payload(byte code)
    {
        var value = Unsafe.Add(ref this.b, 1);
        this.AdvanceUnchecked(2);
        return code == MessagePackCode.UInt8 ? value : unchecked((sbyte)value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int ReadInt16Payload(byte code)
    {
        var value = this.PeekIntegerUInt16();
        this.AdvanceUnchecked(3);
        return code == MessagePackCode.UInt16 ? value : unchecked((short)value);
    }

    // Narrow readers also use these two paths for noncanonical widths and errors.
    // Read the whole payload before the checked cast so overflow consumes the encoded value.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private ulong ReadUInt64Slow()
    {
        var code = this.ReadUnsafe<byte>();

        // The eight consecutive integer codes form a dense jump table.
        switch (code)
        {
            case MessagePackCode.UInt8:
                return checked((ulong)this.ReadUnsafe<byte>());
            case MessagePackCode.UInt16:
                return checked((ulong)this.ReadIntegerUInt16());
            case MessagePackCode.UInt32:
                return checked((ulong)this.ReadIntegerUInt32());
            case MessagePackCode.UInt64:
                return checked((ulong)this.ReadIntegerUInt64());
            case MessagePackCode.Int8:
                return checked((ulong)this.ReadUnsafe<sbyte>());
            case MessagePackCode.Int16:
                return checked((ulong)this.ReadIntegerInt16());
            case MessagePackCode.Int32:
                return checked((ulong)this.ReadIntegerInt32());
            case MessagePackCode.Int64:
                return checked((ulong)this.ReadIntegerInt64());
            default:
                if (code >= MessagePackCode.MinNegativeFixInt)
                {
                    throw new OverflowException();
                }

                throw ThrowInvalidCode(code, MessagePackType.Integer);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private long ReadInt64Slow()
    {
        var code = this.ReadUnsafe<byte>();

        // The eight consecutive integer codes form a dense jump table.
        switch (code)
        {
            case MessagePackCode.UInt8:
                return checked((long)this.ReadUnsafe<byte>());
            case MessagePackCode.UInt16:
                return checked((long)this.ReadIntegerUInt16());
            case MessagePackCode.UInt32:
                return checked((long)this.ReadIntegerUInt32());
            case MessagePackCode.UInt64:
                return checked((long)this.ReadIntegerUInt64());
            case MessagePackCode.Int8:
                return checked((long)this.ReadUnsafe<sbyte>());
            case MessagePackCode.Int16:
                return checked((long)this.ReadIntegerInt16());
            case MessagePackCode.Int32:
                return checked((long)this.ReadIntegerInt32());
            case MessagePackCode.Int64:
                return checked((long)this.ReadIntegerInt64());
            default:
                throw ThrowInvalidCode(code, MessagePackType.Integer);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly ushort PeekIntegerUInt16()
    {// The caller checks that the code and the content are available.
        var value = Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref this.b, 1));
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly uint PeekIntegerUInt32()
    {// The caller checks that the code and the content are available.
        var value = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref this.b, 1));
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly ulong PeekIntegerUInt64()
    {// The caller checks that the code and the content are available.
        var value = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref this.b, 1));
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ushort ReadIntegerUInt16()
    {
        var value = this.ReadUnsafe<ushort>();
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private short ReadIntegerInt16()
    {
        var value = this.ReadUnsafe<short>();
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ReadIntegerUInt32()
    {
        var value = this.ReadUnsafe<uint>();
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int ReadIntegerInt32()
    {
        var value = this.ReadUnsafe<int>();
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ulong ReadIntegerUInt64()
    {
        var value = this.ReadUnsafe<ulong>();
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private long ReadIntegerInt64()
    {
        var value = this.ReadUnsafe<long>();
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }
}
