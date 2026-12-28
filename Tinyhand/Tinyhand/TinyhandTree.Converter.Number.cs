// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#pragma warning disable SA1202

namespace Tinyhand;

/// <content>
/// Converts numbers to text and floating-point text to numbers.
/// </content>
public static partial class TinyhandTreeConverter
{
    private const int MaxFormattedNumberLength = 40; // Including the bytes that are overwritten later.
    private const ulong AsciiZeros = 0x3030_3030_3030_3030;

    /// <summary>
    /// The text of the numbers from 0 to 255 in the lower three bytes, the first digit in the lowest one, and the number of digits in the highest byte.
    /// </summary>
    private static readonly uint[] SmallNumberTable = CreateSmallNumberTable();

    private static uint[] CreateSmallNumberTable()
    {
        var table = new uint[256];
        for (var i = 0u; i < table.Length; i++)
        {
            var last = '0' + (i % 10);
            if (i < 10)
            {
                table[i] = (1u << 24) | last;
            }
            else if (i < 100)
            {
                table[i] = (2u << 24) | (last << 8) | ('0' + (i / 10));
            }
            else
            {
                table[i] = (3u << 24) | (last << 16) | (('0' + ((i / 10) % 10)) << 8) | ('0' + (i / 100));
            }
        }

        return table;
    }

    /// <summary>
    /// The powers of ten from 10^-27 to 10^27 with 128 bits. The conversions of floating-point numbers use them in both directions.
    /// </summary>
    private static class PowersOfTen
    {
        public const int MaxExponent = 27; // 5^27 is the largest power of five that fits in 64 bits.

        /// <summary>
        /// The upper and the lower 64 bits of each power, scaled so that the highest bit is set, rounded down, and incremented by one.
        /// </summary>
        public static readonly ulong[] Table = CreateTable();

        /// <summary>
        /// Gets floor(log2(10^exponent)).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int GetBinaryExponent(int exponent)
            => (exponent * 1741647) >> 19;

        private static ulong[] CreateTable()
        {
            var table = new ulong[((MaxExponent * 2) + 1) * 2];
            var power = 1UL; // 5^i. The factor 2^i only changes the scale.
            for (var i = 0; i <= MaxExponent; i++)
            {
                var index = (MaxExponent + i) * 2;
                table[index] = power << BitOperations.LeadingZeroCount(power);
                table[index + 1] = 1;
                if (i > 0)
                {// The reciprocal: a long division of a power of two, 64 bits at a time.
                    var dividend = new UInt128(1UL << (63 - BitOperations.LeadingZeroCount(power)), 0);
                    var high = (ulong)(dividend / power);
                    dividend = new UInt128((ulong)(dividend % power), 0);
                    var reciprocal = new UInt128(high, (ulong)(dividend / power)) + 1;
                    index = (MaxExponent - i) * 2;
                    table[index] = (ulong)(reciprocal >> 64);
                    table[index + 1] = (ulong)reciprocal;
                }

                power *= 5;
            }

            return table;
        }
    }

    private static ReadOnlySpan<ulong> IntegerPowersOfTen =>
    [
        1, 10, 100, 1_000, 10_000, 100_000, 1_000_000, 10_000_000, 100_000_000, 1_000_000_000,
        10_000_000_000, 100_000_000_000, 1_000_000_000_000, 10_000_000_000_000, 100_000_000_000_000,
        1_000_000_000_000_000, 10_000_000_000_000_000, 100_000_000_000_000_000, 1_000_000_000_000_000_000, 10_000_000_000_000_000_000,
    ];

