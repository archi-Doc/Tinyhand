// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using Arc.Collections;
using Arc.IO;
using Tinyhand.IO;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Checks the copies of the written data that a writer returns, and who owns a rented buffer.
/// </summary>
public class WriterResultTest
{
    private const int InitialSize = 64;

    [Fact]
    public void ResultArraysHaveTheExactSizeAndEveryByte()
    {// Large results are allocated without clearing them, so every byte must come from the writer.
        const int Limit = ByteSequence.UninitializedArrayLength;
        foreach (var length in new[] { 0, 1, Limit - 1, Limit, Limit + 1, 32 * 1024, (32 * 1024) + 1, 70_000, 300_000 })
        {
            var data = new byte[length];
            new Random(length).NextBytes(data);
            for (var kind = 0; kind < 5; kind++)
            {
                foreach (var unused in new[] { 0, 1, 40_000 })
                {
                    var writer = kind switch
                    {
                        0 => TinyhandWriter.CreateFromThreadStaticBuffer(),
                        1 => TinyhandWriter.CreateFromBytePool(),
                        2 => new TinyhandWriter(new byte[InitialSize]),
                        3 => new TinyhandWriter(new byte[100_000]), // The data can be in an initial buffer that is larger than a segment.
                        _ => default,
                    };
                    try
                    {
                        writer.WriteRaw(data);
                        if (unused > 0)
                        {
                            writer.Ensure(unused); // Memory that is requested but not written is not a part of the result.
                        }

                        var copy = writer.FlushAndGetArray();
                        Assert.Equal(length, copy.Length);
                        Assert.True(data.AsSpan().SequenceEqual(copy));
                        Assert.True(length == 0 || !ReferenceEquals(copy, writer.FlushAndGetArray())); // Each call makes a copy.

                        writer.FlushAndGetArray(out var array, out var written, out var isInitialBuffer);
                        Assert.Equal(length, written);
                        Assert.True(isInitialBuffer || array.Length == written);
                        Assert.True(data.AsSpan().SequenceEqual(array.AsSpan(0, written)));

                        writer.FlushAndGetMemory(out var memory, out _);
                        Assert.True(data.AsSpan().SequenceEqual(memory.Span));
                    }
                    finally
                    {
                        writer.Dispose();
                    }
                }
            }
        }
    }

    [Fact]
    public void RentedInitialBufferIsReturnedOnceOrHandedOver()
    {
        var pool = BytePool.CreateFlat(); // A private pool: no other test rents the same array before the assertions.

        var rented = pool.Rent(64); // The data fits.
        var writer = new TinyhandWriter(rented);
        writer.Write(1);
        Assert.True(rented.IsRented);
        writer.Dispose();
        Assert.True(rented.IsReturned);

        rented = pool.Rent(64); // The data does not fit.
        writer = new TinyhandWriter(rented);
        writer.WriteRaw(new byte[100_000]);
        var copy = writer.FlushAndGetRentMemory();
        writer.Dispose();
        Assert.True(rented.IsReturned);
        Assert.NotSame(rented, copy.Owner);
        Assert.True(copy.IsRented);
        Assert.Equal(100_000, copy.Length);
        copy.Return();

        rented = pool.Rent(ByteSequence.DefaultVaultSize); // A buffer with the size of a segment that does not fit either.
        Assert.Equal(ByteSequence.DefaultVaultSize, rented.Array.Length);
        writer = new TinyhandWriter(rented);
        writer.WriteRaw(new byte[100_000]);
        copy = writer.FlushAndGetRentMemory();
        writer.Dispose();
        Assert.True(rented.IsReturned);
        Assert.NotSame(rented, copy.Owner);
        Assert.Equal(100_000, copy.Length);
        copy.Return();

        rented = pool.Rent(64); // The array is handed over.
        writer = new TinyhandWriter(rented);
        writer.Write(1);
        var memory = writer.FlushAndGetRentMemory();
        writer.Dispose();
        Assert.Same(rented, memory.Owner);
        Assert.True(memory.IsRented);
        Assert.Equal(1, memory.Length);
        memory.Return();
        Assert.True(rented.IsReturned);
    }
}
