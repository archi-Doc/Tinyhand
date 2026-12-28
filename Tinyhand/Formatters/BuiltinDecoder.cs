// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Tinyhand.IO;

namespace Tinyhand.Formatters;

/// <summary>
/// Decodes the elements of arrays and lists. The result is the same as that of <see cref="TinyhandReader"/>, but the end of the data is not checked for each element.<br/>
/// The caller must make sure that the maximum number of bytes of a value can be read at the position. Each method returns the number of bytes read,
/// or 0 if the reader must read the value. That is a number in a form that the method does not decode (it decodes all forms that the writer uses for the type),
/// a number that is out of range, or a value of another type.
/// </summary>
/// <remarks>
/// A method must not read more bytes than its summary states, and every branch returns a constant:
/// the loops become several times slower if the next position is computed from the data.
/// </remarks>
internal static class BuiltinDecoder
{
    /// <summary>
    /// Decodes a value (2 bytes or less).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out byte value)
    {
        var code = source;
        if (code <= MessagePackCode.MaxFixInt)
        {
            value = code;
            return 1;
        }
        else if (code == MessagePackCode.UInt8)
        {
            value = Unsafe.Add(ref source, 1);
            return 2;
        }

        value = default;
        return 0;
    }

    /// <summary>
    /// Decodes a value (2 bytes or less).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out sbyte value)
    {
        var code = source;
        var fixint = unchecked((sbyte)code); // A signed comparison recognizes both positive and negative fixints.
        if (fixint >= MessagePackRange.MinFixNegativeInt)
        {
            value = fixint;
            return 1;
        }
        else if (code == MessagePackCode.Int8)
        {
            value = unchecked((sbyte)Unsafe.Add(ref source, 1));
            return 2;
        }

        value = default;
        return 0;
    }

    /// <summary>
    /// Decodes a value (3 bytes or less).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out ushort value)
    {
        var code = source;
        if (code <= MessagePackCode.MaxFixInt)
        {
            value = code;
            return 1;
        }
        else if (code == MessagePackCode.UInt16)
        {
            value = ReadUInt16(ref source);
            return 3;
        }
        else if (code == MessagePackCode.UInt8)
        {
            value = Unsafe.Add(ref source, 1);
            return 2;
        }

        value = default;
        return 0;
    }

    /// <summary>
    /// Decodes a value (3 bytes or less).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out char value)
    {
        var size = TryRead(ref source, out ushort number);
        value = (char)number;
        return size;
    }

    /// <summary>
    /// Decodes a value (3 bytes or less).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out short value)
    {
        var code = source;
        var fixint = unchecked((sbyte)code);
        if (fixint >= MessagePackRange.MinFixNegativeInt)
        {
            value = fixint;
            return 1;
        }
        else if (code == MessagePackCode.Int16)
        {
            value = unchecked((short)ReadUInt16(ref source));
            return 3;
        }
        else if (code == MessagePackCode.UInt16)
        {
            var number = ReadUInt16(ref source);
            if (number <= (ushort)short.MaxValue)
            {
                value = (short)number;
                return 3;
            }
        }
        else if (code == MessagePackCode.UInt8)
        {
            value = Unsafe.Add(ref source, 1);
            return 2;
        }
        else if (code == MessagePackCode.Int8)
        {
            value = unchecked((sbyte)Unsafe.Add(ref source, 1));
            return 2;
        }

        value = default;
        return 0;
    }

    /// <summary>
    /// Decodes a value (5 bytes or less).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out uint value)
    {
        var code = source;
        if (code <= MessagePackCode.MaxFixInt)
        {
            value = code;
            return 1;
        }
        else if (code == MessagePackCode.UInt32)
        {
            value = ReadUInt32(ref source);
            return 5;
        }
        else if (code == MessagePackCode.UInt16)
        {
            value = ReadUInt16(ref source);
            return 3;
        }
        else if (code == MessagePackCode.UInt8)
        {
            value = Unsafe.Add(ref source, 1);
            return 2;
        }

        value = default;
        return 0;
    }