    /// <summary>
    /// Writes a number from 0 to 255 (4 bytes must be available).
    /// </summary>
    /// <returns>The number of digits.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteSmallNumber(ref byte destination, uint value)
    {
        var digits = Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(SmallNumberTable), value);
        Unsafe.WriteUnaligned(ref destination, BitConverter.IsLittleEndian ? digits : BinaryPrimitives.ReverseEndianness(digits));
        return (int)(digits >> 24);
    }

    /// <summary>
    /// Writes a number (24 bytes must be available).
    /// </summary>
    /// <returns>The number of digits.</returns>
    private static int WriteUInt64(ref byte destination, ulong value)
    {
        const ulong Ten8 = 100_000_000;
        if (value < Ten8)
        {
            return WriteUInt32(ref destination, (uint)value);
        }

        int count;
        var high = value / Ten8;
        var low = (uint)(value - (high * Ten8));
        if (high < Ten8)
        {
            count = WriteUInt32(ref destination, (uint)high);
        }
        else
        {
            var top = high / Ten8;
            count = WriteUInt32(ref destination, (uint)top);
            WriteDigits(ref Unsafe.Add(ref destination, count), GetDigits((uint)(high - (top * Ten8))) | AsciiZeros);
            count += 8;
        }

        WriteDigits(ref Unsafe.Add(ref destination, count), GetDigits(low) | AsciiZeros);
        return count + 8;
    }

    /// <summary>
    /// Writes a number below 100,000,000 (8 bytes must be available).
    /// </summary>
    /// <returns>The number of digits.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WriteUInt32(ref byte destination, uint value)
    {
        var digits = GetDigits(value);
        var zeros = BitOperations.TrailingZeroCount(digits | (1UL << 56)) >> 3; // The leading zeros. The last digit is always written.
        WriteDigits(ref destination, (digits | AsciiZeros) >> (zeros * 8));
        return 8 - zeros;
    }

    /// <summary>
    /// Writes eight characters. The first one is in the lowest byte.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteDigits(ref byte destination, ulong digits)
        => Unsafe.WriteUnaligned(ref destination, BitConverter.IsLittleEndian ? digits : BinaryPrimitives.ReverseEndianness(digits));

    /// <summary>
    /// Gets the eight decimal digits of a number below 100,000,000 as eight bytes, the first digit in the lowest byte.<br/>
    /// The number is divided into two, four, and eight parts in one register, without a loop or a table.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong GetDigits(uint value)
    {
        var high = value / 10_000;
        var fours = high | ((ulong)(value - (high * 10_000)) << 32); // Two numbers below 10,000.
        var hundreds = ((fours * 10_486) >> 20) & 0x0000_007F_0000_007F; // Divided by 100.
        var twos = hundreds | ((fours - (hundreds * 100)) << 16); // Four numbers below 100.
        var tens = ((twos * 103) >> 10) & 0x000F_000F_000F_000F; // Divided by 10.
        return tens | ((twos - (tens * 10)) << 8);
    }

    /// <summary>
    /// Writes the shortest text that is read back as the same number, like <see cref="Utf8Formatter"/> (<see cref="MaxFormattedNumberLength"/> bytes must be available).<br/>
    /// The digits are found with the Schubfach algorithm by Raffaello Giulietti, which needs three multiplications and no loop.
    /// </summary>
    /// <returns>The number of bytes.</returns>
    private static int WriteDouble(ref byte destination, double value)
    {
        const int FractionBits = 52;
        const int ExponentBias = 1023 + FractionBits;
        const int MinExponent = -89; // The powers of ten in the table are sufficient for these exponents (about 1E-11 to 1E+43).
        const int MaxExponent = 89;
        const int MaxIntegerDigits = 17; // Larger numbers are written with an exponent.

        var bits = BitConverter.DoubleToUInt64Bits(value);
        var fraction = bits & ((1UL << FractionBits) - 1);
        var biasedExponent = (int)(bits >> FractionBits) & 0x7FF;
        var exponent = biasedExponent - ExponentBias;
        if ((uint)(exponent - MinExponent) > MaxExponent - MinExponent)
        {
            return WriteUnusualDouble(ref destination, value);
        }

        destination = TinyhandConstants.Hyphen; // Overwritten if the number is positive.
        destination = ref Unsafe.Add(ref destination, (int)(bits >> 63));
        var sign = (int)(bits >> 63);

        var significand = fraction | (1UL << FractionBits);
        if (exponent <= 0 && exponent >= -FractionBits && BitOperations.TrailingZeroCount(significand) >= -exponent)
        {// An integer.
            return sign + WriteDecimal(ref destination, significand >> -exponent, 0, MaxIntegerDigits);
        }

        // The number and the ends of the interval that is rounded to it, multiplied by four. The lower end is closer if the number is a power of two.
        var isOdd = significand & 1;
        var isPowerOfTwo = fraction == 0;
        var center = significand << 2;
        var lower = center - 2 + (isPowerOfTwo ? 1UL : 0UL);
        var upper = center + 2;

        // Scale them with a power of ten, so that the interval contains at least one and at most ten integers (multiples of four).
        var k = ((exponent * 1262611) - (isPowerOfTwo ? 524031 : 0)) >> 22; // floor(log10(2^exponent)), or floor(log10(3/4 * 2^exponent)).
        var shift = exponent + PowersOfTen.GetBinaryExponent(-k) + 1;
        ref var power = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(PowersOfTen.Table), (PowersOfTen.MaxExponent - k) * 2);
        var high = power;
        var low = Unsafe.Add(ref power, 1);
        var v = MultiplyRoundToOdd(high, low, center << shift);
        lower = MultiplyRoundToOdd(high, low, lower << shift) + isOdd; // The ends belong to the interval if the significand is even.
        upper = MultiplyRoundToOdd(high, low, upper << shift) - isOdd;

        // Prefer one digit less.
        var s = v >> 2;
        var tens = s / 10;
        var isLowerInside = lower <= tens * 40;
        var isUpperInside = (tens * 40) + 40 <= upper;
        if (isLowerInside != isUpperInside)
        {
            return sign + WriteDecimal(ref destination, tens + (isUpperInside ? 1UL : 0UL), k + 1, MaxIntegerDigits);
        }

        isLowerInside = lower <= s * 4;
        isUpperInside = (s * 4) + 4 <= upper;
        if (isLowerInside == isUpperInside)
        {// Take the closer one, or the even one.
            var middle = (s * 4) + 2;
            isUpperInside = v > middle || (v == middle && (s & 1) != 0);
        }

        return sign + WriteDecimal(ref destination, s + (isUpperInside ? 1UL : 0UL), k, MaxIntegerDigits);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ulong MultiplyRoundToOdd(ulong high, ulong low, ulong value)
        {// The upper 64 bits of the product. The lowest bit is set if the result is not exact.
            var carry = Math.BigMul(low, value, out _);
            var result = Math.BigMul(high, value, out var middle);
            middle += carry;
            result += middle < carry ? 1UL : 0UL;
            return result | (middle > 1 ? 1UL : 0UL);
        }
    }

    /// <summary>
    /// Writes the shortest text that is read back as the same number. See <see cref="WriteDouble(ref byte, double)"/>.
    /// </summary>
    /// <returns>The number of bytes.</returns>
    private static int WriteSingle(ref byte destination, float value)
    {
        const int FractionBits = 23;
        const int ExponentBias = 127 + FractionBits;
        const int MinExponent = -89;
        const int MaxExponent = 89;
        const int MaxIntegerDigits = 9;

        var bits = BitConverter.SingleToUInt32Bits(value);
        var fraction = bits & ((1u << FractionBits) - 1);
        var biasedExponent = (int)(bits >> FractionBits) & 0xFF;
        var exponent = biasedExponent - ExponentBias;
        if ((uint)(exponent - MinExponent) > MaxExponent - MinExponent)
        {
            return WriteUnusualSingle(ref destination, value);
        }

        destination = TinyhandConstants.Hyphen; // Overwritten if the number is positive.
        destination = ref Unsafe.Add(ref destination, (int)(bits >> 31));
        var sign = (int)(bits >> 31);

        var significand = fraction | (1u << FractionBits);
        if (exponent <= 0 && exponent >= -FractionBits && BitOperations.TrailingZeroCount(significand) >= -exponent)
        {// An integer.
            return sign + WriteDecimal(ref destination, significand >> -exponent, 0, MaxIntegerDigits);
        }

        var isOdd = significand & 1;
        var isPowerOfTwo = fraction == 0;
        var center = significand << 2;
        var lower = center - 2 + (isPowerOfTwo ? 1u : 0u);
        var upper = center + 2;

        var k = ((exponent * 1262611) - (isPowerOfTwo ? 524031 : 0)) >> 22;
        var shift = exponent + PowersOfTen.GetBinaryExponent(-k) + 1;
        var power = Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(PowersOfTen.Table), (PowersOfTen.MaxExponent - k) * 2) + 1; // 64 bits are sufficient.
        var v = MultiplyRoundToOdd(power, center << shift);
        lower = MultiplyRoundToOdd(power, lower << shift) + isOdd;
        upper = MultiplyRoundToOdd(power, upper << shift) - isOdd;

        var s = v >> 2;
        var tens = s / 10;
        var isLowerInside = lower <= tens * 40;
        var isUpperInside = (tens * 40) + 40 <= upper;
        if (isLowerInside != isUpperInside)
        {
            return sign + WriteDecimal(ref destination, tens + (isUpperInside ? 1u : 0u), k + 1, MaxIntegerDigits);
        }

        isLowerInside = lower <= s * 4;
        isUpperInside = (s * 4) + 4 <= upper;
        if (isLowerInside == isUpperInside)
        {
            var middle = (s * 4) + 2;
            isUpperInside = v > middle || (v == middle && (s & 1) != 0);
        }

        return sign + WriteDecimal(ref destination, s + (isUpperInside ? 1u : 0u), k, MaxIntegerDigits);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static uint MultiplyRoundToOdd(ulong power, uint value)
        {
            var result = (uint)Math.BigMul(power, value, out var low);
            return result | ((low >> 32) > 1 ? 1u : 0u);
        }
    }

    /// <summary>
    /// Writes digits * 10^exponent in the format of <see cref="double.ToString()"/>: 123.45, 0.0012, or 1.2E+20.
    /// </summary>
    /// <param name="destination">The destination.</param>
    /// <param name="digits">1 to 17 digits, not 0.</param>
    /// <param name="exponent">The exponent.</param>
    /// <param name="maxIntegerDigits">A number with more digits in front of the decimal point has an exponent.</param>
    /// <returns>The number of bytes.</returns>
    private static int WriteDecimal(ref byte destination, ulong digits, int exponent, int maxIntegerDigits)
    {
        // Scale the number to 17 digits.
        ref var powers = ref MemoryMarshal.GetReference(IntegerPowersOfTen);
        var length = ((BitOperations.Log2(digits) + 1) * 1233) >> 12; // log10(2) is about 1233 / 4096.
        length += digits >= Unsafe.Add(ref powers, length) ? 1 : 0;
        digits *= Unsafe.Add(ref powers, 17 - length);
        exponent += length - 1; // The exponent of the first digit.

        var high = digits / 100_000_000;
        var low = GetDigits((uint)(digits - (high * 100_000_000)));
        var first = (uint)(high / 100_000_000);
        var middle = GetDigits((uint)(high - (first * 100_000_000UL)));

        // The number of digits without the zeros at the end.
        length = low != 0 ? 17 - (BitOperations.LeadingZeroCount(low) >> 3) : 9 - (BitOperations.LeadingZeroCount(middle) >> 3);
        first += '0';
        middle |= AsciiZeros;
        low |= AsciiZeros;

        if ((uint)exponent < (uint)maxIntegerDigits)
        {// 123.45: write all digits, and then those of the fraction again behind the decimal point.
            destination = (byte)first;
            WriteDigits(ref Unsafe.Add(ref destination, 1), middle);
            WriteDigits(ref Unsafe.Add(ref destination, 9), low);
            if (length <= exponent + 1)
            {
                return exponent + 1;
            }

            var shift = exponent * 8;
            if (shift >= 64)
            {
                middle = low;
                low = 0;
                shift -= 64;
            }

            ref var fraction = ref Unsafe.Add(ref destination, exponent + 1);
            fraction = TinyhandConstants.Period;
            WriteDigits(ref Unsafe.Add(ref fraction, 1), (middle >> shift) | ((low << 1) << (63 - shift)));
            WriteDigits(ref Unsafe.Add(ref fraction, 9), low >> shift);
            return length + 1;
        }
        else if (exponent < 0 && exponent >= -4)
        {// 0.0012
            WriteDigits(ref destination, 0x3030_3030_3030_2E30); // 0.000000
            destination = ref Unsafe.Add(ref destination, 1 - exponent);
            destination = (byte)first;
            WriteDigits(ref Unsafe.Add(ref destination, 1), middle);
            WriteDigits(ref Unsafe.Add(ref destination, 9), low);
            return length + 1 - exponent;
        }

        // 1.2E+20
        destination = (byte)first;
        Unsafe.Add(ref destination, 1) = TinyhandConstants.Period;
        WriteDigits(ref Unsafe.Add(ref destination, 2), middle);
        WriteDigits(ref Unsafe.Add(ref destination, 10), low);
        length += length > 1 ? 1 : 0;
        var absolute = (uint)Math.Abs(exponent); // At most two digits, because the numbers with larger exponents are written by Utf8Formatter.
        Unsafe.Add(ref destination, length) = (byte)'E';
        Unsafe.Add(ref destination, length + 1) = exponent < 0 ? TinyhandConstants.Hyphen : TinyhandConstants.Plus;
        Unsafe.Add(ref destination, length + 2) = (byte)('0' + (absolute / 10));
        Unsafe.Add(ref destination, length + 3) = (byte)('0' + (absolute % 10));
        return length + 4;
    }

    /// <summary>
    /// Writes zero, a very small or large number, infinity, or NaN.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteUnusualDouble(ref byte destination, double value)
    {
        var span = MemoryMarshal.CreateSpan(ref destination, MaxFormattedNumberLength);
        if (double.IsFinite(value))
        {
            if (value == 0)
            {
                return WriteZero(span, double.IsNegative(value));
            }

            Utf8Formatter.TryFormat(value, span, out var written);
            return written;
        }

        return WriteNonFinite(span, double.IsNaN(value), double.IsPositiveInfinity(value));
    }

    /// <inheritdoc cref="WriteUnusualDouble(ref byte, double)"/>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WriteUnusualSingle(ref byte destination, float value)
    {
        var span = MemoryMarshal.CreateSpan(ref destination, MaxFormattedNumberLength);
        if (float.IsFinite(value))
        {
            if (value == 0)
            {
                return WriteZero(span, float.IsNegative(value));
            }

            Utf8Formatter.TryFormat(value, span, out var written);
            return written;
        }

        return WriteNonFinite(span, float.IsNaN(value), float.IsPositiveInfinity(value));
    }

    private static int WriteZero(Span<byte> destination, bool isNegative)
    {
        if (isNegative)
        {// "-0" would be read back as the integer 0.
            TinyhandConstants.NegativeZeroSpan.CopyTo(destination);
            return TinyhandConstants.NegativeZeroSpan.Length;
        }

        destination[0] = (byte)'0';
        return 1;
    }

    private static int WriteNonFinite(Span<byte> destination, bool isNaN, bool isPositiveInfinity)
    {
        var span = isNaN
            ? TinyhandConstants.DoubleNaNSpan
            : isPositiveInfinity ? TinyhandConstants.DoublePositiveInfinitySpan : TinyhandConstants.DoubleNegativeInfinitySpan;
        span.CopyTo(destination);
        return span.Length;
    }

    /// <summary>
    /// Parses a number with a fraction or an exponent, such as -123.45 or 1.2E-05, and rounds it correctly.<br/>
    /// A number with up to 15 digits is a quotient or a product of two exact numbers, which the processor rounds correctly (Clinger).
    /// The others are multiplied by a power of ten with 128 bits (Eisel and Lemire).
    /// </summary>
    /// <param name="token">The token.</param>
    /// <param name="value">The number.</param>
    /// <returns><see langword="false"/> if <see cref="Utf8Parser"/> is necessary: the number has more than 19 digits, is very small or large, or is not valid.</returns>
    private static bool TryParseDouble(ReadOnlySpan<byte> token, out double value)
    {
        const int MaxDigits = 19;
        ref var source = ref MemoryMarshal.GetReference(token);
        var length = token.Length;
        var i = 0;
        var isNegative = false;
        value = 0;
        if (length > 0 && source is TinyhandConstants.Hyphen or TinyhandConstants.Plus)
        {
            isNegative = source == TinyhandConstants.Hyphen;
            i = 1;
        }

        // The digits.
        var start = i;
        ulong digits = 0;
        uint digit;
        for (; i < length && (digit = (uint)(Unsafe.Add(ref source, i) - '0')) <= 9; i++)
        {
            digits = (digits * 10) + digit;
        }

        var count = i - start;
        var exponent = 0;
        if (count == 0)
        {
            return false;
        }

        if (i < length && Unsafe.Add(ref source, i) == TinyhandConstants.Period)
        {
            start = ++i;
            for (; i < length && (digit = (uint)(Unsafe.Add(ref source, i) - '0')) <= 9; i++)
            {
                digits = (digits * 10) + digit;
            }

            exponent = start - i;
            count += i - start;
            if (exponent == 0)
            {
                return false;
            }
        }

        if (count > MaxDigits)
        {
            return false;
        }

        if (i == length)
        {
            if (exponent == 0)
            {// An integer.
                return false;
            }
        }
        else
        {// The exponent.
            if ((Unsafe.Add(ref source, i) | 0x20) != 'e' || ++i == length)
            {
                return false;
            }

            var isExponentNegative = false;
            if (Unsafe.Add(ref source, i) is TinyhandConstants.Hyphen or TinyhandConstants.Plus)
            {
                isExponentNegative = Unsafe.Add(ref source, i) == TinyhandConstants.Hyphen;
                i++;
            }

            if ((uint)(length - i - 1) >= 3)
            {// No digits, or too many.
                return false;
            }

            var explicitExponent = 0;
            for (; i < length; i++)
            {
                digit = (uint)(Unsafe.Add(ref source, i) - '0');
                if (digit > 9)
                {
                    return false;
                }

                explicitExponent = (explicitExponent * 10) + (int)digit;
            }

            exponent += isExponentNegative ? -explicitExponent : explicitExponent;
        }

        if (digits < (1UL << 53) && (uint)(exponent + 22) <= 44)
        {
            var power = Unsafe.Add(ref MemoryMarshal.GetReference(DoublePowersOfTen), Math.Abs(exponent));
            value = exponent < 0 ? digits / power : digits * power;
        }
        else if (digits == 0 || (uint)(exponent + PowersOfTen.MaxExponent) > PowersOfTen.MaxExponent * 2)
        {
            return false;
        }
        else
        {
            var zeros = BitOperations.LeadingZeroCount(digits);
            digits <<= zeros;
            ref var power = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(PowersOfTen.Table), (PowersOfTen.MaxExponent + exponent) * 2);
            var high = Math.BigMul(digits, power, out var low);
            if ((high & 0x1FF) == 0x1FF)
            {// The lower bits of the power can change the rounding.
                var carry = Math.BigMul(digits, Unsafe.Add(ref power, 1), out _);
                low += carry;
                high += low < carry ? 1UL : 0UL;
            }

            // 54 bits: the significand and one more bit for rounding.
            var upperBit = (int)(high >> 63);
            var significand = high >> (upperBit + 9);
            var binaryExponent = PowersOfTen.GetBinaryExponent(exponent) + 63 + upperBit - zeros + 1023;
            if (low <= 1 && exponent is >= -4 and <= 23 && (significand & 3) == 1 && (significand << (upperBit + 9)) == high)
            {// Exactly between two numbers: take the even one.
                significand &= ~1UL;
            }

            significand = (significand + (significand & 1)) >> 1;
            if (significand == 1UL << 53)
            {
                binaryExponent++;
            }

            value = BitConverter.UInt64BitsToDouble((significand & ((1UL << 52) - 1)) | ((ulong)binaryExponent << 52));
        }

        value = isNegative ? -value : value;
        return true;
    }

    private static ReadOnlySpan<double> DoublePowersOfTen =>
    [
        1E0, 1E1, 1E2, 1E3, 1E4, 1E5, 1E6, 1E7, 1E8, 1E9, 1E10, 1E11, 1E12, 1E13, 1E14, 1E15, 1E16, 1E17, 1E18, 1E19, 1E20, 1E21, 1E22,
    ];
}
