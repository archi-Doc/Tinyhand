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

        return this.ReadUInt8Slow();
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

        return this.ReadInt8Slow();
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
        }

        return this.ReadUInt16Slow();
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

            // The writer encodes a positive value as an unsigned integer.
            if (code == MessagePackCode.UInt16 && this.remaining >= 3)
            {
                var value = this.PeekIntegerUInt16();
                if (value <= (ushort)short.MaxValue)
                {
                    this.AdvanceUnchecked(3);
                    return (short)value;
                }
            }
        }

        return this.ReadInt16Slow();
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
        }

        return this.ReadUInt32Slow();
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

            // The writer encodes a positive value as an unsigned integer. 16 bits is the most frequent of the remaining sizes.
            if (code == MessagePackCode.UInt16 && this.remaining >= 3)
            {
                var value = this.PeekIntegerUInt16();
                this.AdvanceUnchecked(3);
                return value;
            }
        }

        return this.ReadInt32Slow();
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

            if (code == MessagePackCode.UInt64 && this.remaining >= 9)
            {
                var value = this.PeekIntegerUInt64();
                this.AdvanceUnchecked(9);
                return value;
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

            // The writer encodes a positive value as an unsigned integer. 64 bits is the typical size of a time or an identifier.
            if (code == MessagePackCode.UInt64 && this.remaining >= 9)
            {
                var value = this.PeekIntegerUInt64();
                if (value <= long.MaxValue)
                {
                    this.AdvanceUnchecked(9);
                    return (long)value;
                }
            }
        }

        return this.ReadInt64Slow();
    }

    /// <summary>
    /// Reads the next value if it is an integer that is not negative.
    /// </summary>
    /// <param name="value">The value, or zero if the method returns false.</param>
    /// <returns><see langword="true"/> if the value was read; <see langword="false"/> if the next value is not such an integer, or the data ends too early. The reader does not move in this case.</returns>
    public bool TryReadUInt64(out ulong value)
    {
        var reader = this;
        value = default;
        if (!reader.TryRead(out byte code))
        {
            return false;
        }

        if (code <= MessagePackCode.MaxFixInt)
        {
            value = code;
        }
        else
        {
            switch (code)
            {
                case MessagePackCode.UInt8:
                    if (!reader.TryRead(out byte u8))
                    {
                        return false;
                    }

                    value = u8;
                    break;
                case MessagePackCode.UInt16:
                    if (!reader.TryReadBigEndian(out ushort u16))
                    {
                        return false;
                    }

                    value = u16;
                    break;
                case MessagePackCode.UInt32:
                    if (!reader.TryReadBigEndian(out uint u32))
                    {
                        return false;
                    }

                    value = u32;
                    break;
                case MessagePackCode.UInt64:
                    if (!reader.TryReadBigEndian(out value))
                    {
                        return false;
                    }

                    break;
                case MessagePackCode.Int8:
                    if (!reader.TryRead(out sbyte i8) || i8 < 0)
                    {
                        return false;
                    }

                    value = (ulong)i8;
                    break;
                case MessagePackCode.Int16:
                    if (!reader.TryReadBigEndian(out short i16) || i16 < 0)
                    {
                        return false;
                    }

                    value = (ulong)i16;
                    break;
                case MessagePackCode.Int32:
                    if (!reader.TryReadBigEndian(out int i32) || i32 < 0)
                    {
                        return false;
                    }

                    value = (ulong)i32;
                    break;
                case MessagePackCode.Int64:
                    if (!reader.TryReadBigEndian(out long i64) || i64 < 0)
                    {
                        return false;
                    }

                    value = (ulong)i64;
                    break;
                default:
                    return false;
            }
        }

        this = reader;
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private byte ReadUInt8Slow()
    {
        var code = this.ReadUnsafe<byte>();

        // The eight consecutive integer codes form a dense jump table.
        switch (code)
        {
            case MessagePackCode.UInt8:
                return checked((byte)this.ReadUnsafe<byte>());
            case MessagePackCode.UInt16:
                return checked((byte)this.ReadIntegerUInt16());
            case MessagePackCode.UInt32:
                return checked((byte)this.ReadIntegerUInt32());
            case MessagePackCode.UInt64:
                return checked((byte)this.ReadIntegerUInt64());
            case MessagePackCode.Int8:
                return checked((byte)this.ReadUnsafe<sbyte>());
            case MessagePackCode.Int16:
                return checked((byte)this.ReadIntegerInt16());
            case MessagePackCode.Int32:
                return checked((byte)this.ReadIntegerInt32());
            case MessagePackCode.Int64:
                return checked((byte)this.ReadIntegerInt64());
            default:
                if (code >= MessagePackCode.MinNegativeFixInt)
                {
                    throw new OverflowException();
                }

                throw ThrowInvalidCode(code, MessagePackType.Integer);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private sbyte ReadInt8Slow()
    {
        var code = this.ReadUnsafe<byte>();

        // The eight consecutive integer codes form a dense jump table.
        switch (code)
        {
            case MessagePackCode.UInt8:
                return checked((sbyte)this.ReadUnsafe<byte>());
            case MessagePackCode.UInt16:
                return checked((sbyte)this.ReadIntegerUInt16());
            case MessagePackCode.UInt32:
                return checked((sbyte)this.ReadIntegerUInt32());
            case MessagePackCode.UInt64:
                return checked((sbyte)this.ReadIntegerUInt64());
            case MessagePackCode.Int8:
                return checked((sbyte)this.ReadUnsafe<sbyte>());
            case MessagePackCode.Int16:
                return checked((sbyte)this.ReadIntegerInt16());
            case MessagePackCode.Int32:
                return checked((sbyte)this.ReadIntegerInt32());
            case MessagePackCode.Int64:
                return checked((sbyte)this.ReadIntegerInt64());
            default:
                throw ThrowInvalidCode(code, MessagePackType.Integer);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private ushort ReadUInt16Slow()
    {
        var code = this.ReadUnsafe<byte>();

        // The eight consecutive integer codes form a dense jump table.
        switch (code)
        {
            case MessagePackCode.UInt8:
                return checked((ushort)this.ReadUnsafe<byte>());
            case MessagePackCode.UInt16:
                return checked((ushort)this.ReadIntegerUInt16());
            case MessagePackCode.UInt32:
                return checked((ushort)this.ReadIntegerUInt32());
            case MessagePackCode.UInt64:
                return checked((ushort)this.ReadIntegerUInt64());
            case MessagePackCode.Int8:
                return checked((ushort)this.ReadUnsafe<sbyte>());
            case MessagePackCode.Int16:
                return checked((ushort)this.ReadIntegerInt16());
            case MessagePackCode.Int32:
                return checked((ushort)this.ReadIntegerInt32());
            case MessagePackCode.Int64:
                return checked((ushort)this.ReadIntegerInt64());
            default:
                if (code >= MessagePackCode.MinNegativeFixInt)
                {
                    throw new OverflowException();
                }

                throw ThrowInvalidCode(code, MessagePackType.Integer);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private short ReadInt16Slow()
    {
        var code = this.ReadUnsafe<byte>();

        // The eight consecutive integer codes form a dense jump table.
        switch (code)
        {
            case MessagePackCode.UInt8:
                return checked((short)this.ReadUnsafe<byte>());
            case MessagePackCode.UInt16:
                return checked((short)this.ReadIntegerUInt16());
            case MessagePackCode.UInt32:
                return checked((short)this.ReadIntegerUInt32());
            case MessagePackCode.UInt64:
                return checked((short)this.ReadIntegerUInt64());
            case MessagePackCode.Int8:
                return checked((short)this.ReadUnsafe<sbyte>());
            case MessagePackCode.Int16:
                return checked((short)this.ReadIntegerInt16());
            case MessagePackCode.Int32:
                return checked((short)this.ReadIntegerInt32());
            case MessagePackCode.Int64:
                return checked((short)this.ReadIntegerInt64());
            default:
                throw ThrowInvalidCode(code, MessagePackType.Integer);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private uint ReadUInt32Slow()
    {
        var code = this.ReadUnsafe<byte>();

        // The eight consecutive integer codes form a dense jump table.
        switch (code)
        {
            case MessagePackCode.UInt8:
                return checked((uint)this.ReadUnsafe<byte>());
            case MessagePackCode.UInt16:
                return checked((uint)this.ReadIntegerUInt16());
            case MessagePackCode.UInt32:
                return checked((uint)this.ReadIntegerUInt32());
            case MessagePackCode.UInt64:
                return checked((uint)this.ReadIntegerUInt64());
            case MessagePackCode.Int8:
                return checked((uint)this.ReadUnsafe<sbyte>());
            case MessagePackCode.Int16:
                return checked((uint)this.ReadIntegerInt16());
            case MessagePackCode.Int32:
                return checked((uint)this.ReadIntegerInt32());
            case MessagePackCode.Int64:
                return checked((uint)this.ReadIntegerInt64());
            default:
                if (code >= MessagePackCode.MinNegativeFixInt)
                {
                    throw new OverflowException();
                }

                throw ThrowInvalidCode(code, MessagePackType.Integer);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private int ReadInt32Slow()
    {
        var code = this.ReadUnsafe<byte>();

        // The eight consecutive integer codes form a dense jump table.
        switch (code)
        {
            case MessagePackCode.UInt8:
                return checked((int)this.ReadUnsafe<byte>());
            case MessagePackCode.UInt16:
                return checked((int)this.ReadIntegerUInt16());
            case MessagePackCode.UInt32:
                return checked((int)this.ReadIntegerUInt32());
            case MessagePackCode.UInt64:
                return checked((int)this.ReadIntegerUInt64());
            case MessagePackCode.Int8:
                return checked((int)this.ReadUnsafe<sbyte>());
            case MessagePackCode.Int16:
                return checked((int)this.ReadIntegerInt16());
            case MessagePackCode.Int32:
                return checked((int)this.ReadIntegerInt32());
            case MessagePackCode.Int64:
                return checked((int)this.ReadIntegerInt64());
            default:
                throw ThrowInvalidCode(code, MessagePackType.Integer);
        }
    }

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
