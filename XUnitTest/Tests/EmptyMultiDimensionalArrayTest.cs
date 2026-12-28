// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Diagnostics;
using Xunit;

namespace Tinyhand.Tests;

/// <summary>
/// The time that values from untrusted data need after they were deserialized.
/// </summary>
public class EmptyMultiDimensionalArrayTest
{
    private const int Repeat = 10;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3); // Far more than needed. The loops over the empty arrays took about a second for each call.

    private static readonly TinyhandSerializerOptions Untrusted = TinyhandSerializerOptions.Standard with { Security = TinyhandSecurity.UntrustedData };

    [Fact]
    public void EmptyArraysWithLargeLengthsAreClonedAndSerializedAtOnce()
    {// foreach runs through all lengths of a multi-dimensional array, even if there is no element. A few bytes of data are enough for such an array.
        var two = CloneAndSerialize<EmptyMultiDimensionalArrayItem[,]>("93CE7FFFFFC70090");
        Assert.Equal((Array.MaxLength, 0), (two.GetLength(0), two.GetLength(1)));

        var three = CloneAndSerialize<EmptyMultiDimensionalArrayItem[,,]>("94CDFFFFCE000100010090");
        Assert.Equal((65535, 65537, 0), (three.GetLength(0), three.GetLength(1), three.GetLength(2)));

        var four = CloneAndSerialize<EmptyMultiDimensionalArrayItem[,,,]>("9501CDFFFFCE000100010090");
        Assert.Equal((1, 65535, 65537, 0), (four.GetLength(0), four.GetLength(1), four.GetLength(2), four.GetLength(3)));

        // These elements are copied at once by Clone(), but written one by one.
        Assert.Equal(65537, CloneAndSerialize<int[,,]>("94CDFFFFCE000100010090").GetLength(1));
        Assert.Equal(65537, CloneAndSerialize<string[,,]>("94CDFFFFCE000100010090").GetLength(1));
    }

    private static T CloneAndSerialize<T>(string hexadecimal)
        where T : class
    {
        var data = Convert.FromHexString(hexadecimal);
        var value = TinyhandSerializer.Deserialize<T>(data, Untrusted)!;
        var clone = value;

        var stopwatch = Stopwatch.StartNew();
        for (var i = 0; i < Repeat; i++)
        {
            clone = TinyhandSerializer.Clone(value, Untrusted)!;
            Assert.True(stopwatch.Elapsed < Limit, $"Clone: {typeof(T)}");
        }

        Assert.NotSame(value, clone);

        stopwatch.Restart();
        for (var i = 0; i < Repeat; i++)
        {
            Assert.Equal(data, TinyhandSerializer.Serialize(clone, Untrusted));
            Assert.True(stopwatch.Elapsed < Limit, $"Serialize: {typeof(T)}");
        }

        return clone;
    }
}

[TinyhandObject]
public partial class EmptyMultiDimensionalArrayItem
{
    [Key(0)]
    public int Value { get; set; }
}
