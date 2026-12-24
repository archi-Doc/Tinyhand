// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Runtime.CompilerServices;

namespace Tinyhand;

/// <summary>
/// Converts between 128-bit integers and <see cref="double"/>. The results are the same as those of the C# casts, but values that fit in 64 bits are converted faster.
/// </summary>
public static class Int128Extensions
{
    private const double DoubleToIntThreshold = 1_000_000_000_000_000_000d;

    /// <summary>
    /// Converts an integer to a floating-point number. Large values are rounded.
    /// </summary>
    /// <param name="value">The integer.</param>
    /// <returns>The floating-point number.</returns>
    public static double ToDouble(this Int128 value)
    {
        var ripper = Unsafe.As<Int128, Int128Ripper>(ref value);
        var lower = unchecked((long)ripper.Lower);
        if (ripper.Upper == 0)
        {
            return (double)ripper.Lower;
        }
        else if (~ripper.Upper == 0 && lower < 0)
        {// The upper half is the sign extension of the lower half.
            return (double)lower;
        }
        else
        {
            return (double)value;
        }
    }

    /// <summary>
    /// Converts an integer to a floating-point number. Large values are rounded.
    /// </summary>
    /// <param name="value">The integer.</param>
    /// <returns>The floating-point number.</returns>
    public static double ToDouble(this UInt128 value)
    {
        var ripper = Unsafe.As<UInt128, Int128Ripper>(ref value);
        if (ripper.Upper == 0)
        {
            return (double)ripper.Lower;
        }
        else
        {
            return (double)value;
        }
    }

    /// <summary>
    /// Converts a floating-point number to an integer. The fractional part is discarded.
    /// </summary>
    /// <param name="value">The floating-point number.</param>
    /// <returns>The integer. It is the same as <c>(Int128)value</c>.</returns>
    public static Int128 ToInt128(this double value)
    {
        if (value >= -DoubleToIntThreshold && value <= +DoubleToIntThreshold)
        {
            return (Int128)(long)value;
        }

        return (Int128)value;
    }

    /// <summary>
    /// Converts a floating-point number to an integer. The fractional part is discarded.
    /// </summary>
    /// <param name="value">The floating-point number.</param>
    /// <returns>The integer. It is the same as <c>(UInt128)value</c>.</returns>
    public static UInt128 ToUInt128(this double value)
    {
        if (value >= 0d && value <= +DoubleToIntThreshold)
        {
            return (UInt128)(long)value;
        }

        return (UInt128)value;
    }
}

#pragma warning disable CS0649
internal readonly struct Int128Ripper
{
#if BIGENDIAN
    public readonly ulong Upper;
    public readonly ulong Lower;
#else
    public readonly ulong Lower;
    public readonly ulong Upper;
#endif

    public override string ToString()
        => $"({this.Upper}, {this.Lower})";
}
#pragma warning restore CS0649
