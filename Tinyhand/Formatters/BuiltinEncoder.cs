// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Tinyhand.IO;

namespace Tinyhand.Formatters;

/// <summary>
/// Encodes the elements of arrays and lists. The result is the same as that of <see cref="TinyhandWriter"/>, but the space is checked once for many elements.<br/>
/// The caller must provide the maximum number of bytes for each value, and each method returns the position following the written bytes.
/// </summary>
internal static class BuiltinEncoder
{
    /// <summary>
    /// Encodes a value (2 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, byte value)
    {
        if (value <= MessagePackRange.MaxFixPositiveInt)
        {
            destination = value;
            return ref Unsafe.Add(ref destination, 1);
        }

        destination = MessagePackCode.UInt8;
        Unsafe.Add(ref destination, 1) = value;
        return ref Unsafe.Add(ref destination, 2);
    }

    /// <summary>
    /// Encodes a value (2 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, sbyte value)
    {
        if (value >= MessagePackRange.MinFixNegativeInt)
        {
            destination = unchecked((byte)value);
            return ref Unsafe.Add(ref destination, 1);
        }

        destination = MessagePackCode.Int8;
        Unsafe.Add(ref destination, 1) = unchecked((byte)value);
        return ref Unsafe.Add(ref destination, 2);
    }

    /// <summary>
    /// Encodes a value (3 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, ushort value)
    {
        if (value <= MessagePackRange.MaxFixPositiveInt)
        {
            destination = unchecked((byte)value);
            return ref Unsafe.Add(ref destination, 1);
        }
        else if (value <= byte.MaxValue)
        {
            destination = MessagePackCode.UInt8;
            Unsafe.Add(ref destination, 1) = unchecked((byte)value);
            return ref Unsafe.Add(ref destination, 2);
        }

        destination = MessagePackCode.UInt16;
        WriteBigEndian(ref Unsafe.Add(ref destination, 1), value);
        return ref Unsafe.Add(ref destination, 3);
    }

    /// <summary>
    /// Encodes a value (3 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, char value) => ref Write(ref destination, (ushort)value);

    /// <summary>
    /// Encodes a value (3 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, short value)
    {
        if (value >= 0)
        {
            return ref Write(ref destination, (ushort)value);
        }
        else if (value >= sbyte.MinValue)
        {
            return ref Write(ref destination, (sbyte)value);
        }

        destination = MessagePackCode.Int16;
        WriteBigEndian(ref Unsafe.Add(ref destination, 1), unchecked((ushort)value));
        return ref Unsafe.Add(ref destination, 3);
    }

    /// <summary>
    /// Encodes a value (5 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, uint value)
    {
        if (value <= ushort.MaxValue)
        {
            return ref Write(ref destination, (ushort)value);
        }

        destination = MessagePackCode.UInt32;
        WriteBigEndian(ref Unsafe.Add(ref destination, 1), value);
        return ref Unsafe.Add(ref destination, 5);
    }

    /// <summary>
    /// Encodes a value (5 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, int value)
    {
        if (value >= 0)
        {
            return ref Write(ref destination, (uint)value);
        }
        else if (value >= short.MinValue)
        {
            return ref Write(ref destination, (short)value);
        }

        destination = MessagePackCode.Int32;
        WriteBigEndian(ref Unsafe.Add(ref destination, 1), unchecked((uint)value));
        return ref Unsafe.Add(ref destination, 5);
    }

    /// <summary>
    /// Encodes a value (9 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, ulong value)
    {
        if (value <= uint.MaxValue)
        {
            return ref Write(ref destination, (uint)value);
        }

        destination = MessagePackCode.UInt64;
        WriteBigEndian(ref Unsafe.Add(ref destination, 1), value);
        return ref Unsafe.Add(ref destination, 9);
    }

    /// <summary>
    /// Encodes a value (9 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, long value)
    {
        if (value >= 0)
        {
            return ref Write(ref destination, (ulong)value);
        }
        else if (value >= int.MinValue)
        {
            return ref Write(ref destination, (int)value);
        }

        destination = MessagePackCode.Int64;
        WriteBigEndian(ref Unsafe.Add(ref destination, 1), unchecked((ulong)value));
        return ref Unsafe.Add(ref destination, 9);
    }

    /// <summary>
    /// Encodes a value (5 bytes).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, float value)
    {
        destination = MessagePackCode.Float32;
        WriteBigEndian(ref Unsafe.Add(ref destination, 1), BitConverter.SingleToUInt32Bits(value));
        return ref Unsafe.Add(ref destination, 5);
    }

    /// <summary>
    /// Encodes a value (9 bytes).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, double value)
    {
        destination = MessagePackCode.Float64;
        WriteBigEndian(ref Unsafe.Add(ref destination, 1), BitConverter.DoubleToUInt64Bits(value));
        return ref Unsafe.Add(ref destination, 9);
    }

    /// <summary>
    /// Encodes a value (1 byte).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, bool value)
    {
        destination = value ? MessagePackCode.True : MessagePackCode.False;
        return ref Unsafe.Add(ref destination, 1);
    }

    /// <summary>
    /// Encodes a value (10 bytes).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, DateTime value)
    {
        destination = MessagePackCode.FixExt8;
        Unsafe.Add(ref destination, 1) = MessagePackExtensionCodes.DateTime;
        WriteBigEndian(ref Unsafe.Add(ref destination, 2), unchecked((ulong)value.ToBinary()));
        return ref Unsafe.Add(ref destination, 10);
    }

    /// <summary>
    /// Encodes a value (18 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, Int128 value)
    {
        var bits = unchecked((UInt128)value);
        var lower = unchecked((long)(ulong)bits);
        if ((ulong)(bits >> 64) == unchecked((ulong)(lower >> 63)))
        {// The upper half is the sign extension of the lower half.
            return ref Write(ref destination, lower);
        }

        return ref WriteExtension(ref destination, MessagePackExtensionCodes.Int128, bits);
    }

    /// <summary>
    /// Encodes a value (18 bytes or less).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    /// <returns>The position following the written bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ref byte Write(ref byte destination, UInt128 value)
    {
        if ((ulong)(value >> 64) == 0)
        {
            return ref Write(ref destination, unchecked((ulong)value));
        }

        return ref WriteExtension(ref destination, MessagePackExtensionCodes.UInt128, value);
    }

    /// <summary>
    /// Writes an extension value (18 bytes).
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="typeCode">The type code of the extension.</param>
    /// <param name="value">The content.</param>
    /// <returns>The position following the written bytes.</returns>
    internal static ref byte WriteExtension(ref byte destination, byte typeCode, UInt128 value)
    {
        destination = MessagePackCode.FixExt16;
        Unsafe.Add(ref destination, 1) = typeCode;
        WriteBigEndian(ref Unsafe.Add(ref destination, 2), (ulong)(value >> 64));
        WriteBigEndian(ref Unsafe.Add(ref destination, 10), unchecked((ulong)value));
        return ref Unsafe.Add(ref destination, 18);
    }

    /// <summary>
    /// Writes a value in big-endian byte order.
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteBigEndian(ref byte destination, ushort value)
        => Unsafe.WriteUnaligned(ref destination, BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value);

    /// <summary>
    /// Writes a value in big-endian byte order.
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteBigEndian(ref byte destination, uint value)
        => Unsafe.WriteUnaligned(ref destination, BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value);

    /// <summary>
    /// Writes a value in big-endian byte order.
    /// </summary>
    /// <param name="destination">The position to write to.</param>
    /// <param name="value">The value.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void WriteBigEndian(ref byte destination, ulong value)
        => Unsafe.WriteUnaligned(ref destination, BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value);
}
