// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using Tinyhand;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// The formatter of an enum selects the methods of the underlying type.
/// </summary>
public class EnumFormatterTest
{
    public enum Int8Kind : sbyte
    {
        Zero,
    }

    public enum UInt8Kind : byte
    {
        Zero,
    }

    public enum Int16Kind : short
    {
        Zero,
    }

    public enum UInt16Kind : ushort
    {
        Zero,
    }

    public enum Int32Kind
    {
        Zero,
    }

    public enum UInt32Kind : uint
    {
        Zero,
    }

    public enum Int64Kind : long
    {
        Zero,
    }

    public enum UInt64Kind : ulong
    {
        Zero,
    }

    [Fact]
    public void EnumsAreWrittenLikeTheirUnderlyingType()
    {
        Check<Int8Kind, sbyte>(sbyte.MinValue, -33, -32, -1, 0, sbyte.MaxValue);
        Check<UInt8Kind, byte>(0, 127, 128, byte.MaxValue);
        Check<Int16Kind, short>(short.MinValue, -129, -1, 0, 255, short.MaxValue);
        Check<UInt16Kind, ushort>(0, 127, 255, 256, ushort.MaxValue);
        Check<Int32Kind, int>(int.MinValue, -32769, -1, 0, 65535, int.MaxValue);
        Check<UInt32Kind, uint>(0, 127, 65535, 65536, uint.MaxValue);
        Check<Int64Kind, long>(long.MinValue, int.MinValue - 1L, -1, 0, uint.MaxValue, long.MaxValue);
        Check<UInt64Kind, ulong>(0, 127, uint.MaxValue, uint.MaxValue + 1UL, ulong.MaxValue);
    }

    private static void Check<TEnum, TNumber>(params TNumber[] numbers)
        where TEnum : struct, Enum
        where TNumber : struct
    {
        var values = numbers.Select(static x => (TEnum)Enum.ToObject(typeof(TEnum), x)).ToArray();
        var elements = new List<byte> { (byte)(0x90 + values.Length) };
        for (var i = 0; i < values.Length; i++)
        {
            var bytes = TinyhandSerializer.Serialize(numbers[i]);
            elements.AddRange(bytes);
            Assert.Equal(bytes, TinyhandSerializer.Serialize(values[i]));
            Assert.Equal(bytes, TinyhandSerializer.Serialize<TEnum?>(values[i]));
            Assert.Equal(values[i], TinyhandSerializer.Deserialize<TEnum>(bytes));
            Assert.Equal(values[i], TinyhandSerializer.Deserialize<TEnum?>(bytes));
            Assert.Equal(values[i], TinyhandSerializer.Clone(values[i]));
            Assert.Equal(TinyhandSerializer.SerializeToString(numbers[i]), TinyhandSerializer.SerializeToString(values[i]));
            Assert.Equal(values[i], TinyhandSerializer.DeserializeFromString<TEnum>(TinyhandSerializer.SerializeToString(values[i])));
        }

        Assert.Equal(elements, TinyhandSerializer.Serialize(values));
        Assert.Equal(values, TinyhandSerializer.Deserialize<TEnum[]>(elements.ToArray()));
        Assert.Equal(elements, TinyhandSerializer.Serialize(values.ToList()));
        Assert.Equal(values, TinyhandSerializer.Deserialize<List<TEnum>>(elements.ToArray()));
        Assert.Equal(default, TinyhandSerializer.Reconstruct<TEnum>());

        // A number that the underlying type cannot hold is rejected, not truncated.
        foreach (var bytes in new[] { TinyhandSerializer.Serialize(ulong.MaxValue), TinyhandSerializer.Serialize(long.MinValue) })
        {
            if (!TinyhandSerializer.TryDeserialize<TNumber>(bytes, out _))
            {
                Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<TEnum>(bytes));
            }
        }

        Assert.Throws<TinyhandException>(() => TinyhandSerializer.Deserialize<TEnum>(TinyhandSerializer.Serialize("Zero")));
    }
}