    /// <summary>
    /// Decodes a value (5 bytes or less).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out int value)
    {
        var code = source;
        var fixint = unchecked((sbyte)code);
        if (fixint >= MessagePackRange.MinFixNegativeInt)
        {
            value = fixint;
            return 1;
        }
        else if (code == MessagePackCode.Int32)
        {
            value = unchecked((int)ReadUInt32(ref source));
            return 5;
        }
        else if (code == MessagePackCode.UInt32)
        {
            var number = ReadUInt32(ref source);
            if (number <= int.MaxValue)
            {
                value = (int)number;
                return 5;
            }
        }
        else if (code == MessagePackCode.UInt16)
        {
            value = ReadUInt16(ref source);
            return 3;
        }
        else if (code == MessagePackCode.UInt8)
        {
            value = Unsafe.Add(ref source, 1);
            return 2;
        }
        else if (code == MessagePackCode.Int16)
        {
            value = unchecked((short)ReadUInt16(ref source));
            return 3;
        }
        else if (code == MessagePackCode.Int8)
        {
            value = unchecked((sbyte)Unsafe.Add(ref source, 1));
            return 2;
        }

        value = default;
        return 0;
    }

    /// <summary>
    /// Decodes a value (9 bytes or less).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out ulong value)
    {
        var code = source;
        if (code <= MessagePackCode.MaxFixInt)
        {
            value = code;
            return 1;
        }
        else if (code == MessagePackCode.UInt64)
        {
            value = ReadUInt64(ref source);
            return 9;
        }
        else if (code == MessagePackCode.UInt32)
        {
            value = ReadUInt32(ref source);
            return 5;
        }
        else if (code == MessagePackCode.UInt16)
        {
            value = ReadUInt16(ref source);
            return 3;
        }
        else if (code == MessagePackCode.UInt8)
        {
            value = Unsafe.Add(ref source, 1);
            return 2;
        }

        value = default;
        return 0;
    }

    /// <summary>
    /// Decodes a value (9 bytes or less).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out long value)
    {
        var code = source;
        var fixint = unchecked((sbyte)code);
        if (fixint >= MessagePackRange.MinFixNegativeInt)
        {
            value = fixint;
            return 1;
        }
        else if (code == MessagePackCode.Int64)
        {
            value = unchecked((long)ReadUInt64(ref source));
            return 9;
        }
        else if (code == MessagePackCode.UInt64)
        {
            var number = ReadUInt64(ref source);
            if (number <= long.MaxValue)
            {
                value = (long)number;
                return 9;
            }
        }
        else if (code == MessagePackCode.UInt32)
        {
            value = ReadUInt32(ref source);
            return 5;
        }
        else if (code == MessagePackCode.Int32)
        {
            value = unchecked((int)ReadUInt32(ref source));
            return 5;
        }
        else if (code == MessagePackCode.UInt16)
        {
            value = ReadUInt16(ref source);
            return 3;
        }
        else if (code == MessagePackCode.UInt8)
        {
            value = Unsafe.Add(ref source, 1);
            return 2;
        }
        else if (code == MessagePackCode.Int16)
        {
            value = unchecked((short)ReadUInt16(ref source));
            return 3;
        }
        else if (code == MessagePackCode.Int8)
        {
            value = unchecked((sbyte)Unsafe.Add(ref source, 1));
            return 2;
        }

        value = default;
        return 0;
    }

    /// <summary>
    /// Decodes a value (5 bytes).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out float value)
    {
        if (source == MessagePackCode.Float32)
        {
            value = BitConverter.UInt32BitsToSingle(ReadUInt32(ref source));
            return 5;
        }

        value = default;
        return 0;
    }

    /// <summary>
    /// Decodes a value (9 bytes).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out double value)
    {
        if (source == MessagePackCode.Float64)
        {
            value = BitConverter.UInt64BitsToDouble(ReadUInt64(ref source));
            return 9;
        }

        value = default;
        return 0;
    }

    /// <summary>
    /// Decodes a value (1 byte).
    /// </summary>
    /// <param name="source">The position to read from.</param>
    /// <param name="value">The value.</param>
    /// <returns>The number of bytes read, or 0 if the reader must read the value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int TryRead(ref byte source, out bool value)
    {
        var code = source;
        if ((uint)(code - MessagePackCode.False) > 1)
        {
            value = default;
            return 0;
        }

        value = code == MessagePackCode.True;
        return 1;
    }

    /// <summary>
    /// Reads the big-endian content that follows a code.
    /// </summary>
    /// <param name="source">The position of the code.</param>
    /// <returns>The value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ushort ReadUInt16(ref byte source)
    {
        var value = Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref source, 1));
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    /// <summary>
    /// Reads the big-endian content that follows a code.
    /// </summary>
    /// <param name="source">The position of the code.</param>
    /// <returns>The value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ReadUInt32(ref byte source)
    {
        var value = Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref source, 1));
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    /// <summary>
    /// Reads the big-endian content that follows a code.
    /// </summary>
    /// <param name="source">The position of the code.</param>
    /// <returns>The value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ReadUInt64(ref byte source)
    {
        var value = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref source, 1));
        return BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;
    }
}
