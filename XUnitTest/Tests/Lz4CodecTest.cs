// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System;
using System.Reflection;
using System.Threading;
using MessagePack.LZ4;
using Xunit;

namespace XUnitTest.Tests;

/// <summary>
/// Calls the LZ4 codec directly: inputs that are too short to be searched for matches, and the guard for an empty output.
/// </summary>
public class Lz4CodecTest
{
    private unsafe delegate int Encoder64k(ushort* hashTable, byte* input, byte* output, int inputLength, int outputLimit);

    [Fact]
    public unsafe void ShortInputIsStoredAsLiterals()
    {
        // Fewer than 13 bytes cannot contain a match, so Encode writes the token and the bytes itself.
        // The block must be the one that both compressors produce.
        var encode32 = typeof(LZ4Codec).GetMethod("LZ4_compress64kCtx_32", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Encoder64k>();
        var encode64 = typeof(LZ4Codec).GetMethod("LZ4_compress64kCtx_64", BindingFlags.Static | BindingFlags.NonPublic)!.CreateDelegate<Encoder64k>();
        var random = new Random(13);
        for (var length = 0; length <= 16; length++)
        {
            foreach (var constant in new[] { false, true })
            {
                var input = new byte[length];
                if (constant)
                {
                    input.AsSpan().Fill(0x55);
                }
                else
                {
                    random.NextBytes(input);
                }

                var output = new byte[LZ4Codec.MaximumOutputLength(length) + 1];
                output[^1] = 0xcc;
                var block = output.AsSpan(0, LZ4Codec.Encode(input, output.AsSpan(0, output.Length - 1))).ToArray();
                Assert.Equal((byte)0xcc, output[^1]);
                if (length < 13)
                {
                    byte[] literals = [(byte)(length << 4), .. input];
                    Assert.Equal(literals, block);
                }

                foreach (var encoder in new[] { encode32, encode64 })
                {
                    var source = new byte[length + 1]; // A pointer to an empty array would be null.
                    input.CopyTo(source, 0);
                    var expected = new byte[output.Length];
                    int size;
                    fixed (byte* sourcePointer = source, expectedPointer = expected)
                    {
                        fixed (ushort* table = new ushort[1 << 16])
                        {
                            size = encoder(table, sourcePointer, expectedPointer, length, expected.Length);
                        }
                    }

                    Assert.Equal(expected.AsSpan(0, size).ToArray(), block);
                }

                if (length > 0)
                {
                    var decoded = new byte[length];
                    Assert.Equal(length, LZ4Codec.Decode(block, decoded));
                    Assert.Equal(input, decoded);
                }
            }
        }

        // The size of the output is checked first, also for an input that needs only 13 bytes.
        Assert.Throws<LZ4Exception>(() => LZ4Codec.Encode(new byte[12], new byte[27]));
    }

    [Fact]
    public void ShortInputDoesNotNeedTheHashTable()
    {
        // The hash table (4 KB) is created by the first block of a thread that is long enough to be searched.
        // It belongs to the thread, and other tests may have created it on this one: look at the table of a new thread.
        // The allocated bytes are not measured, because a single measurement sometimes contains a one-off allocation of several kilobytes.
        var field = typeof(LZ4Codec.HashTablePool).GetField("ushortPool", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(field); // Checked here, because an exception on the new thread would end the whole test process.
        object? tableAfterShortInput = null;
        object? tableAfterLongInput = null;
        var thread = new Thread(() =>
        {
            var output = new byte[LZ4Codec.MaximumOutputLength(13)];
            LZ4Codec.Encode(new byte[12], output);
            tableAfterShortInput = field.GetValue(null);
            LZ4Codec.Encode(new byte[13], output);
            tableAfterLongInput = field.GetValue(null);
        });
        thread.Start();
        thread.Join();
        Assert.Null(tableAfterShortInput);
        Assert.NotNull(tableAfterLongInput);
    }

    [Fact]
    public void EmptyOutputIsRejected()
    {
        // No block decodes to nothing, and the decoder would write through a null pointer (the second block starts with a copy of 8 bytes).
        // The message is checked, because a corrupted block is reported with the same type of exception.
        Assert.Equal("Output is empty.", Assert.Throws<LZ4Exception>(() => LZ4Codec.Decode(new byte[] { 0 }, Span<byte>.Empty)).Message);
        Assert.Equal("Output is empty.", Assert.Throws<LZ4Exception>(() => LZ4Codec.Decode(new byte[] { 0x00, 1, 2, 3, 4, 5, 6, 7, 8 }, new byte[16].AsSpan(0, 0))).Message);
    }
}
